using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;
using WebAssembly;
using WebAssembly.Runtime;

namespace NinePSharp.Fog.Wasm.Helper;

// The preview 1 host on the helper side: every descriptor is a fid on the private 9P channel, so
// the virtual process, not this process, owns the namespace, rights and files.
internal sealed class Helper
{
    private const int Badf = 8;
    private const int Noent = 44;
    private const int Notsup = 58;
    private const int Notcapable = 76;
    private const uint OCreate = 1;
    private const uint OTruncate = 8;
    private const uint FdWrite = 64;

    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private readonly NinePClient client;
    private readonly Spec spec;
    private readonly uint root;
    private readonly Dictionary<int, Open> descriptors = [];
    private UnmanagedMemory memory = null!;
    private int nextFd = 3;

    private Helper(NinePClient client, Spec spec, uint root)
    {
        this.client = client;
        this.spec = spec;
        this.root = root;
    }

    internal static Task<int> RunAsync(Stream stream, string token)
    {
        try
        {
            var client = new NinePClient(stream);
            client.VersionAsync(8192, NinePConstants.VersionString9p).GetAwaiter().GetResult();
            uint root = client.GetNextFid();
            client.AttachAsync(root, NinePConstants.NoFid, "none", token).GetAwaiter().GetResult();
            var helper = new Helper(client, ReadSpec(client, root), root);
            helper.Attach();
            return Task.FromResult(helper.Execute());
        }
        catch (HelperExit exit)
        {
            return Task.FromResult(exit.Code);
        }
        catch (HelperLimitException limit)
        {
            Console.Error.WriteLine("wasm-limit: " + limit.Status);
            return Task.FromResult(125);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("wasm-trap: " + error.Message);
            return Task.FromResult(134);
        }
    }

    private static int Call(Func<int> call)
    {
        try
        {
            return call();
        }
        catch (HelperFault)
        {
            return 21;
        }
        catch (NinePException error) when (error.Message is "host-call-limit" or "io-limit")
        {
            throw new HelperLimitException(error.Message);
        }
        catch (NinePException error)
        {
            return error.Message.Contains("does not exist", StringComparison.Ordinal) ? Noent : Notsup;
        }
        catch (NotSupportedException)
        {
            return Notsup;
        }
        catch (ArgumentException)
        {
            return 28;
        }
    }

    private static Spec ReadSpec(NinePClient client, uint root)
    {
        uint fid = client.GetNextFid();
        client.WalkAsync(root, fid, ["spec"]).GetAwaiter().GetResult();
        client.OpenAsync(fid, NinePConstants.OREAD).GetAwaiter().GetResult();
        var data = new MemoryStream();
        for (ulong at = 0; ;)
        {
            Rread read = client.ReadAsync(fid, at, 8192).GetAwaiter().GetResult();
            if (read.Data.Length == 0)
            {
                break;
            }

            data.Write(read.Data.Span);
            at += (ulong)read.Data.Length;
        }

        client.ClunkAsync(fid).GetAwaiter().GetResult();
        return Spec.Parse(data.ToArray());
    }

    private void Attach()
    {
        descriptors[0] = OpenSpecial("stdin", NinePConstants.OREAD);
        descriptors[1] = OpenSpecial("stdout", NinePConstants.OWRITE);
        descriptors[2] = OpenSpecial("stderr", NinePConstants.OWRITE);
        foreach (string name in spec.Preopens)
        {
            uint fid = client.GetNextFid();
            Walk(root, fid, name);
            client.OpenAsync(fid, NinePConstants.OREAD).GetAwaiter().GetResult();
            descriptors[nextFd++] = new Open(fid, name, true);
        }
    }

    private int Execute()
    {
        Module module = Module.ReadFromBinary(new MemoryStream(spec.Module));
        var imports = new ImportDictionary();
        foreach (Import.Function function in module.Imports.OfType<Import.Function>().DistinctBy(function => (function.Module, function.Field)))
        {
            imports.Add(function.Module, function.Field, new FunctionImport(Function(function.Module, function.Field)));
        }

        Instance<object> instance = Compile.FromBinary<object>(new MemoryStream(spec.Module))(imports);
        object exports = instance.Exports;
        memory = (UnmanagedMemory)exports.GetType().GetProperty("memory")!.GetValue(exports)!;
        Action entry;
        try
        {
            entry = (Action)Delegate.CreateDelegate(typeof(Action), exports, "run");
        }
        catch (ArgumentException)
        {
            entry = (Action)Delegate.CreateDelegate(typeof(Action), exports, "_start");
        }

        entry();
        return 0;
    }

