using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading.Channels;
using NinePSharp.Constants;
using NinePSharp.Fog.Storage;
using NinePSharp.Messages;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

public sealed partial class Process
{
    private const int HeaderSize = 256;
    private const int MaxInterpreterArguments = 32;
    private const int MaxIndirection = 8;
    private const string Fault = "sys: trap: fault write";
    private static readonly byte[] Managed = "\0fog "u8.ToArray();
    private readonly Channel<Waitmsg> waits = Channel.CreateUnbounded<Waitmsg>();
    private readonly TaskCompletionSource<string> termination = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource faulted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly FogKernel kernel;
    private readonly VProcess process;
    private readonly Process? parent;
    private readonly ProcessDevices devices;
    private INamespaceDataPlane plane;
    private Plan9FileSyscalls calls;
    private int children;
    private string? psstate;
    private Func<string, Task>? reaper;
    private bool reapsEveryNote;
    private string? reapNote;
    private ImmutableDictionary<string, ResourceHandle> ownDevices = ImmutableDictionary<string, ResourceHandle>.Empty;

    internal Process(FogKernel kernel, VProcess process, Process? parent, RamFs environment, string text, string user, long noteId)
    {
        this.kernel = kernel;
        this.process = process;
        this.parent = parent;
        Environment = environment;
        Dup = new DupDevice(process, () => kernel.User);
        Cons = new ConsDevice(this, kernel.Clock, kernel.Booted);
        Text = text;
        User = user;
        Started = kernel.Clock.GetTimestamp();
        devices = new ProcessDevices(this, kernel.Files, kernel.Pipes, kernel.Slash, kernel.Mounts, kernel.Streams, kernel.Procs, kernel.Ip, kernel.Srv, kernel.Cap, kernel.PipeHost);
        (plane, calls) = Bind();

        // pidalloc: a process given no note group has one numbered by its own pid.
        NoteId = noteId == 0 ? process.Id : noteId;
        kernel.Enter(this);
    }

    /// <summary>nulldir: a directory entry every field of which wstat leaves unchanged.</summary>
    public static Stat NullDir => new(
        0,
        ushort.MaxValue,
        uint.MaxValue,
        new Qid((QidType)0xFF, uint.MaxValue, ulong.MaxValue),
        uint.MaxValue,
        uint.MaxValue,
        uint.MaxValue,
        ulong.MaxValue,
        string.Empty,
        string.Empty,
        string.Empty,
        string.Empty);

    public long Pid => process.Id;

    public string Text { get; private set; }

    // The cancellation that ends the program this process is running, set by a host before exec.
    public CancellationToken ExecCancellation { get; set; }

    public string User { get; internal set; }

    /// <summary>Gets whether this process is a Prog's environment, which runs no program.</summary>
    public bool IsEnvironment { get; private init; }

    /// <summary>Gets whether the process has ended.</summary>
    public bool Ended => termination.Task.IsCompleted;

    /// <summary>
    /// Gets a task that completes once the process has ended and let go its descriptors and
    /// namespace, before its parent is told.
    /// </summary>
    public Task Released => released.Task;

    /// <summary>Gets the host's interfaces and resolver.</summary>
    public HostNetwork Host => kernel.Host;

    /// <summary>Gets whether the kernel still lists this process.</summary>
    public bool HasProcEntry => kernel.Processes.ContainsKey(Pid);

    internal FogKernel Kernel => kernel;

    // psstate: the call the process is in, by sysctab's name, or null outside one.
    internal string? PsState { get => Volatile.Read(ref psstate); private set => Volatile.Write(ref psstate, value); }

    // time[TReal]: when the process was forked, by the kernel's clock.
    internal long Started { get; }

    internal RamFs Environment { get; private set; }

    internal DupDevice Dup { get; }

    internal ConsDevice Cons { get; }

    internal long ParentPid => process.ParentId ?? 0;

    public static List<string> Tokenize(string line, int max)
    {
        var tokens = new List<string>();
        int t = 0;
        while (tokens.Count < max)
        {
            while (t < line.Length && Separator(line[t]))
            {
                t++;
            }

            if (t == line.Length)
            {
                break;
            }

            var token = new StringBuilder();
            bool quoting = false;
            while (t < line.Length && (quoting || !Separator(line[t])))
            {
                if (line[t] != '\'')
                {
                    token.Append(line[t++]);
                }
                else if (!quoting)
                {
                    quoting = true;
                    t++;
                }
                else if (t + 1 == line.Length || line[t + 1] != '\'')
                {
                    quoting = false;
                    t++;
                }
                else
                {
                    token.Append('\'');
                    t += 2;
                }
            }

            tokens.Add(token.ToString());
        }

        return tokens;
    }

    public async ValueTask<int> OpenAsync(string path, int mode)
    {
        using Return returning = new(this, "Open");
        Namec(path);
        using Interruption interruptible = Interruptible(CancellationToken.None);
        try
        {
            int opened = await NamedAsync(await calls.OpenAsync(path, new Plan9OpenRequest((byte)mode), interruptible.Token), path);
            await SinkInstallAsync(opened, path, mode, 0, closeOnExec: false);
            return opened;
        }
        catch (OperationCanceledException)
        {
            throw new SyscallException(Named(path, Errors.Interrupted));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(path);
        }
        catch (NamespaceFidException)
        {
            throw await DirectoryOpenRefusedAsync(path, mode);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ReadOnlyMount)
        {
            // namec's Aopen: Inferno's MREADONLY mount opens nothing to change it.
            throw new SyscallException(Named(path, Errors.Permission));
        }
        catch (DupOpenException dup)
        {
            return await OpenDescriptorAsync(dup.Descriptor, mode, path);
        }
        catch (SrvOpenException posted)
        {
            return process.Descriptors.Share(posted.Posted, (mode & NinePConstants.OCEXEC) != 0);
        }
        catch (IOException error)
        {
            throw new SyscallException(Named(path, error.Message));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new SyscallException(Errors.NoFd);
        }
    }

    public async ValueTask<int> CreateAsync(string path, int mode, uint permissions)
    {
        using Return returning = new(this, "Create");
        Namec(path);
        try
        {
            int created = await NamedAsync(await calls.CreateAsync(path, new Plan9CreateRequest(permissions, mode)), path);
            await SinkInstallAsync(created, path, mode, 0, closeOnExec: false);
            return created;
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(path);
        }
        catch (DupOpenException dup)
        {
            return await OpenDescriptorAsync(dup.Descriptor, mode, path);
        }
        catch (NamespaceFidException)
        {
            // namec: a file that is there already is opened for truncation, as open opens it.
            throw await DirectoryOpenRefusedAsync(path, mode);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.CreateNotPermitted)
        {
            throw new SyscallException(Errors.Name(path, Elements(path).Length, Errors.NoCreate));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ReadOnlyMount)
        {
            // Nothing is made, nor truncated, below Inferno's MREADONLY mount.
            throw new SyscallException(Named(path, Errors.Permission));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceAlreadyExists)
        {
            // OEXCL: the file is there.
            throw new SyscallException(Errors.Name(path, Elements(path).Length, Errors.Exist));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotDirectory)
        {
            throw new SyscallException(Errors.Name(path, Elements(path).Length, Errors.CreateNonDirectory));
        }
        catch (IOException error)
        {
            throw new SyscallException(Named(path, error.Message));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new SyscallException(Errors.NoFd);
        }
    }

    // newfd2: both ends get descriptors, or neither does.
    public async ValueTask<(int First, int Second)> PipeAsync()
    {
        using Return returning = new(this, "Pipe");
        if (kernel.PipeHost is { } host)
        {
            (ResourceOpenHandle read, ResourceOpenHandle write) = await host.CreateAsync(CancellationToken.None);
            int first = InstallPipe(read, host);
            try
            {
                int second = InstallPipe(write, host);
                await SinkInstallAsync(first, null, NinePConstants.OREAD, 0, closeOnExec: false);
                await SinkInstallAsync(second, null, NinePConstants.OWRITE, 0, closeOnExec: false);
                return (first, second);
            }
            catch (SyscallException)
            {
                await CloseAsync(first);
                throw;
            }
        }

        var (firstEnd, secondEnd) = kernel.Pipes.Create();
        int fd = await OpenPipeAsync(firstEnd);
        try
        {
            return (fd, await OpenPipeAsync(secondEnd));
        }
        catch (SyscallException)
        {
            await CloseAsync(fd);
            throw;
        }
    }

