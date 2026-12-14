using NinePSharp.Fog.Kernel;
using WebAssembly;
using WebAssembly.Runtime;

namespace NinePSharp.Fog.Wasm;

// C2: the component's core modules, instantiated in order, with each module's exports available to
// the later modules under its component index. Each keeps its own memory. The canonical ABI and
// the component's own instance/alias graph follow in C3/C4.
internal sealed class ComponentModule
{
    private readonly IReadOnlyList<Instance<object>> instances;
    private readonly Action run;

    private ComponentModule(IReadOnlyList<Instance<object>> instances, Action run)
    {
        this.instances = instances;
        this.run = run;
    }

    public static ComponentModule Load(byte[] image)
    {
        ComponentImage component = ComponentBinary.Read(image);
        ComponentProfile.Validate(component);

        // Stryker disable once Block : with no core modules the loop adds no instance and no run, so the end of Load throws the same SyscallException(ComponentBinary.Invalid)
        if (component.CoreModules.Count == 0)
        {
            // Stryker disable once Statement : with no core modules the loop adds no instance and no run, so the end of Load throws the same SyscallException(ComponentBinary.Invalid)
            throw new SyscallException(ComponentBinary.Invalid);
        }

        for (int i = 1; i < component.CoreModules.Count; i++)
        {
            Module core = Module.ReadFromBinary(new MemoryStream(component.CoreModules[i]));
            foreach (Import.Function function in core.Imports.OfType<Import.Function>())
            {
                if (function.Module != "wasi_snapshot_preview1"
                    && !component.Aliases.Any(alias => alias.Instance.ToString(System.Globalization.CultureInfo.InvariantCulture) == function.Module && alias.Name == function.Field))
                {
                    throw new ComponentException();
                }
            }
        }

        var instances = new List<Instance<object>>();
        var exports = new List<object>();
        Action? run = null;
        for (int i = 0; i < component.CoreModules.Count; i++)
        {
            var imports = new ImportDictionary();
            for (int j = 0; j < exports.Count; j++)
            {
                imports.AddFromExports(j.ToString(System.Globalization.CultureInfo.InvariantCulture), exports[j]);
            }

            Instance<object> instance = Compile.FromBinary<object>(new MemoryStream(component.CoreModules[i]))(imports);
            instances.Add(instance);
            exports.Add(instance.Exports);
            run ??= Entry(instance.Exports);
        }

        return new ComponentModule(instances, run ?? throw new SyscallException(ComponentBinary.Invalid));
    }

    public async Task RunAsync(Process process, IReadOnlyList<string> argv)
    {
        foreach (Instance<object> instance in instances)
        {
            instance.Dispose();
        }

        process.Exits(await Guest.RunAsync(run));
    }

    // The run export, or a core _start kept for the minimal fixture until the canonical run is
    // lifted; the component's own export table decides which one in C4.
    private static Action? Entry(object exports)
    {
        foreach (string name in new[] { "run", "_start" })
        {
            try
            {
                return (Action)Delegate.CreateDelegate(typeof(Action), exports, name);
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }
}