    private Delegate Function(string module, string name) => module switch
    {
        "wasi:cli/stdout" => name switch
        {
            "write" => new Func<int, int, int>((pointer, length) => Call(() => WriteFd(1, pointer, length))),
            _ => throw new NotSupportedException(name),
        },
        "wasi:cli/stderr" => name switch
        {
            "write" => new Func<int, int, int>((pointer, length) => Call(() => WriteFd(2, pointer, length))),
            _ => throw new NotSupportedException(name),
        },
        "wasi:filesystem/preopens" => name switch
        {
            "get-directories" => new Func<int, int>(pointer => Call(() => WriteNone(pointer))),
            _ => throw new NotSupportedException(name),
        },
        "wasi:cli/environment" => name switch
        {
            "get-arguments" => new Func<int, int>(pointer => Call(() => WriteStringList(pointer, spec.Args))),
            "get-environment" => new Func<int, int>(pointer => Call(() => WriteStringPairList(pointer, spec.Environment))),
            "initial-cwd" => new Func<int, int>(pointer => Call(() => WriteNone(pointer))),
            _ => throw new NotSupportedException(name),
        },
        "wasi:cli/exit" => name switch
        {
            "exit" => new Action<int>(code => throw new HelperExit(code)),
            _ => throw new NotSupportedException(name),
        },
        "wasi:clocks/monotonic-clock" => name switch
        {
            "now" => new Func<long>(() => (long)((Int128)System.Diagnostics.Stopwatch.GetTimestamp() * 1_000_000_000 / System.Diagnostics.Stopwatch.Frequency)),
            _ => throw new NotSupportedException(name),
        },
        "wasi:random/random" => name switch
        {
            "get-random-bytes" => new Func<int, int, int>((pointer, length) => Call(() => Random(pointer, length))),
            _ => throw new NotSupportedException(name),
        },
        "wasi_snapshot_preview1" => Preview1(name),
        _ => throw new NotSupportedException(module),
    };

    private Delegate Preview1(string name) => name switch
    {
        "args_get" => new Func<int, int, int>((list, buffer) => Call(() => Strings(spec.Args, list, buffer))),
        "args_sizes_get" => new Func<int, int, int>((count, size) => Call(() => Sizes(spec.Args, count, size))),
        "environ_get" => new Func<int, int, int>((list, buffer) => Call(() => Strings(spec.Environment, list, buffer))),
        "environ_sizes_get" => new Func<int, int, int>((count, size) => Call(() => Sizes(spec.Environment, count, size))),
        "fd_write" => new Func<int, int, int, int, int>((fd, vector, count, written) => Call(() => Write(fd, vector, count, written))),
        "fd_read" => new Func<int, int, int, int, int>((fd, vector, count, read) => Call(() => Read(fd, vector, count, read))),
        "fd_seek" => new Func<int, long, int, int, int>((fd, offset, whence, position) => Call(() => Seek(fd, offset, whence, position))),
        "fd_close" => new Func<int, int>(fd => Call(() => Close(fd))),
        "fd_prestat_get" => new Func<int, int, int>((fd, prestat) => Call(() => Prestat(fd, prestat))),
        "fd_prestat_dir_name" => new Func<int, int, int, int>((fd, name, length) => Call(() => PrestatName(fd, name, length))),
        "path_open" => new Func<int, int, int, int, int, long, long, int, int, int>((fd, lookup, path, length, oflags, rights, inheriting, fdflags, opened)
            => Call(() => PathOpen(fd, path, length, oflags, rights, opened))),
        "proc_exit" => new Action<int>(code => throw new HelperExit(code)),
        "sched_yield" => new Func<int>(() => 0),
        _ => throw new NotSupportedException(name),
    };

    private int Write(int fd, int vector, int count, int written)
    {
        if (!descriptors.TryGetValue(fd, out Open? open))
        {
            return Badf;
        }

        byte[] data = Gather(vector, count);
        Rwrite result = client.WriteAsync(open.Fid, (ulong)open.Offset, data).GetAwaiter().GetResult();
        open.Offset += result.Count;
        WriteU32(written, result.Count);
        return 0;
    }

    private int WriteFd(int fd, int pointer, int length)
    {
        if (!descriptors.TryGetValue(fd, out Open? open))
        {
            return Badf;
        }

        byte[] data = ReadBytes(pointer, length);
        Rwrite result = client.WriteAsync(open.Fid, (ulong)open.Offset, data).GetAwaiter().GetResult();
        open.Offset += result.Count;
        return 0;
    }

    private int WriteStringList(int pointer, IReadOnlyList<string> values)
    {
        int text = pointer + (values.Count * 8);
        for (int i = 0; i < values.Count; i++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(values[i]);
            WriteU32(pointer + (i * 8), (uint)text);
            WriteU32(pointer + (i * 8) + 4, (uint)bytes.Length);
            WriteBytes(text, bytes);
            text += bytes.Length;
        }

        return values.Count;
    }

