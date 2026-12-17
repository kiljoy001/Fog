using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fuzzer;

// A module image a Dis program loads through its namespace (fog-v1-profiles/Dis.md, "Modules come
// from the namespace"): the first byte picks the loader's word size, the rest is the file at
// /tmp/m.dis. However the image is made, load gives a module or nil with an error, and the
// program ends normally; a fault, a .NET exception or any other output is a finding.
public static class FogDisLoadFuzz
{
    private static readonly byte[] Loader32 = Resource("loadonly.32.dis");
    private static readonly byte[] Loader64 = Resource("loadonly.64.dis");

    public static void Run(Stream input)
    {
        byte[] buffer = new byte[65536];
        int length = input.ReadAtLeast(buffer, buffer.Length, false);
        if (length == 0)
        {
            return;
        }

        RunAsync(buffer[0] % 2 == 0 ? Loader64 : Loader32, buffer[1..length]).GetAwaiter().GetResult();
    }

    private static async Task RunAsync(byte[] loader, byte[] image)
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda", loaders: new DisLoader().LoadAsync);
        Process init = await kernel.BootAsync();
        await WriteAsync(init, "/bin/load", loader);
        await WriteAsync(init, "/tmp/m.dis", image);

        var (first, second) = await init.PipeAsync();
        init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(first, 1);
            foreach (int end in new[] { first, second }.Where(end => end != 1))
            {
                await process.CloseAsync(end);
            }

            await process.ExecAsync("/bin/load", ["load", "/tmp/m.dis"]);
        });
        await init.CloseAsync(first);
        Task<Waitmsg> wait = init.WaitAsync();
        var output = new StringBuilder();
        for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(second, 8192)).IsEmpty;)
        {
            output.Append(Encoding.UTF8.GetString(block.Span));
        }

        await init.CloseAsync(second);
        Waitmsg waited = await wait;
        string said = output.ToString();
        if (waited.Message.Length != 0 || !(said == "loaded\n" || (said.StartsWith("nil: ", StringComparison.Ordinal) && said.EndsWith('\n'))))
        {
            throw new InvalidOperationException($"load ended {waited.Message} after {said}");
        }
    }

    private static async Task WriteAsync(Process init, string path, byte[] contents)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, contents);
        await init.CloseAsync(fd);
    }

    private static byte[] Resource(string name)
    {
        using Stream stream = typeof(FogDisLoadFuzz).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"no embedded {name}");
        var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
