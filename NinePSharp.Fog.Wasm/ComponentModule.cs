using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using WebAssembly;
using WebAssembly.Runtime;

namespace NinePSharp.Fog.Wasm;

// C2: one core module inside a component, instantiated and called through its run export. The
// canonical ABI and a component's own core-instance graph follow in C3/C4.
internal sealed class ComponentModule
{
    private readonly Instance<object> instance;
    private readonly Action run;

    private ComponentModule(Instance<object> instance, Action run)
    {
        this.instance = instance;
        this.run = run;
    }

    public static ComponentModule Load(byte[] image)
    {
        ComponentImage component = ComponentBinary.Read(image);
        ComponentProfile.Validate(component);
        if (component.CoreModules.Count == 0)
        {
            throw new SyscallException(ComponentBinary.Invalid);
        }

        Instance<object> instance = Compile.FromBinary<object>(new MemoryStream(component.CoreModules[0]))(new ImportDictionary());
        object exports = instance.Exports;
        Action run;
        try
        {
            run = (Action)Delegate.CreateDelegate(typeof(Action), exports, "run");
        }
        catch (ArgumentException)
        {
            run = (Action)Delegate.CreateDelegate(typeof(Action), exports, "_start");
        }

        return new ComponentModule(instance, run);
    }

    public async Task RunAsync(Process process, IReadOnlyList<string> argv)
    {
        using (instance)
        {
            process.Exits(await Guest.RunAsync(run));
        }
    }
}