    private int WriteStringPairList(int pointer, IReadOnlyList<string> values)
    {
        int text = pointer + (values.Count * 16);
        for (int i = 0; i < values.Count; i++)
        {
            int equals = values[i].IndexOf('=', StringComparison.Ordinal);
            string key = equals < 0 ? values[i] : values[i][..equals];
            string value = equals < 0 ? string.Empty : values[i][(equals + 1)..];
            byte[] keyBytes = Encoding.UTF8.GetBytes(key);
            byte[] valueBytes = Encoding.UTF8.GetBytes(value);
            int at = pointer + (i * 16);
            WriteU32(at, (uint)text);
            WriteU32(at + 4, (uint)keyBytes.Length);
            WriteBytes(text, keyBytes);
            text += keyBytes.Length;
            WriteU32(at + 8, (uint)text);
            WriteU32(at + 12, (uint)valueBytes.Length);
            WriteBytes(text, valueBytes);
            text += valueBytes.Length;
        }

        return values.Count;
    }

    private int WriteNone(int pointer)
    {
        WriteU32(pointer, 0);
        return 0;
    }

    private int Random(int pointer, int length)
    {
        if (length < 0 || length > 1 << 20)
        {
            return 28;
        }

        WriteBytes(pointer, RandomNumberGenerator.GetBytes(length));
        return 0;
    }

    private int Read(int fd, int vector, int count, int read)
    {
        if (!descriptors.TryGetValue(fd, out Open? open))
        {
            return Badf;
        }

        var buffers = Buffers(vector, count);
        long room = buffers.Sum(buffer => (long)buffer.Length);
        Rread result = client.ReadAsync(open.Fid, (ulong)open.Offset, (uint)Math.Min(room, 1 << 20)).GetAwaiter().GetResult();
        open.Offset += result.Data.Length;
        int placed = 0;
        foreach ((int pointer, int length) in buffers)
        {
            int take = Math.Min(length, result.Data.Length - placed);
            WriteBytes(pointer, result.Data.Span.Slice(placed, take));
            placed += take;
        }

        WriteU32(read, (uint)result.Data.Length);
        return 0;
    }

    private int Seek(int fd, long offset, int whence, int position)
    {
        if (!descriptors.TryGetValue(fd, out Open? open))
        {
            return Badf;
        }

        long at = whence switch
        {
            0 => offset,
            1 => open.Offset + offset,
            2 => (long)client.StatAsync(open.Fid).GetAwaiter().GetResult().Stat.Length + offset,
            _ => throw new ArgumentException(),
        };
        if (at < 0)
        {
            throw new ArgumentException();
        }

        open.Offset = at;
        WriteU64(position, (ulong)at);
        return 0;
    }

    private int Close(int fd)
    {
        if (!descriptors.Remove(fd, out Open? open))
        {
            return Badf;
        }

        client.ClunkAsync(open.Fid).GetAwaiter().GetResult();
        return 0;
    }

    private int Prestat(int fd, int pointer)
    {
        if (!descriptors.TryGetValue(fd, out Open? open) || !open.Directory)
        {
            return Badf;
        }

        var prestat = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(prestat.AsSpan(4), (uint)Utf8.GetByteCount(open.Name!));
        WriteBytes(pointer, prestat);
        return 0;
    }

    private int PrestatName(int fd, int pointer, int length)
    {
        if (!descriptors.TryGetValue(fd, out Open? open) || !open.Directory)
        {
            return Badf;
        }

        byte[] name = Utf8.GetBytes(open.Name!);
        if (name.Length > length)
        {
            return 28;
        }

        WriteBytes(pointer, name);
        return 0;
    }

    private int PathOpen(int directory, int path, int length, int oflags, long rights, int opened)
    {
        if (!descriptors.TryGetValue(directory, out Open? baseOpen))
        {
            return Badf;
        }

        string text = Utf8.GetString(ReadBytes(path, length));
        string[] names = text.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0 || text.StartsWith('/'))
        {
            return Notcapable;
        }

        uint fid = client.GetNextFid();
        byte mode = (rights & FdWrite) != 0 ? NinePConstants.OWRITE : NinePConstants.OREAD;
        try
        {
            Walk(baseOpen.Fid, fid, text);
            client.OpenAsync(fid, mode).GetAwaiter().GetResult();
        }
        catch (NinePException) when ((oflags & OCreate) != 0)
        {
            uint parent = client.GetNextFid();
            if (names.Length == 1)
            {
                client.WalkAsync(baseOpen.Fid, parent, []).GetAwaiter().GetResult();
            }
            else
            {
                Walk(baseOpen.Fid, parent, string.Join('/', names[..^1]));
            }

            client.CreateAsync(parent, names[^1], 0b110_110_110, mode).GetAwaiter().GetResult();
            fid = parent;
        }