    /// <summary>
    /// Installs a pipe's write end at the lowest free descriptor and returns that descriptor and
    /// the identity of the read end, which belongs to a pipe host the caller reads.
    /// </summary>
    public async ValueTask<(int Fd, string ReadId)> InstallWritingPipeAsync()
    {
        using Return returning = new(this, "Pipe");
        if (kernel.PipeHost is not { } host)
        {
            throw new SyscallException(Errors.BadArg);
        }

        (ResourceOpenHandle read, ResourceOpenHandle write) = await host.CreateAsync(CancellationToken.None);
        int fd = InstallPipe(write, host);
        await SinkInstallAsync(fd, null, NinePConstants.OWRITE, 0, closeOnExec: false);
        return (fd, read.Resource.Identity.Device);
    }

    /// <summary>Installs the read end of a pipe with no writer at the lowest free descriptor.</summary>
    public async ValueTask<int> InstallPipeReaderAsync()
    {
        using Return returning = new(this, "Pipe");
        if (kernel.PipeHost is { } host)
        {
            int fd = InstallPipe(await host.CreateReaderAsync(CancellationToken.None), host);
            await SinkInstallAsync(fd, null, NinePConstants.OREAD, 0, closeOnExec: false);
            return fd;
        }

        (ResourceHandle first, _) = kernel.Pipes.Create();
        return await OpenPipeAsync(first);
    }

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(int fd, int count, CancellationToken cancellationToken = default)
        => await PReadAsync(fd, count, -1, cancellationToken);