        int fd = nextFd++;
        descriptors[fd] = new Open(fid, text, false);
        WriteU32(opened, (uint)fd);
        return 0;
    }

    private void Walk(uint from, uint to, string path)
    {
        string[] names = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        client.WalkAsync(from, to, names).GetAwaiter().GetResult();
    }

    private Open OpenSpecial(string name, byte mode)
    {
        uint fid = client.GetNextFid();
        client.WalkAsync(root, fid, [name]).GetAwaiter().GetResult();
        client.OpenAsync(fid, mode).GetAwaiter().GetResult();
        return new Open(fid, null, false);
    }

    private int Sizes(IReadOnlyList<string> strings, int count, int size)
    {
        WriteU32(count, (uint)strings.Count);
        WriteU32(size, (uint)strings.Sum(s => Utf8.GetByteCount(s) + 1));
        return 0;
    }

    private int Strings(IReadOnlyList<string> strings, int list, int buffer)
    {
        foreach (string text in strings)
        {
            byte[] bytes = Utf8.GetBytes(text + "\0");
            WriteU32(list, (uint)buffer);
            WriteBytes(buffer, bytes);
            list += 4;
            buffer += bytes.Length;
        }

        return 0;
    }

    private byte[] Gather(int vector, int count)
    {
        var data = new MemoryStream();
        foreach ((int pointer, int length) in Buffers(vector, count))
        {
            data.Write(ReadBytes(pointer, length));
        }

        return data.ToArray();
    }

    private List<(int Pointer, int Length)> Buffers(int vector, int count)
    {
        var buffers = new List<(int, int)>();
        for (int i = 0; i < count; i++)
        {
            buffers.Add(((int)ReadU32((uint)(vector + (8 * i))), (int)ReadU32((uint)(vector + (8 * i) + 4))));
        }

        return buffers;
    }

    private ReadOnlySpan<byte> Range(int pointer, int length)
    {
        if (pointer < 0 || length < 0 || (ulong)pointer + (uint)length > memory.Size)
        {
            throw new HelperFault();
        }

        unsafe
        {
            return new ReadOnlySpan<byte>((byte*)memory.Start + pointer, length);
        }
    }

    private byte[] ReadBytes(int pointer, int length) => Range(pointer, length).ToArray();

    private void WriteBytes(int pointer, ReadOnlySpan<byte> bytes)
    {
        if (pointer < 0 || (ulong)pointer + (uint)bytes.Length > memory.Size)
        {
            throw new HelperFault();
        }

        unsafe
        {
            bytes.CopyTo(new Span<byte>((byte*)memory.Start + pointer, bytes.Length));
        }
    }

    private uint ReadU32(uint pointer) => BinaryPrimitives.ReadUInt32LittleEndian(Range((int)pointer, 4));

    private void WriteU32(int pointer, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(WriteRange(pointer, 4), value);

    private void WriteU64(int pointer, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(WriteRange(pointer, 8), value);

    private Span<byte> WriteRange(int pointer, int length)
    {
        if (pointer < 0 || (ulong)pointer + (uint)length > memory.Size)
        {
            throw new HelperFault();
        }

        unsafe
        {
            return new Span<byte>((byte*)memory.Start + pointer, length);
        }
    }

    private sealed record Open(uint Fid, string? Name, bool Directory)
    {
        public long Offset { get; set; }
    }

    private sealed record Spec(byte[] Module, string[] Args, string[] Environment, string[] Preopens)
    {
        public static Spec Parse(byte[] data)
        {
            if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual("FOGSPEC1"u8))
            {
                throw new InvalidDataException("bad helper spec");
            }

            int at = 8;
            uint moduleLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            at += 4;
            byte[] module = data[at..(int)(at + moduleLength)];
            at += (int)moduleLength;
            string[] args = ReadStrings(data, ref at);
            string[] environment = ReadStrings(data, ref at);
            string[] preopens = ReadStrings(data, ref at);
            return new Spec(module, args, environment, preopens);
        }

        private static string[] ReadStrings(byte[] data, ref int at)
        {
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
            at += 2;
            var values = new string[count];
            for (int i = 0; i < count; i++)
            {
                ushort length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
                at += 2;
                values[i] = Encoding.UTF8.GetString(data, at, length);
                at += length;
            }

            return values;
        }
    }

    private sealed class HelperLimitException(string status) : Exception
    {
        public string Status { get; } = status;
    }

    private sealed class HelperExit(int code) : Exception
    {
        public int Code { get; } = code;
    }

    private sealed class HelperFault : Exception;
}