    public async ValueTask<int> WriteAsync(int fd, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        => await PWriteAsync(fd, data, -1, cancellationToken);

    /// <summary>
    /// A call to the host's network, as a read of a network's file would be: a note interrupts it, and
    /// is delivered as it returns; the call itself goes on, and what it gives is dropped.
    /// </summary>
    public async Task<T> HostAsync<T>(Func<HostNetwork, Task<T>> call)
    {
        using Return returning = new(this, null);
        using Interruption interruptible = Interruptible(CancellationToken.None);
        Task<T> answer = call(kernel.Host);
        try
        {
            await Waiting.UntilAsync(answer, interruptible.Token);
        }
        catch (OperationCanceledException)
        {
            throw new SyscallException(Errors.Interrupted);
        }

        return await answer;
    }

    /// <summary>pread: reads at an offset without moving the descriptor's; -1 reads at and advances it, as read does.</summary>
    public async ValueTask<ReadOnlyMemory<byte>> PReadAsync(int fd, int count, long offset, CancellationToken cancellationToken = default)
    {
        using Return returning = new(this, "Pread");
        await CheckModeAsync(fd, NinePConstants.OREAD);
        using Interruption interruptible = Interruptible(cancellationToken);
        try
        {
            ReadOnlyMemory<byte> data = await calls.PReadAsync(fd, offset, (uint)count, interruptible.Token);

            // Stryker disable once Equality, Unary : every move of the descriptor's offset mirrors it into the sink, so an explicit offset of 0 reports the current one anyway
            if (offset < 0)
            {
                await SinkOffsetAsync(fd);
            }

            return data;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SyscallException(Errors.Interrupted);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
        catch (Exception error) when (error is IOException or NamespaceFidException)
        {
            throw new SyscallException(error.Message);
        }
    }

    /// <summary>pwrite: writes at an offset without moving the descriptor's; -1 writes at and advances it, as write does.</summary>
    public async ValueTask<int> PWriteAsync(int fd, ReadOnlyMemory<byte> data, long offset, CancellationToken cancellationToken = default)
    {
        using Return returning = new(this, "Pwrite");
        await CheckModeAsync(fd, NinePConstants.OWRITE);
        using Interruption interruptible = Interruptible(cancellationToken);
        try
        {
            int written = (int)await calls.PWriteAsync(fd, offset, data, interruptible.Token);

            // Stryker disable once Equality, Unary : every move of the descriptor's offset mirrors it into the sink, so an explicit offset of 0 reports the current one anyway
            if (offset < 0)
            {
                await SinkOffsetAsync(fd);
            }

            return written;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SyscallException(Errors.Interrupted);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
        catch (PipeClosedException error)
        {
            // pipewrite: the writer is sent a note, and the write fails if it carries on.
            PostNote("sys: write on closed pipe");
            throw new SyscallException(error.Message);
        }
        catch (Exception error) when (error is IOException or NamespaceFidException)
        {
            throw new SyscallException(error.Message);
        }
    }

    /// <summary>fstat: the directory entry of an open file, under the name it was opened by.</summary>
    public async ValueTask<Stat> FStatAsync(int fd)
    {
        using Return returning = new(this, "Fstat");
        try
        {
            ReadOnlyMemory<byte> record = await calls.FStatAsync(fd, ushort.MaxValue);
            int offset = 0;
            return new Stat(record.Span, ref offset);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
    }

    /// <summary>wstat: changes a file's directory entry, leaving every field set as in <see cref="NullDir"/>.</summary>
    public async ValueTask WStatAsync(string path, Stat stat)
    {
        using Return returning = new(this, "Wstat");
        ValidStat(stat);
        await ResolveAsync(path);
        try
        {
            await calls.WStatAsync(path, KernelFileStats.Encode(stat));
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
        catch (NamespaceFidException)
        {
            // wstat: a mount point is not renamed, and is named in full, as chanpath gives it.
            throw new SyscallException(Errors.Name(path, Math.Max(Elements(path).Length, 1), Errors.IsMountPoint));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ReadOnlyMount)
        {
            // kwstat's checkwritable, for Inferno's MREADONLY.
            throw new SyscallException(Named(path, Errors.Permission));
        }
    }

    /// <summary>fsync: commits what the descriptor wrote, where its file server promises durability.</summary>
    public async ValueTask SyncAsync(int fd)
    {
        ResourceOpenHandle handle = await HandleAsync(fd) ?? throw new SyscallException(Errors.BadFd);
        if ((handle.Mode & 3) is not (NinePConstants.OWRITE or NinePConstants.ORDWR))
        {
            return;
        }

        if (devices.Device(handle.Resource) is not IDurableStore durable)
        {
            throw new SyscallException(Errors.NotSupported);
        }

        try
        {
            await durable.SyncAsync(handle, kernel.Context(Pid, User), CancellationToken.None);
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
    }

    /// <summary>fwstat: as wstat, for the file a descriptor names.</summary>
    public async ValueTask FWStatAsync(int fd, Stat stat)
    {
        using Return returning = new(this, "Fwstat");
        ValidStat(stat);
        try
        {
            await calls.FWStatAsync(fd, KernelFileStats.Encode(stat));
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
        catch (Exception error) when (error is IOException or NamespaceFidException)
        {
            throw new SyscallException(error.Message);
        }
    }

    public async ValueTask CloseAsync(int fd)
    {
        using Return returning = new(this, "Close");
        try
        {
            await process.Descriptors.CloseAsync(fd);
            await SinkCloseAsync(fd);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
    }

    public async ValueTask ChdirAsync(string path)
    {
        using Return returning = new(this, "Chdir");
        NamespaceChannel directory = await ResolveAsync(path);
        if (!directory.Current.IsDirectory)
        {
            throw new SyscallException(Errors.Name(path, Elements(path).Length, Errors.NotDirectory));
        }

        process.ChangeDirectory(directory);

        // The old dot let go, which may have been what held a mount.
        await kernel.CollectMountsAsync();
    }

    public async ValueTask RemoveAsync(string path)
    {
        using Return returning = new(this, "Remove");
        NamespaceChannel file = await ResolveAsync(path);

        // namec's Aremove: nothing reached through Inferno's MREADONLY mount is removed, nor the
        // mount point of one, whose flags are the mount's.
        ChannelFrame last = file.Frames[^1];
        if (file.ReadOnly || process.ProcessGroup.MountTable.Find((last.MountedFrom ?? last.Handle).Identity)?.Mounts[0].Flags.HasFlag(MountFlags.ReadOnly) == true)
        {
            throw new SyscallException(Named(path, Errors.Permission));
        }

        try
        {
            await plane.RemoveAsync(file, null, kernel.Context(Pid, User), CancellationToken.None);
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
    }

    /// <summary>stat: a file's directory entry, named as the last element of the name it was reached by, as sysstat's pathlast names it.</summary>
    public async ValueTask<Stat> StatAsync(string path)
    {
        using Return returning = new(this, "Stat");
        NamespaceChannel channel = await ResolveAsync(path);
        try
        {
            Stat d = KernelFileStats.ToStat(await plane.StatAsync(channel, CancellationToken.None));
            string rooted = Clean(path.StartsWith('/') || path.StartsWith('#') ? path : $"{NameOf(process.CurrentDirectory)}/{path}");
            string name = rooted[(rooted.LastIndexOf('/') + 1)..];
            return new Stat((ushort)(d.Size + Encoding.UTF8.GetByteCount(name) - Encoding.UTF8.GetByteCount(d.Name)), d.Type, d.Dev, d.Qid, d.Mode, d.Atime, d.Mtime, d.Length, name, d.Uid, d.Gid, d.Muid);
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
    }

    public async ValueTask<long> SeekAsync(int fd, long offset, int whence)
    {
        using Return returning = new(this, "Seek");

        // sysseek: a pipe has no offset to move.
        if ((await HandleAsync(fd))?.Resource.Identity.Provider == PipeDevice.Provider)
        {
            throw new SyscallException(Errors.IsStream);
        }

        try
        {
            long moved = await calls.SeekAsync(fd, offset, (Plan9SeekWhence)whence);
            await SinkOffsetAsync(fd, moved);
            return moved;
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
        catch (NamespaceFidException error)
        {
            // sysseek: a directory only back to its start, and nothing before a file's.
            throw new SyscallException(error.Message == "negative offset" ? Errors.NegativeOffset : Errors.IsDirectory);
        }
    }

    // sysfauth: the descriptor's connection, versioned the first time, asked to authenticate the
    // caller for aname; the channel it gives is read and written to authenticate, and is closed on
    // exec.
    public async ValueTask<int> FauthAsync(int fd, string aname)
    {
        using Return returning = new(this, "Fauth");
        DescriptorLease transport = await TransportAsync(fd);
        ResourceOpenHandle channel;
        using (Interruption interruptible = Interruptible(CancellationToken.None))
        {
            try
            {
                MountConnection connection = await kernel.Mounts.ConnectAsync(transport, devices.Device(transport.Handle.Resource), () => kernel.Context(Pid, User), interruptible.Token);
                channel = await kernel.Mounts.AuthAsync(connection, User, aname);
            }
            catch (IOException error)
            {
                throw new SyscallException(error.Message);
            }
            catch (OperationCanceledException)
            {
                throw new SyscallException(Errors.Interrupted);
            }
        }

        ResourceOperationContext close = kernel.Context(Pid, User);
        try
        {
            return process.Descriptors.Install(channel, () => kernel.Mounts.ClunkAsync(channel, close, CancellationToken.None), closeOnExec: true);
        }
        catch (ArgumentOutOfRangeException)
        {
            await kernel.Mounts.ClunkAsync(channel, close, CancellationToken.None);
            throw new SyscallException(Errors.NoFd);
        }
    }

    // bindmount for mount: the descriptor's connection is versioned the first time, attached as the
    // caller, authenticated by afd's channel if afd is one, and what it attached bound on old; then
    // the descriptor is closed.
    public async ValueTask MountAsync(int fd, int afd, string old, MountFlags flags, string aname)
    {
        using Return returning = new(this, "Mount");
        if (process.ProcessGroup.MountTable.MountsDisabled)
        {
            throw new SyscallException(Errors.NoAttach);
        }

        if (NamecProblem(old) is { } problem)
        {
            throw new SyscallException(problem);
        }

        DescriptorLease transport = await TransportAsync(fd);
        uint afid = NinePConstants.NoFid;
        if (afd >= 0)
        {
            try
            {
                afid = await AuthenticatorAsync(afd, transport.Handle);
            }
            catch (SyscallException)
            {
                await transport.DisposeAsync();
                throw;
            }
        }

        // The server's version is waited for only until a note interrupts it, as mntversion's read is;
        // an attach interrupted is flushed and waited for still, as mountio does.
        MountTree tree;
        using (Interruption interruptible = Interruptible(CancellationToken.None))
        {
            try
            {
                MountConnection connection = await kernel.Mounts.ConnectAsync(transport, devices.Device(transport.Handle.Resource), () => kernel.Context(Pid, User), interruptible.Token);
                tree = await kernel.Mounts.AttachAsync(connection, afid, User, aname, kernel.MountFids);
            }
            catch (IOException error)
            {
                throw new SyscallException(error.Message);
            }
            catch (OperationCanceledException)
            {
                throw new SyscallException(Errors.Interrupted);
            }
        }

        // Stryker disable once String : the frame name is read only by NameOf, which places it before a slash and passes through Clean, so "/" and "" give the same rooted path
        var source = new NamespaceMountSource(NamespaceChannel.Restore([new ChannelFrame("/", tree.Root)]), NinePConstants.ORDWR, aname, closeAsync: () => CloseAsync(fd));
        bool mounted = false;
        try
        {
            await new NamespaceSyscalls(devices, Attach).MountAsync(process, source, old, flags);
            mounted = true;
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(old);
        }
        catch (NamespaceException error) when (error.Error is NamespaceError.MountTypeMismatch or NamespaceError.MountTargetMustBeDirectory)
        {
            throw new SyscallException(Errors.Mount);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.InvalidMountFlags)
        {
            throw new SyscallException(Errors.BadArg);
        }
        finally
        {
            // A mount that failed lets its attach go, as cclose of the attached chan does.
            tree.Pending = false;
            if (!mounted)
            {
                await kernel.Mounts.ReleaseAsync(tree);
            }
        }
    }

    // mountstream: a mount over a C# stream, such as Dp9ik.Tls's TLS, as rimport needs where
    // Fog has no devtls.  The connection holds the stream's lease, so the mount keeps it open
    // after the caller exits, as a mount of /fd/0 keeps the conversation on 9front.
    public async ValueTask MountStreamAsync(Stream stream, string old, MountFlags flags, string aname, Process? holder = null)
    {
        using Return returning = new(this, "Mount");
        if (process.ProcessGroup.MountTable.MountsDisabled)
        {
            throw new SyscallException(Errors.NoAttach);
        }

        var peer = new StreamPeer(stream);
        var connection = new MountConnection(peer, peer.Handle, new StreamLease(stream, holder), () => kernel.Context(Pid, User));
        MountTree tree;
        using (Interruption interruptible = Interruptible(CancellationToken.None))
        {
            try
            {
                await connection.VersionAsync();
                tree = await kernel.Mounts.AttachAsync(connection, NinePConstants.NoFid, User, aname, kernel.MountFids);
            }
            catch (IOException error)
            {
                throw new SyscallException(error.Message);
            }
            catch (OperationCanceledException)
            {
                throw new SyscallException(Errors.Interrupted);
            }
        }

        var source = new NamespaceMountSource(NamespaceChannel.Restore([new ChannelFrame("/", tree.Root)]), NinePConstants.ORDWR, aname);
        bool mounted = false;
        try
        {
            await new NamespaceSyscalls(devices, Attach).MountAsync(process, source, old, flags);
            mounted = true;
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(old);
        }
        catch (NamespaceException error) when (error.Error is NamespaceError.MountTypeMismatch or NamespaceError.MountTargetMustBeDirectory)
        {
            throw new SyscallException(Errors.Mount);
        }
        finally
        {
            tree.Pending = false;
            if (!mounted)
            {
                await kernel.Mounts.ReleaseAsync(tree);
            }
        }
    }

    // sysunmount: every mount on old, or only name among them; old is looked up as mount looks it
    // up, and then name, as an open would.
    public async ValueTask UnmountAsync(string? name, string old)
    {
        // cunmount: a member is the one named, or one mounted from the channel the name opens to.
        IReadOnlyList<MountTree> trees = name is null ? [] : await MountedFromAsync(name);
        using Return returning = new(this, "Unmount");
        Namec(old);
        if (name is not null)
        {
            Namec(name);
        }

        try
        {
            if (trees.Count == 0)
            {
                await new NamespaceSyscalls(devices, Attach).UnmountAsync(process, old, name);
            }
            else
            {
                await UnmountTreeAsync(old, trees);
            }

            await kernel.CollectMountsAsync();
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(name is not null && await ResolvesAsync(old) ? name : old);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.MountNotFound)
        {
            throw new SyscallException(Errors.Unmount);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.UnionMemberNotFound)
        {
            throw new SyscallException(Errors.Union);
        }
    }

    // bindmount: the first name is resolved before the second is looked at.
    public async ValueTask BindAsync(string name, string old, MountFlags flags)
    {
        using Return returning = new(this, "Bind");
        Namec(name);
        if (NamecProblem(old) is { } problem)
        {
            throw await ResolvesAsync(name) ? new SyscallException(problem) : await NotFoundAsync(name);
        }

        try
        {
            await new NamespaceSyscalls(devices, Attach).BindAsync(process, name, old, flags);
        }
        catch (IOException error)
        {
            // A # name's device that cannot be attached here, as namec's error is the call's.
            throw new SyscallException(error.Message);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.ResourceNotFound)
        {
            throw await NotFoundAsync(await ResolvesAsync(name) ? old : name);
        }
        catch (NamespaceException error) when (error.Error is NamespaceError.MountTypeMismatch or NamespaceError.UnionRequiresDirectory or NamespaceError.CreateBindNotPermitted)
        {
            // cmount: Emount, also for a union of files, and for a bind with creation of a union or of a
            // mount that takes none.
            throw new SyscallException(Errors.Mount);
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.InvalidMountFlags)
        {
            // bindmount: flags it does not know, both orders, or MCREATE with MREADONLY.
            throw new SyscallException(Errors.BadArg);
        }
    }

    public async ValueTask RforkAsync(RforkFlags flags)
    {
        using Return returning = new(this, "Rfork");
        if ((flags & (RforkFlags.Mem | RforkFlags.Nowait)) != 0)
        {
            throw new SyscallException(Errors.BadArg);
        }

        Validate(flags);

        // Without its flags, each group is shared, which leaves it as it is.
        await kernel.Table.RforkDescriptorsAsync(Pid, DescriptorMode(flags));
        kernel.Table.RforkNamespace(Pid, NamespaceMode(flags), (flags & RforkFlags.Nomnt) != 0);
        (plane, calls) = Bind();
        Environment = EnvironmentFor(flags);
        if ((flags & RforkFlags.Noteg) != 0)
        {
            kernel.NewNoteGroup(this);
        }
    }

    public async ValueTask<int> DupAsync(int fd, int target)
    {
        using Return returning = new(this, "Dup");
        try
        {
            int duplicate = await process.Descriptors.DuplicateAsync(fd, target);
            await SinkDuplicateAsync(fd, duplicate);
            return duplicate;
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
    }

    /// <summary>WASI's fd_renumber: moves a descriptor to another number, closing what that number named.</summary>
    public async ValueTask RenumberAsync(int fd, int target)
    {
        using Return returning = new(this, "Dup");
        try
        {
            await process.Descriptors.RenumberAsync(fd, target);
            await SinkRenumberAsync(fd, target);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }
    }

    // dirreadall: the entries read until a read ends them; a read that fails fails it only when
    // nothing came before.
    public async ValueTask<IReadOnlyList<Stat>> DirReadAsync(int fd)
    {
        var entries = new List<Stat>();
        bool read = false;
        try
        {
            for (ReadOnlyMemory<byte> block; !(block = await ReadAsync(fd, 8192)).IsEmpty;)
            {
                read = true;
                for (int offset = 0; offset < block.Length;)
                {
                    entries.Add(new Stat(block.Span, ref offset));
                }
            }
        }
        catch (SyscallException) when (read)
        {
        }

        return entries;
    }

    public long Fork(RforkFlags flags, Func<Process, Task> body)
    {
        using Return returning = new(this, "Rfork");
        Validate(flags);
        VProcess forked = kernel.Table.Fork(Pid, NamespaceMode(flags), (flags & RforkFlags.Nomnt) != 0, DescriptorMode(flags));

        // RFNOWAIT: the child has no parent to tell of its end.
        bool waited = (flags & RforkFlags.Nowait) == 0;
        var child = new Process(kernel, forked, waited ? this : null, EnvironmentFor(flags), Text, User, (flags & RforkFlags.Noteg) != 0 ? 0 : NoteId) { ownDevices = ownDevices };
        child.Notify(notify);
        if (waited)
        {
            Interlocked.Increment(ref children);
        }

        _ = Task.Run(() => child.RunAsync(body));
        return child.Pid;
    }

    // A fork that gives the child process itself, for a caller that must keep using its descriptors.
    public Process ForkProcess(RforkFlags flags, Func<Process, Task> body)
    {
        long pid = Fork(flags, body);
        return kernel.Processes[pid];
    }

    // A Prog's environment (fog-v1-profiles/Dis.md, "Progs are threads of the process"): a process
    // that runs no program of its own, its groups made from this one's as flags say, as Sys_pctl
    // makes a Prog's Osenv. It is in this one's note group, has no parent to tell of its end and is
    // not in /proc; EndEnvironmentAsync ends it, closing what it alone held.
    public Process ForkEnvironment(RforkFlags flags)
    {
        using Return returning = new(this, "Rfork");
        if ((flags & (RforkFlags.Mem | RforkFlags.Nowait | RforkFlags.Noteg)) != 0)
        {
            throw new SyscallException(Errors.BadArg);
        }

        Validate(flags);
        MountTable mounts = process.ProcessGroup.MountTable;
        VProcess forked = kernel.Table.Fork(Pid, NamespaceMode(flags), (flags & RforkFlags.Nomnt) != 0, DescriptorMode(flags));
        if (kernel.NoDevices(mounts) && forked.ProcessGroup.MountTable != mounts)
        {
            kernel.ForbidDevices(forked.ProcessGroup.MountTable);
        }

        var environment = new Process(kernel, forked, null, EnvironmentFor(flags), Text, User, NoteId) { IsEnvironment = true, ownDevices = ownDevices };
        environment.Notify(notify);
        return environment;
    }

    // The end of an environment ForkEnvironment made: its groups are released as a process's are
    // at its end, and nothing waits for it.
    public async ValueTask EndEnvironmentAsync()
    {
        if (!IsEnvironment)
        {
            throw new InvalidOperationException("not an environment");
        }

        if (termination.TrySetResult(string.Empty))
        {
            // An environment has no task of its own for a note to end, so its calls still in
            // progress, such as a read of a pipe whose writer is gone with another environment, are
            // interrupted as a kill would interrupt them, and then its descriptors close.
            Interrupt();
            Exit();
            await kernel.Table.TerminateAsync(Pid);
        }
    }

    // pctl(NEWNS)'s new namespace: no mounts, and the current directory as both root and dot, each
    // named / afresh so that .. stays at the new root; a namespace that could not attach devices
    // still cannot.
    public void RootAtDirectory()
    {
        using Return returning = new(this, "Rfork");
        MountTable mounts = process.ProcessGroup.MountTable;
        kernel.Table.RforkNamespace(Pid, NamespaceForkMode.Empty, mounts.MountsDisabled);
        if (kernel.NoDevices(mounts))
        {
            kernel.ForbidDevices(process.ProcessGroup.MountTable);
        }

        // The new root is dot as it is, read-only still when dot was reached through MREADONLY.
        ChannelFrame dot = process.CurrentDirectory.Frames[^1];

        // Stryker disable once String : NameOf puts a / after the first frame's name and Clean takes // as /, so the root frame named / or named nothing gives every name alike
        NamespaceChannel root = NamespaceChannel.Restore([new ChannelFrame("/", dot.Handle, ReadOnly: dot.ReadOnly)]);
        process.ChangeRoot(root);
        process.ChangeDirectory(root);
        (plane, calls) = Bind();
    }

    // A device of this process's own behind #rune, as Inferno's #p is the prog device to a Dis
    // program: its attaches by this process, and by the processes and environments it makes
    // afterwards, give root, and the device serves every file of root's provider. The device's
    // provider must be the kernel's alone; DetachDevice takes it away.
    public void AttachDevice(string rune, ResourceHandle root, IResourceDataOperations device)
    {
        if (!kernel.HostDevices.TryAdd(root.Identity.Provider, device) && kernel.HostDevices[root.Identity.Provider] != device)
        {
            throw new InvalidOperationException($"provider {root.Identity.Provider} is another device's");
        }

        ownDevices = ownDevices.SetItem(rune, root);
    }

    // The end of a device AttachDevice put in: no file of its provider is served afterwards.
    public void DetachDevice(ResourceHandle root) => kernel.HostDevices.TryRemove(root.Identity.Provider, out _);

    // Whether this process and other share one namespace group, as Inferno's Progs share a Pgrp.
    public bool SharesNamespace(Process other) => process.ProcessGroup == other.process.ProcessGroup;

    // Inferno's dot is the namespace group's: the current directory becomes from's.
    public void TakeDirectory(Process from) => process.ChangeDirectory(from.process.CurrentDirectory);

    // The numbers of the descriptors open in this process's group, lowest first.
    public IReadOnlyList<int> OpenDescriptors() => [.. process.Descriptors.Snapshot().Select(slot => slot.Number).Order()];

    // A number from the kernel's id space, which no process or other reservation has while it lasts,
    // as a Dis Prog is numbered.
    // Stryker disable once Checked : VProcessTable counts its ids from 1 and gives no way to start further on, so a test past int.MaxValue would take over two billion reservations
    public int ReserveId() => checked((int)kernel.Table.ReserveId());

    // pctl(NODEVS): # names other than |, e and a bare s can no longer be attached in this
    // namespace, by every process that shares it, as Inferno's nodevs is the namespace group's.
    public void ForbidDevices() => kernel.ForbidDevices(process.ProcessGroup.MountTable);

    // kill: the note that ends a process of this group, as kill(2) posts one.
    public void Kill() => PostNote("kill");

    // A stream as a descriptor, for srv to post in /srv and mount to mount, as tlsclient leaves
    // its TLS conversation on fd 0.  The descriptor closes the stream when its last channel does.
    public int InstallStream(Stream stream)
    {
        ResourceOpenHandle handle = kernel.Streams.Install(stream);
        ResourceOperationContext context = kernel.Context(Pid, User);
        return process.Descriptors.Install(
            handle,
            () => kernel.Streams.ClunkAsync(handle, context, CancellationToken.None),
            closeOnExec: false);
    }

    public async Task ExecAsync(string path, IReadOnlyList<string> argv)
    {
        if (argv.Count == 0)
        {
            throw new SyscallException(Errors.BadArg);
        }

        string elem = path[(path.LastIndexOf('/') + 1)..];
        var interpreter = new List<string>();
        string image = path;
        byte[] header = await ReadHeaderAsync(image);
        ProgramMain? program;
        int indir = 0;
        while ((program = await LoadAsync(image, header)) is null)
        {
            int newline = header.AsSpan().StartsWith("#!"u8) ? Array.IndexOf(header, (byte)'\n') : -1;
            if (newline == -1)
            {
                throw new SyscallException(Errors.BadExec);
            }

            if (indir == 0)
            {
                interpreter.Add(path);
            }
            else if (indir >= MaxIndirection)
            {
                throw new SyscallException(Errors.BadExec);
            }

            List<string> tokens = Tokenize(Line(header.AsSpan(2, newline - 2)), MaxInterpreterArguments + 1);
            if (tokens.Count < 1 || tokens.Count > MaxInterpreterArguments)
            {
                throw new SyscallException(Errors.BadExec);
            }

            interpreter.InsertRange(0, tokens);
            image = tokens[0];
            header = await ReadHeaderAsync(image);
            indir++;
        }

        List<string> arguments = argv.ToList();
        if (indir > 0)
        {
            interpreter[0] = elem;
            arguments = [.. interpreter, .. argv.Skip(1)];
        }

        await process.Descriptors.CloseOnExecAsync();
        Text = elem;
        SaveArgs(arguments);
        Notify(null);
        await program(this, arguments);
        Exits("main");
    }

    // The loader's view of an image: the header is read and the loader chain chooses, without
    // changing the process, so a refusal leaves it as it was.
    public async ValueTask<ProgramMain?> LoadProgramAsync(string path)
    {
        byte[] header = await ReadHeaderAsync(path);
        return await LoadAsync(path, header);
    }

    /// <summary>Runs an already loaded program as this process, closing OCEXEC descriptors first.</summary>
    public async Task ExecLoadedAsync(ProgramMain program, string path, IReadOnlyList<string> argv)
    {
        string elem = path[(path.LastIndexOf('/') + 1)..];
        await process.Descriptors.CloseOnExecAsync();
        Text = elem;
        SaveArgs(argv);
        Notify(null);
        await program(this, argv);
        Exits("main");
    }

    /// <summary>Runs an already loaded program through the process's normal exit and termination path.</summary>
    public Task RunExecAsync(ProgramMain program, string path, IReadOnlyList<string> argv)
        => RunAsync(_ => ExecLoadedAsync(program, path, argv));

    /// <summary>Closes every descriptor this activation holds, as a process's end does.</summary>
    public async ValueTask CloseDescriptorsAsync()
    {
        foreach (DescriptorSlot slot in process.Descriptors.Snapshot())
        {
            try
            {
                await process.Descriptors.CloseAsync(slot.Number);
            }
            catch (ArgumentException)
            {
            }
            catch (SyscallException)
            {
            }
        }
    }

    /// <summary>Restores one shared descriptor into this activation at the same number and offset.</summary>
    public async ValueTask ImportDescriptorAsync(int fd, string path, int mode, long offset)
    {
        int temp = await calls.OpenAsync(path, new Plan9OpenRequest((byte)mode), CancellationToken.None);
        if (temp != fd)
        {
            await process.Descriptors.DuplicateAsync(temp, fd);
            await process.Descriptors.CloseAsync(temp);
        }

        if (offset != 0)
        {
            await calls.SeekAsync(fd, offset, Plan9SeekWhence.Set);
        }

        if (await HandleAsync(fd) is { } handle)
        {
            kernel.Names.AddOrUpdate(handle, Clean(path));
        }
    }

    // A loader's read of the image it claimed, as exec opens it; one longer than limit bytes is an
    // invalid exec header.
    public async Task<byte[]> ReadImageAsync(string path, int limit)
    {
        ResourceOpenHandle opened = await OpenExecutableAsync(path);
        try
        {
            var image = new MemoryStream();
            for (ReadOnlyMemory<byte> block; !(block = await plane.ReadAsync(opened, (ulong)image.Length, 8192, CancellationToken.None)).IsEmpty;)
            {
                if (image.Length + block.Length > limit)
                {
                    throw new SyscallException(Errors.BadExec);
                }

                image.Write(block.Span);
            }

            return image.ToArray();
        }
        finally
        {
            await plane.ClunkAsync(opened, kernel.Context(Pid, User), CancellationToken.None);
        }
    }

    /// <summary>fd2path: the rooted name the descriptor's file was opened or created by.</summary>
    public async ValueTask<string> Fd2PathAsync(int fd)
    {
        using Return returning = new(this, "Fd2path");
        ResourceOpenHandle handle = await HandleAsync(fd) ?? throw new SyscallException(Errors.BadFd);

        // Every descriptor not opened or created by name is a pipe's end, which devpipe names.
        return kernel.Names.TryGetValue(handle, out string? name) ? name : "#|/" + (await FStatAsync(fd)).Name;
    }

    /// <summary>iounit: the I/O unit the descriptor's open gave it; a descriptor that is not open has none.</summary>
    public async ValueTask<int> IoUnitAsync(int fd)
    {
        using Return returning = new(this, "Iounit");
        ResourceOpenHandle handle = await HandleAsync(fd) ?? throw new SyscallException(Errors.BadFd);
        return unchecked((int)handle.IoUnit);
    }

    /// <summary>millisec: the whole milliseconds elapsed on the kernel's clock since it booted, truncated as sys.m's int is.</summary>
    public int Millisec()
    {
        using Return returning = new(this, "Millisec");
        return unchecked((int)(long)kernel.Clock.GetElapsedTime(kernel.Booted).TotalMilliseconds);
    }

    /// <summary>sleep(2): at least the time asked for by the kernel's clock, or none; a note ends it, failing it "interrupted".</summary>
    public async ValueTask SleepAsync(long milliseconds)
    {
        using Return returning = new(this, "Sleep");
        using Interruption interruptible = Interruptible(CancellationToken.None);
        try
        {
            // A sleep of no time, or less, returns at once, before it looks for a note. A timer counts
            // whole milliseconds and may end a little early, so what is left is slept again.
            long start = kernel.Clock.GetTimestamp();
            TimeSpan wanted = TimeSpan.FromMilliseconds(Math.Max(milliseconds, 0));

            // Stryker disable once Equality : a delay of no time returns at once, before it looks at the token, as if it were not made
            for (TimeSpan left = wanted; left > TimeSpan.Zero; left = wanted - kernel.Clock.GetElapsedTime(start))
            {
                await Task.Delay(left, kernel.Clock, interruptible.Token);
            }
        }
        catch (OperationCanceledException)
        {
            throw new SyscallException(Errors.Interrupted);
        }
    }

    [DoesNotReturn]
    public void Exits(string? status) => throw new ExitException(IsReaped() ? reapNote! : status ?? string.Empty);

    public bool IsReaped() => reapNote is not null;

    // The helper registers how to stop its OS process; a REAP that arrived first runs it now. A
    // program that takes no notes of its own, as a Dis program does, has every note end it as a
    // kill does, with the note as its status: a note that waited for one of its calls to return
    // might never be taken.
    public void SetReaper(Func<string, Task> helper, bool everyNote = false)
    {
        string? note;
        lock (debug)
        {
            reaper = helper;
            reapsEveryNote = everyNote;
            note = reapNote;
            if (note is null && notes.Remove("kill"))
            {
                reapNote = note = "kill";
            }
            else if (note is null && everyNote && notes.Count > 0)
            {
                reapNote = note = notes[0];
                notes.Clear();
            }
        }

        if (note is not null)
        {
            _ = helper(note);
        }
    }

    public async Task ReapAsync(string note)
    {
        lock (debug)
        {
            if (IsReaped())
            {
                return;
            }

            reapNote = note;
        }

        if (reaper is not null)
        {
            await reaper(note);
        }
    }

    /// <summary>
    /// The fault past the process's stack, met by a program that recurses as deep as its input takes
    /// it where its stack would overflow, since .NET's own overflow ends all of Fog. The process dies of
    /// it as 9front's does, with no stack left for a handler, and the kernel says on descriptor 2 what
    /// it died of; 9front's note gives the fault's addresses too, which Fog has none of. As pexit, it
    /// never returns, and the frames it leaves are dropped, not unwound, as unwinding thousands of them
    /// takes minutes.
    /// </summary>
    public Task FaultAsync()
    {
        faulted.TrySetResult();
        return new TaskCompletionSource().Task;
    }

    public async Task<Waitmsg> WaitAsync(CancellationToken cancellationToken = default)
    {
        using Return returning = new(this, "Await");
        if (Volatile.Read(ref children) == 0)
        {
            throw new SyscallException(Errors.NoChild);
        }

        using Interruption interruptible = Interruptible(cancellationToken);
        Waitmsg message;
        try
        {
            message = await waits.Reader.ReadAsync(interruptible.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SyscallException(Errors.Interrupted);
        }

        Interlocked.Decrement(ref children);
        return message;
    }

    // The terminal status, for a host that kills or watches this process directly.
    public async Task<string> WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        await Waiting.UntilAsync(termination.Task, cancellationToken);
        return await termination.Task;
    }

    // Rendezvous does not exist yet, so its group needs nothing.
    // A spawned child, whose terminal message this process will receive.
    internal IResourceDataOperations? HostDevice(string provider) => kernel.HostDevices.GetValueOrDefault(provider);

    internal void Adopt(long childPid) => Interlocked.Increment(ref children);

    // What a pipe end has queued and whether it has hung up, for a program that waits on readiness;
    // null for a descriptor that is not a pipe's end.
    // Whether the process holds the tree: by its root or dot, or, unless that table has been looked
    // at already, by its namespace's mount table, which a live process's is never closed. A
    // process whose namespace has gone, as one may in the list the collector walks once it has
    // left, holds nothing.
    internal bool Holds(MountTree tree, HashSet<MountTable> seen)
    {
        bool In(ResourceHandle handle) => handle.Identity.Provider == MountDevice.Provider && handle.Identity.Device == tree.Device;
        try
        {
            if (process.Root.Frames.Concat(process.CurrentDirectory.Frames).Any(frame => In(frame.Handle)))
            {
                return true;
            }

            MountTable table = process.ProcessGroup.MountTable;
            return seen.Add(table) && table.Snapshot().MountHeads.Any(head => In(head.From) || head.Mounts.Any(mount => In(mount.Target)));
        }
        catch (NamespaceException error) when (error.Error == NamespaceError.NamespaceClosed)
        {
            return false;
        }
    }

    internal async ValueTask<(long Queued, bool HungUp)?> PipeReadinessAsync(int fd)
    {
        ResourceHandle end = (await HandleAsync(fd) ?? throw new SyscallException(Errors.BadFd)).Resource;
        return end.Identity.Provider == PipeDevice.Provider ? kernel.Pipes.Readiness(end) : null;
    }

    // procfds: the process's dot, then each open descriptor as procfdprint prints it: its number,
    // mode, device and its number, qid, iounit, offset and name. All of it is the channel's, its qid
    // as its open gave it, or a mounted directory's as its walk gave it, so no file's server is
    // asked, and one that does not answer holds nothing up.
    internal async Task<string> FdsAsync()
    {
        var text = new StringBuilder($"{Clean(NameOf(process.CurrentDirectory))}\n");
        foreach (DescriptorSlot slot in process.Descriptors.Snapshot().OrderBy(slot => slot.Number))
        {
            ResourceHandle resource = slot.Handle.Resource;
            long offset;
            try
            {
                offset = await calls.SeekAsync(slot.Number, 0, Plan9SeekWhence.Current);
            }
            catch (ArgumentException)
            {
                // Closed since.
                continue;
            }
            catch (NamespaceFidException)
            {
                // A directory's offset is where its reading has got to, which a seek does not give.
                offset = 0;
            }

            // %.2s of "r w rw" from the mode's place: two letters, or none for exec.
            int m = (slot.Handle.Mode & 3) * 2;
            string mode = "r w rw".Substring(Math.Min(m, 6), Math.Max(0, Math.Min(2, 6 - m)));
            (char type, uint dev) = KernelFileStats.Device(resource);

            // Only pipe's ends are not opened by a name; devpipe names them data and data1.
            string name = kernel.Names.TryGetValue(slot.Handle, out string? named) ? named : resource.Identity.Path == 0 ? "#|/data" : "#|/data1";
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"{slot.Number,3} {mode} {type} {dev,4} ({resource.Qid.Path:x16} {resource.Qid.Version} {(byte)resource.Qid.Type:x2}) {slot.Handle.IoUnit,5} {offset,8} {name}\n");
        }

        return text.ToString();
    }

    private static void Validate(RforkFlags flags)
    {
        static bool Both(RforkFlags flags, RforkFlags a, RforkFlags b) => (flags & (a | b)) == (a | b);
        if (Both(flags, RforkFlags.Fdg, RforkFlags.Cfdg) || Both(flags, RforkFlags.Nameg, RforkFlags.Cnameg) || Both(flags, RforkFlags.Envg, RforkFlags.Cenvg))
        {
            throw new SyscallException(Errors.BadArg);
        }

        // RFMEM is taken as given: a managed child shares what its body closes over.
        const RforkFlags implemented = RforkFlags.Proc | RforkFlags.Fdg | RforkFlags.Cfdg | RforkFlags.Nameg | RforkFlags.Cnameg
            | RforkFlags.Envg | RforkFlags.Cenvg | RforkFlags.Noteg | RforkFlags.Rend | RforkFlags.Mem | RforkFlags.Nowait | RforkFlags.Nomnt;
        if ((flags & ~implemented) != 0)
        {
            throw new NotSupportedException($"rfork flags {flags} are not implemented");
        }
    }

    private static NamespaceForkMode NamespaceMode(RforkFlags flags)
        => (flags & RforkFlags.Nameg) != 0 ? NamespaceForkMode.Copy : (flags & RforkFlags.Cnameg) != 0 ? NamespaceForkMode.Empty : NamespaceForkMode.Share;

    private static DescriptorForkMode DescriptorMode(RforkFlags flags)
        => (flags & RforkFlags.Fdg) != 0 ? DescriptorForkMode.Copy : (flags & RforkFlags.Cfdg) != 0 ? DescriptorForkMode.Empty : DescriptorForkMode.Share;

    private static bool Separator(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static string Line(ReadOnlySpan<byte> bytes)
    {
        int nul = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(nul < 0 ? bytes : bytes[..nul]);
    }

    // namec's checks of a name before it is evaluated.
    private static string? NamecProblem(string path)
        => path.Length == 0 ? Errors.EmptyName : Errors.NameProblem(path, slashOk: true) ?? (Errors.Blank(path) ? Errors.BlankName : null);

    // namec: an error once the name is walked, as a device's open or create gives, names the file,
    // unless the name has no element past its start, as . and a bare #-name have none.
    private static string Named(string path, string error)
    {
        int elements = Elements(path).Length;
        return Errors.Name(path, path.StartsWith('#') && elements == 1 ? 0 : elements, error);
    }

    private static void Namec(string path)
    {
        if (NamecProblem(path) is { } problem)
        {
            throw new SyscallException(problem);
        }
    }

    // validstat: a new name, unless it is "/", may not hold a slash or a bad character; one too long
    // for its 64-byte buffer is left to the file server. Fog refuses one of only white space, whatever its length.
    private static void ValidStat(Stat stat)
    {
        if (Encoding.UTF8.GetByteCount(stat.Name) + 1 <= 64 && stat.Name != "/" && Errors.NameProblem(stat.Name, slashOk: false) is { } problem)
        {
            throw new SyscallException(problem);
        }

        if (stat.Name.Length > 0 && string.IsNullOrWhiteSpace(stat.Name))
        {
            throw new SyscallException(Errors.BlankName);
        }
    }

    private static string[] Elements(string path)
        => path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(name => name != ".").ToArray();

    // cleanname: elements of . and empty ones dropped, and .. taking away the one before, if any.
    // A #-name keeps its device and spec, and what follows them is cleaned as a rooted name is, as
    // addelem puts no second slash after the #/ of the root device.
    private static string Clean(string name)
    {
        string start = "/";
        if (name.StartsWith('#'))
        {
            (_, start, name) = DeviceName(name);
        }

        var kept = new List<string>();
        foreach (string element in name.Split('/'))
        {
            if (element == "..")
            {
                if (kept.Count > 0)
                {
                    kept.RemoveAt(kept.Count - 1);
                }
            }
            else if (element is not ("" or "."))
            {
                kept.Add(element);
            }
        }

        return kept.Count == 0 ? start : start.EndsWith('/') ? start + string.Join('/', kept) : $"{start}/{string.Join('/', kept)}";
    }

    // The name a channel was reached by: from /, or from the device a #-name began at.
    private static string NameOf(NamespaceChannel channel)
    {
        // The root's frame is named /, which Clean takes as the start of a rooted name.
        return $"{channel.Frames[0].Name}/{string.Join('/', channel.VisiblePath)}";
    }

    // namec's #: the device's rune and its spec, up to the first slash after the rune, and the rest.
    private static (string Device, string Head, string Tail) DeviceName(string path)
    {
        string device = path.Length > 1 ? System.Text.Rune.GetRuneAt(path, 1).ToString() : string.Empty;
        int slash = path.IndexOf('/', 1 + device.Length);

        // Stryker disable once Equality : the slash is looked for past the #, so it is never at 0
        return slash < 0 ? (device, path, string.Empty) : (device, path[..slash], path[(slash + 1)..]);
    }

    private ProgramMain? ManagedProgram(byte[] header)
    {
        int newline = Array.IndexOf(header, (byte)'\n');
        return header.AsSpan().StartsWith(Managed) && newline != -1
            ? kernel.Program(Encoding.UTF8.GetString(header, Managed.Length, newline - Managed.Length))
            : null;
    }

    // dupopen's check is made within namec, which names the file in its error; the new descriptor is sysopen's.
    private async ValueTask<int> OpenDescriptorAsync(int fd, int mode, string path)
    {
        try
        {
            await CheckModeAsync(fd, mode);
        }
        catch (SyscallException error)
        {
            throw new SyscallException(Named(path, error.Message));
        }

        return await DupAsync(fd, -1);
    }

    // fdtochan's check of the mode against the descriptor's: any mode for one opened for reading and
    // writing, otherwise its own, with OEXEC counting as OREAD. One not open is left to the call.
    private async ValueTask CheckModeAsync(int fd, int mode)
    {
        ResourceOpenHandle? handle = await HandleAsync(fd);
        int opened = handle is null ? NinePConstants.ORDWR : DupDevice.OpenMode(handle.Mode);
        if (opened != NinePConstants.ORDWR && DupDevice.OpenMode(mode) != opened)
        {
            throw new SyscallException(Errors.BadUseFd);
        }
    }

    // fdtochan(fd, ORDWR, 0, 1): a channel open to read and write, held while it is used.
    private async Task<DescriptorLease> TransportAsync(int fd)
    {
        DescriptorLease transport;
        try
        {
            transport = process.Descriptors.Acquire(fd);
        }
        catch (ArgumentException)
        {
            throw new SyscallException(Errors.BadFd);
        }

        if ((transport.Handle.Mode & 3) != NinePConstants.ORDWR)
        {
            await transport.DisposeAsync();
            throw new SyscallException(Errors.BadUseFd);
        }

        return transport;
    }

    // mntattach's ac: a channel of the mount driver on the same connection as the mount, whose fid
    // the attach names as its afid.
    private async Task<uint> AuthenticatorAsync(int afd, ResourceOpenHandle transport)
    {
        await using DescriptorLease ac = await TransportAsync(afd);
        return kernel.Mounts.Opened(ac.Handle) is { } opened && opened.Connection.Transport == transport
            ? opened.Fid
            : throw new SyscallException(Errors.BadUseFd);
    }

    private int InstallPipe(ResourceOpenHandle handle, IPipeHost host)
    {
        try
        {
            return process.Descriptors.Install(handle, () => host.CloseAsync(handle, CancellationToken.None));
        }
        catch (ArgumentOutOfRangeException)
        {
            _ = host.CloseAsync(handle, CancellationToken.None);
            throw new SyscallException(Errors.NoFd);
        }
    }

    private async ValueTask<int> OpenPipeAsync(ResourceHandle end)
    {
        ResourceOpenHandle opened = await kernel.Pipes.OpenAsync(end, NinePConstants.ORDWR, kernel.Context(Pid, User), CancellationToken.None);
        ResourceOperationContext close = kernel.Context(Pid, User);
        try
        {
            return process.Descriptors.Install(opened, () => kernel.Pipes.ClunkAsync(opened, close, CancellationToken.None));
        }
        catch (ArgumentOutOfRangeException)
        {
            await kernel.Pipes.ClunkAsync(opened, close, CancellationToken.None);
            throw new SyscallException(Errors.NoFd);
        }
    }

    // namec's #: the device whose rune is given, as its attach gives its root; under RFNOMNT, only
    // the devices sysproc.c's nomntdevs leaves. #| makes no pipe yet, so it names no device.
    private ResourceHandle Attach(string device, string spec)
        => device == "s" && spec.Length > 0 && kernel.NoDevices(process.ProcessGroup.MountTable) ? throw new IOException(Errors.NoAttach) : Attach(device);

    private ResourceHandle Attach(string device)
    {
        var roots = new Dictionary<string, ResourceHandle>
        {
            ["c"] = ConsDevice.Root,
            ["d"] = DupDevice.Root,
            ["e"] = Environment.Root,
            ["p"] = ProcDevice.Root,
            ["I"] = IpDevice.Root,
            ["/"] = RootDevice.Root,
            ["R"] = kernel.Store,
            ["s"] = SrvDevice.Root,
            ["¤"] = CapDevice.Root,
        };
        ResourceHandle root = ownDevices.TryGetValue(device, out ResourceHandle? own) ? own : roots.TryGetValue(device, out ResourceHandle? found) ? found : throw new IOException(Errors.BadSharp);
        if (process.ProcessGroup.MountTable.MountsDisabled && !"|decp".Contains(device, StringComparison.Ordinal))
        {
            throw new IOException(Errors.NoAttach);
        }

        // chan.c's nodevs exceptions: pipes, the environment and srv.
        if (kernel.NoDevices(process.ProcessGroup.MountTable) && !"|es".Contains(device, StringComparison.Ordinal))
        {
            throw new IOException(Errors.NoAttach);
        }

        return root;
    }

    // The trees mounted from the channel the name opens to, or none.
    private async Task<IReadOnlyList<MountTree>> MountedFromAsync(string name)
    {
        int fd;
        try
        {
            fd = await OpenAsync(name, NinePConstants.OREAD);
        }
        catch (SyscallException)
        {
            return [];
        }

        try
        {
            return kernel.Mounts.TreesOn((await HandleAsync(fd))!);
        }
        finally
        {
            await CloseAsync(fd);
        }
    }

    // The first of the trees that is a member of the union on old, unmounted; each is named to
    // the namespace by its device, #M and its number.
    private async Task UnmountTreeAsync(string old, IReadOnlyList<MountTree> trees)
    {
        foreach (MountTree tree in trees)
        {
            ResourceHandle MountAttach(string device, string spec) => device == "M" ? tree.Root : Attach(device);
            try
            {
                await new NamespaceSyscalls(devices, MountAttach).UnmountAsync(process, old, tree.Device);
                return;
            }
            catch (NamespaceException error) when (error.Error == NamespaceError.UnionMemberNotFound)
            {
                // Not this one.
            }
        }

        throw new SyscallException(Errors.Union);
    }

    private (INamespaceDataPlane Plane, Plan9FileSyscalls Calls) Bind()
    {
        var local = new LocalNamespaceDataPlane(process.ProcessGroup.MountTable, devices);
        INamespaceDataPlane data = kernel.NamespaceDataPlane is { } group
            ? new DeviceRoutePlane(group, local, devices.Handles)
            : local;
        var localStats = new KernelFileStats(devices);
        IFileStatOperations fileStats = kernel.NamespaceDataPlane is null
            ? localStats
            : new PlaneFileStats(data, localStats, devices.Handles);
        return (data, new Plan9FileSyscalls(process, data, () => kernel.Context(Pid, User), fileStats: fileStats, attach: Attach));
    }

    private string SinkPath(string path)
        => Clean(path.StartsWith('/') || path.StartsWith('#') ? path : $"{NameOf(process.CurrentDirectory)}/{path}");

    private async ValueTask SinkInstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
    {
        if (kernel.DescriptorSink is { } sink)
        {
            await sink.InstallAsync(fd, path is null ? null : SinkPath(path), mode, offset, closeOnExec);
        }
    }

    private async ValueTask SinkCloseAsync(int fd)
    {
        if (kernel.DescriptorSink is { } sink)
        {
            await sink.CloseAsync(fd);
        }
    }

    private async ValueTask SinkDuplicateAsync(int source, int destination)
    {
        if (kernel.DescriptorSink is { } sink)
        {
            await sink.DuplicateAsync(source, destination);
        }
    }

    private async ValueTask SinkRenumberAsync(int source, int destination)
    {
        if (kernel.DescriptorSink is { } sink)
        {
            await sink.RenumberAsync(source, destination);
        }
    }

    private async ValueTask SinkOffsetAsync(int fd)
    {
        if (kernel.DescriptorSink is not { } sink)
        {
            return;
        }

        try
        {
            long now = await calls.SeekAsync(fd, 0, Plan9SeekWhence.Current);
            await sink.OffsetAsync(fd, now);
        }
        catch (ArgumentException)
        {
        }
        catch (SyscallException)
        {
        }
        catch (NamespaceFidException)
        {
        }
        catch (IOException)
        {
        }
    }

    private async ValueTask SinkOffsetAsync(int fd, long offset)
    {
        if (kernel.DescriptorSink is { } sink)
        {
            await sink.OffsetAsync(fd, offset);
        }
    }

    private RamFs EnvironmentFor(RforkFlags flags)
        => (flags & RforkFlags.Envg) != 0 ? Environment.Copy() : (flags & RforkFlags.Cenvg) != 0 ? kernel.NewEnvironment() : Environment;

    private async ValueTask<bool> ResolvesAsync(string path)
    {
        (NamespaceChannel start, string[] walked) = Begin(path);
        return (await plane.WalkAsync(start, walked, CancellationToken.None)).Complete(walked.Length);
    }

    // A managed program first, then whichever loader claims the header.
    private async ValueTask<int> NamedAsync(int fd, string path)
    {
        string rooted = path.StartsWith('/') || path.StartsWith('#') ? path : $"{NameOf(process.CurrentDirectory)}/{path}";
        if (await HandleAsync(fd) is { } handle)
        {
            kernel.Names.AddOrUpdate(handle, Clean(rooted));
        }

        return fd;
    }

    // The handle open as fd, looked up without copying the table; null when fd is not open.
    private async ValueTask<ResourceOpenHandle?> HandleAsync(int fd)
    {
        DescriptorLease lease;
        try
        {
            lease = process.Descriptors.Acquire(fd);
        }
        catch (ArgumentException)
        {
            return null;
        }

        await using (lease)
        {
            return lease.Handle;
        }
    }

    private async ValueTask<ProgramMain?> LoadAsync(string path, byte[] header)
    {
        if (ManagedProgram(header) is { } managed)
        {
            return managed;
        }

        foreach (ExecLoader loader in kernel.Loaders)
        {
            if (await loader(this, path, header, ExecCancellation) is { } program)
            {
                return program;
            }
        }

        return null;
    }

    private async Task<byte[]> ReadHeaderAsync(string path)
    {
        ResourceOpenHandle opened = await OpenExecutableAsync(path);
        try
        {
            return (await plane.ReadAsync(opened, 0, HeaderSize, CancellationToken.None)).ToArray();
        }
        finally
        {
            await plane.ClunkAsync(opened, kernel.Context(Pid, User), CancellationToken.None);
        }
    }

    private async Task<ResourceOpenHandle> OpenExecutableAsync(string path)
    {
        NamespaceChannel file = await ResolveAsync(path);
        if (file.Current.IsDirectory)
        {
            throw new SyscallException(Errors.Name(path, Elements(path).Length, Errors.ExecDirectory));
        }

        try
        {
            return await plane.OpenAsync(file, NinePConstants.OEXEC, kernel.Context(Pid, User), CancellationToken.None);
        }
        catch (IOException error)
        {
            throw new SyscallException(Named(path, error.Message));
        }
    }

    private async Task<NamespaceChannel> ResolveAsync(string path)
    {
        Namec(path);
        (NamespaceChannel start, string[] names) = Begin(path);
        NamespaceWalkResult walked = await plane.WalkAsync(start, names, CancellationToken.None);
        return walked.Complete(names.Length) ? walked.Channel : throw NameError(path, walked);
    }

    // devopen: a directory opens only for reading, unless its device says otherwise.
    private async Task<SyscallException> DirectoryOpenRefusedAsync(string path, int mode)
    {
        NamespaceChannel directory = await ResolveAsync(path);
        return new SyscallException(Named(path, devices.Device(directory.Current) is IDirectoryOpenRefusal device ? device.Refusal((byte)mode) : Errors.Permission));
    }

    private async Task<SyscallException> NotFoundAsync(string path)
    {
        (NamespaceChannel start, string[] names) = Begin(path);
        return NameError(path, await plane.WalkAsync(start, names, CancellationToken.None));
    }

    // The name as far as the walk went; a #-name's device counts as its first element.
    private SyscallException NameError(string path, NamespaceWalkResult walked)
    {
        int head = path.StartsWith('#') ? 1 : 0;
        return walked.Channel.Current.IsDirectory
            ? new(Errors.Name(path, walked.Qids.Count + 1 + head, Errors.NotExist))
            : new(Errors.Name(path, walked.Qids.Count + head, Errors.NotDirectory));
    }

    // namec: / starts at the root, # at the device it names, and anything else at dot.
    private (NamespaceChannel Start, string[] Names) Begin(string path)
    {
        if (!path.StartsWith('#'))
        {
            return (path.StartsWith('/') ? process.Root.Clone() : process.CurrentDirectory.Clone(), Elements(path));
        }

        // No device of Fog's takes a spec.
        (string device, string head, string rest) = DeviceName(path);
        try
        {
            ResourceHandle root = Attach(device);
            return (NamespaceChannel.Restore([new ChannelFrame(head, root)]), Elements(rest));
        }
        catch (IOException error)
        {
            throw new SyscallException(error.Message);
        }
    }

    private async Task RunAsync(Func<Process, Task> body)
    {
        Task<string> running = StatusAsync(body);
        string status;
        if (await Task.WhenAny(running, faulted.Task) == running)
        {
            status = await running;
        }
        else
        {
            status = Fault;
            await PprintAsync($"suicide: {status}\n");
        }

        Exit();
        termination.TrySetResult(status);
        await kernel.Table.TerminateAsync(Pid);
        released.TrySetResult();
        parent?.Deliver(new Waitmsg(Pid, status.Length == 0 ? string.Empty : $"{Text} {Pid}: {status}"));
    }

    private async Task<string> StatusAsync(Func<Process, Task> body)
    {
        try
        {
            await body(this);
            return "main";
        }
        catch (ExitException exit)
        {
            return exit.Message;
        }
        catch (Exception error)
        {
            return "sys: " + error.Message;
        }
    }

    // pprint: the message on the process's descriptor 2 after its name and pid, or nowhere if that
    // descriptor is not open or not written.
    private async Task PprintAsync(string message)
    {
        try
        {
            await WriteAsync(2, Encoding.UTF8.GetBytes($"{Text} {Pid}: {message}"));
        }
        catch (SyscallException)
        {
        }
    }

    private void Deliver(Waitmsg message) => waits.Writer.TryWrite(message);
}
