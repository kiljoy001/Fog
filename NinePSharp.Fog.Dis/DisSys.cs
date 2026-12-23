using System.Text;
using DisVM;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Dis;

// $Sys made of the process's own kernel calls, as emu's sysmod is made of kopen, kread and the rest
// (fog-v1-profiles/Dis.md, "Sys is the kernel"). A call that waits for the kernel parks only its
// Prog. A failing call returns what sys.m gives for failure and sets the error string %r formats
// to the kernel's own text. Slice 1 binds what Inferno's echo and cat need; slice 2 binds the file,
// descriptor and namespace calls on the process's environment; the functions that need no kernel
// come from the VM. fversion is a failing stub until a later slice, and export, file2chan, the
// network calls and the Prog calls stay unbound.
internal static class DisSys
{
    // sysmod.h's Runtab entry for fauth, which disvm-sharp 0.1.2's SysNative.Signatures omits.
    private const int FauthSignature = 0x20ccc34b;

    // The type hashes limbo -t gives sys.m's dial, announce and listen, in both word sizes.
    private const int DialSignature = 0x29e90174;
    private const int AnnounceSignature = 0xb7c4ac0;
    private const int ListenSignature = unchecked((int)0xb97416e0);

    // sys.m's pctl flags.
    private const int PctlNewFd = 1 << 0;
    private const int PctlForkFd = 1 << 1;
    private const int PctlNewNs = 1 << 2;
    private const int PctlForkNs = 1 << 3;
    private const int PctlNewPgrp = 1 << 4;
    private const int PctlNoDevs = 1 << 5;
    private const int PctlNewEnv = 1 << 6;
    private const int PctlForkEnv = 1 << 7;

    public static DisNativeModule Create(Process process) => Create(process, new DisProgs(process));

    // $Sys for a run whose pctl gives each environment it makes to progs, for the run to end.
    public static DisNativeModule Create(Process process, DisProgs progs)
    {
        var sys = new Calls(process, progs);
        return SysNative.AddPure(new DisNativeModule("Sys"))
            .Export("fildes", SysNative.Signatures["fildes"], sys.Fildes)
            .Export("open", SysNative.Signatures["open"], sys.Open)
            .Export("create", SysNative.Signatures["create"], sys.Create)
            .Export("read", SysNative.Signatures["read"], sys.Read)
            .Export("readn", SysNative.Signatures["readn"], sys.ReadN)
            .Export("pread", SysNative.Signatures["pread"], sys.PRead)
            .Export("write", SysNative.Signatures["write"], sys.Write)
            .Export("pwrite", SysNative.Signatures["pwrite"], sys.PWrite)
            .Export("seek", SysNative.Signatures["seek"], sys.Seek)
            .Export("dup", SysNative.Signatures["dup"], sys.Dup)
            .Export("fd2path", SysNative.Signatures["fd2path"], sys.Fd2Path)
            .Export("iounit", SysNative.Signatures["iounit"], sys.IoUnit)
            .Export("stat", SysNative.Signatures["stat"], sys.Stat)
            .Export("fstat", SysNative.Signatures["fstat"], sys.FStat)
            .Export("wstat", SysNative.Signatures["wstat"], sys.WStat)
            .Export("fwstat", SysNative.Signatures["fwstat"], sys.FWStat)
            .Export("dirread", SysNative.Signatures["dirread"], sys.DirRead)
            .Export("remove", SysNative.Signatures["remove"], sys.Remove)
            .Export("chdir", SysNative.Signatures["chdir"], sys.Chdir)
            .Export("bind", SysNative.Signatures["bind"], sys.Bind)
            .Export("mount", SysNative.Signatures["mount"], sys.Mount)
            .Export("unmount", SysNative.Signatures["unmount"], sys.Unmount)
            .Export("fauth", FauthSignature, sys.Fauth)
            .Export("pipe", SysNative.Signatures["pipe"], sys.Pipe)
            .Export("werrstr", SysNative.Signatures["werrstr"], sys.Werrstr)
            .Export("sleep", SysNative.Signatures["sleep"], sys.Sleep)
            .Export("millisec", SysNative.Signatures["millisec"], sys.Millisec)
            .Export("fversion", SysNative.Signatures["fversion"], sys.Fversion)
            .Export("print", SysNative.Signatures["print"], sys.Print)
            .Export("fprint", SysNative.Signatures["fprint"], sys.Fprint)
            .Export("pctl", SysNative.Signatures["pctl"], sys.Pctl)
            .Export("export", SysNative.Signatures["export"], sys.Export)
            .Export("dial", DialSignature, sys.Dial)
            .Export("announce", AnnounceSignature, sys.Announce)
            .Export("listen", ListenSignature, sys.Listen)
            .Export("stream", SysNative.Signatures["stream"], sys.Stream);
    }

    // Inferno names the file first, '/x' file does not exist, where 9front's namec gives the error
    // first, file does not exist: '/x'; Inferno programs read the end of the text, as sh's
    // nonexistent does, so a Dis program is given the kernel's words in Inferno's order.
    internal static string InfernoOrder(string error)
        => error.LastIndexOf(": '", StringComparison.Ordinal) is int at and > 0 && error.EndsWith('\'')
            ? $"{error[(at + 2)..]} {error[..at]}"
            : error;

    private sealed class Calls(Process first, DisProgs progs)
    {
        // kdirread asks the device for one block of directory entries; 2048 is DIRREADLIM.
        private const int DirectoryBlock = 2048;
        private const string BadDirectory = "bad directory format";
        private const string NotSupported = "not supported";

        // sys.m's EXPASYNC.
        private const int ExpAsync = 1;

        // fildes(fd): a new descriptor duplicating fd, as Sys_fildes's kdup(fd, -1); nil when fd is
        // not open.
        public void Fildes(DisVm vm, DisFrame frame)
        {
            int fd = vm.ReadArgWord(frame, 0);
            Park(vm, frame, Of(vm).DupAsync(fd, -1).AsTask(), duplicate => vm.SetReturnHandle(frame, NewFd(vm, duplicate)), () => vm.SetReturnHandle(frame, -1));
        }

        public void Open(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            int mode = vm.ReadArgWord(frame, 1);
            Park(vm, frame, Of(vm).OpenAsync(path, mode).AsTask(), fd => vm.SetReturnHandle(frame, NewFd(vm, fd)), () => vm.SetReturnHandle(frame, -1));
        }

        // create(s, mode, perm), as Sys_create: nil when the kernel refuses the name, the mode or the
        // permission, and a new descriptor otherwise.
        public void Create(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            int mode = vm.ReadArgWord(frame, 1);
            uint perm = unchecked((uint)vm.ReadArgWord(frame, 2));
            Park(vm, frame, Of(vm).CreateAsync(path, mode, perm).AsTask(), fd => vm.SetReturnHandle(frame, NewFd(vm, fd)), () => vm.SetReturnHandle(frame, -1));
        }

        // read(fd, buf, n), as Sys_read: 0 for a nil buf or a negative n, else at most n bytes and at
        // most buf's length into buf from its start; a read of none still asks the kernel, which
        // refuses a bad descriptor.
        public void Read(DisVm vm, DisFrame frame)
        {
            int count = vm.ReadArgWord(frame, 2);
            if (vm.ReadArgRef(frame, 1) is not DisArray buffer || count < 0)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            Park(vm, frame, Of(vm).ReadAsync(Fd(vm, frame, 0), Math.Min(count, buffer.Length)).AsTask(), data =>
            {
                data.Span.CopyTo(buffer.Data.AsSpan(buffer.Offset, data.Length));
                vm.SetReturnWord(frame, data.Length);
            });
        }

        // readn(fd, buf, n), as Sys_readn: readn loops kread until n bytes, stops at end of file or
        // error, and returns the bytes read so far; when nothing was read it returns the read's own
        // result, -1 for an error, and leaves that error set.
        public void ReadN(DisVm vm, DisFrame frame)
        {
            int count = vm.ReadArgWord(frame, 2);

            // Stryker disable once Equality : a readn of 0 reads nothing whether it returns here or loops no times
            if (vm.ReadArgRef(frame, 1) is not DisArray buffer || count < 0)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            Park(vm, frame, ReadNAsync(Of(vm), Fd(vm, frame, 0), buffer, Math.Min(count, buffer.Length)), result =>
            {
                if (result.Error is not null)
                {
                    vm.LastError = result.Error;
                }

                vm.SetReturnWord(frame, result.Count);
            });
        }

        // pread(fd, buf, n, off), as Sys_pread: as read, at off, leaving the descriptor's offset.
        public void PRead(DisVm vm, DisFrame frame)
        {
            int count = vm.ReadArgWord(frame, 2);
            if (vm.ReadArgRef(frame, 1) is not DisArray buffer || count < 0)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            long offset = vm.Layout.ReadBig(frame.Data, BigOffset(vm, 3));
            Park(vm, frame, Of(vm).PReadAsync(Fd(vm, frame, 0), Math.Min(count, buffer.Length), offset).AsTask(), data =>
            {
                data.Span.CopyTo(buffer.Data.AsSpan(buffer.Offset, data.Length));
                vm.SetReturnWord(frame, data.Length);
            });
        }

        // write(fd, buf, n), as Sys_write: 0 for a nil buf or a negative n, else the first n bytes
        // of buf, at most its length.
        public void Write(DisVm vm, DisFrame frame)
        {
            int count = vm.ReadArgWord(frame, 2);
            if (vm.ReadArgRef(frame, 1) is not DisArray buffer || count < 0)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            byte[] data = buffer.Data.AsSpan(buffer.Offset, Math.Min(count, buffer.Length)).ToArray();
            Park(vm, frame, Of(vm).WriteAsync(Fd(vm, frame, 0), data).AsTask(), written => vm.SetReturnWord(frame, written));
        }

        // pwrite(fd, buf, n, off), as Sys_pwrite: as write, at off, leaving the descriptor's offset.
        public void PWrite(DisVm vm, DisFrame frame)
        {
            int count = vm.ReadArgWord(frame, 2);
            if (vm.ReadArgRef(frame, 1) is not DisArray buffer || count < 0)
            {
                vm.SetReturnWord(frame, 0);
                return;
            }

            long offset = vm.Layout.ReadBig(frame.Data, BigOffset(vm, 3));
            byte[] data = buffer.Data.AsSpan(buffer.Offset, Math.Min(count, buffer.Length)).ToArray();
            Park(vm, frame, Of(vm).PWriteAsync(Fd(vm, frame, 0), data, offset).AsTask(), written => vm.SetReturnWord(frame, written));
        }

        // seek(fd, off, start), as Sys_seek: the new offset, or -1 and the kernel's error.
        public void Seek(DisVm vm, DisFrame frame)
        {
            int at = BigOffset(vm, 1);
            long offset = vm.Layout.ReadBig(frame.Data, at);
            int start = vm.Layout.ReadWord(frame.Data, at + 8);
            Park(vm, frame, Of(vm).SeekAsync(Fd(vm, frame, 0), offset, start).AsTask(), to => vm.SetReturnBig(frame, to), () => vm.SetReturnBig(frame, -1));
        }

        // dup(old, new), as Sys_dup: kdup's result, which is old's number when new is -1 and new
        // otherwise, or -1.
        public void Dup(DisVm vm, DisFrame frame)
        {
            int old = vm.ReadArgWord(frame, 0);
            int target = vm.ReadArgWord(frame, 1);
            Park(vm, frame, Of(vm).DupAsync(old, target).AsTask(), fd => vm.SetReturnWord(frame, fd));
        }

        // fd2path(fd), as Sys_fd2path: the rooted name the descriptor was opened by, nil on failure.
        public void Fd2Path(DisVm vm, DisFrame frame)
            => Park(vm, frame, Of(vm).Fd2PathAsync(Fd(vm, frame, 0)).AsTask(), path => vm.SetReturnHandle(frame, vm.Heap.NewString(path).Handle));

        // iounit(fd), as Sys_iounit: kiounit's unit, and 0 for a descriptor that is not open, whose
        // error text the kernel still sets.
        public void IoUnit(DisVm vm, DisFrame frame)
            => Park(vm, frame, Of(vm).IoUnitAsync(Fd(vm, frame, 0)).AsTask(), unit => vm.SetReturnWord(frame, unit), () => vm.SetReturnWord(frame, 0));

        // stat(s), as Sys_stat: (0, the Dir) or (-1, zerodir).
        public void Stat(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            int at = DisDir.Offset(vm.Layout, offset);
            Park(
                vm,
                frame,
                Of(vm).StatAsync(path).AsTask(),
                stat =>
                {
                    DisDir.Write(vm, buffer, at, DisDir.Of(stat));
                    vm.Layout.WriteWord(buffer, offset, 0);
                },
                () => FailedDir(vm, buffer, offset, at));
        }

        // fstat(fd), as Sys_fstat: as stat, for the descriptor's file.
        public void FStat(DisVm vm, DisFrame frame)
        {
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            int at = DisDir.Offset(vm.Layout, offset);
            Park(
                vm,
                frame,
                Of(vm).FStatAsync(Fd(vm, frame, 0)).AsTask(),
                stat =>
                {
                    DisDir.Write(vm, buffer, at, DisDir.Of(stat));
                    vm.Layout.WriteWord(buffer, offset, 0);
                },
                () => FailedDir(vm, buffer, offset, at));
        }

        // wstat(s, d), as Sys_wstat: packdir's Dir to the kernel, 0 or -1.
        public void WStat(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            Park(vm, frame, WStatAsync(Of(vm), path, ReadDir(vm, frame, 1)), _ => vm.SetReturnWord(frame, 0));
        }

        // fwstat(fd, d), as Sys_fwstat: as wstat, for the descriptor's file.
        public void FWStat(DisVm vm, DisFrame frame)
            => Park(vm, frame, FWStatAsync(Of(vm), Fd(vm, frame, 0), ReadDir(vm, frame, 1)), _ => vm.SetReturnWord(frame, 0));

        // dirread(fd), as Sys_dirread: one kdirread, the entries that one read held, 0 at the end,
        // -1 on failure.
        public void DirRead(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            Park(
                vm,
                frame,
                DirReadAsync(Of(vm), fd),
                result =>
                {
                    if (result.Error is not null)
                    {
                        vm.LastError = result.Error;
                    }

                    vm.Layout.WriteWord(buffer, offset, result.Count);
                    if (result.Entries is null || result.Entries.Count == 0)
                    {
                        vm.Layout.WriteHandle(buffer, offset + vm.Layout.WordBytes, -1);
                        return;
                    }

                    int size = DisDir.Size(vm.Layout);

                    // A synthetic Dir array type: id 0, as the heap reads only its size and pointer map.
                    var type = new DisTypeDescriptor { Id = 0, Size = size, PointerMap = [0xf0], FileOffset = 0 };
                    DisArray entries = vm.Heap.AllocateArray(type, result.Entries.Count);
                    for (int i = 0; i < result.Entries.Count; i++)
                    {
                        DisDir.Write(vm, entries.Data.AsSpan(entries.Offset + (i * size), size), 0, DisDir.Of(result.Entries[i]));
                    }

                    vm.Layout.WriteHandle(buffer, offset + vm.Layout.WordBytes, entries.Handle);
                });
        }

        public void Remove(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            Park(vm, frame, RemoveAsync(Of(vm), path), _ => vm.SetReturnWord(frame, 0));
        }

        public void Chdir(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            Park(vm, frame, ChdirAsync(Of(vm), path), _ => vm.SetReturnWord(frame, 0));
        }

        public void Bind(DisVm vm, DisFrame frame)
        {
            string name = vm.ReadArgString(frame, 0) ?? string.Empty;
            string old = vm.ReadArgString(frame, 1) ?? string.Empty;
            var flags = (MountFlags)vm.ReadArgWord(frame, 2);
            Park(vm, frame, BindAsync(Of(vm), name, old, flags), _ => vm.SetReturnWord(frame, 0));
        }

        public void Mount(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);
            int afd = Fd(vm, frame, 1);
            string old = vm.ReadArgString(frame, 2) ?? string.Empty;
            var flags = (MountFlags)vm.ReadArgWord(frame, 3);

            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string spec = vm.ReadArgString(frame, 4) ?? string.Empty;
            Park(vm, frame, MountAsync(Of(vm), fd, afd, old, flags, spec), _ => vm.SetReturnWord(frame, 0));
        }

        // unmount(s1, s2), as Sys_unmount: every mount on s2, or the one from s1 when s1 is not
        // empty or nil. kunmount treats an empty s1 as no name at all.
        public void Unmount(DisVm vm, DisFrame frame)
        {
            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string name = vm.ReadArgString(frame, 0) ?? string.Empty;
            string old = vm.ReadArgString(frame, 1) ?? string.Empty;
            Park(vm, frame, UnmountAsync(Of(vm), name.Length == 0 ? null : name, old), _ => vm.SetReturnWord(frame, 0));
        }

        // export(c, dir, flag), as Sys_export: the tree under dir served on c, in an environment
        // sharing the caller's namespace and env groups with only c open; with EXPASYNC the call
        // returns at once, otherwise when the connection ends.
        public void Export(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);

            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string dir = vm.ReadArgString(frame, 1) ?? string.Empty;
            bool async = (vm.ReadArgWord(frame, 2) & ExpAsync) != 0;
            Park(vm, frame, ExportAsync(Of(vm), fd, dir, async), result => vm.SetReturnWord(frame, result));
        }

        // stream(src, dst, bufsiz), as Sys_stream: src copied to dst until it ends, in writes of
        // bufsiz bytes gathered from as many reads as fill them, and what is left at the end; the
        // bytes written. A write that falls short ends the copy, its bytes not counted.
        public void Stream(DisVm vm, DisFrame frame)
        {
            int src = Fd(vm, frame, 0);
            int dst = Fd(vm, frame, 1);
            int size = vm.ReadArgWord(frame, 2);
            CancellationToken ending = vm.ProgHost is DisProg prog ? prog.Ending : CancellationToken.None;
            Park(vm, frame, StreamAsync(Of(vm), src, dst, size, ending), total => vm.SetReturnWord(frame, total));
        }

        // dial(addr, local), as Sys_dial: through /net in the calling Prog's namespace, as dial(2)
        // does; 0 and the call's data, ctl and directory, or -1 and a Connection whose descriptors
        // are nil.
        public void Dial(DisVm vm, DisFrame frame)
        {
            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string addr = vm.ReadArgString(frame, 0) ?? string.Empty;
            string? local = vm.ReadArgString(frame, 1) is { Length: > 0 } given ? given : null;
            Process process = Of(vm);
            Connected(vm, frame, Net.DialCtlAsync(process, addr, local), call => (call.Data, call.Ctl, call.Dir));
        }

        // announce(addr), as Sys_announce: 0 and the announced conversation's ctl and directory, its
        // data nil, or -1.
        public void Announce(DisVm vm, DisFrame frame)
        {
            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string addr = vm.ReadArgString(frame, 0) ?? string.Empty;
            Connected(vm, frame, Net.AnnounceAsync(Of(vm), addr), announced => (-1, announced.Ctl, announced.Dir));
        }

        // listen(c), as Sys_listen: the next call to c's directory; 0 and the call's ctl and
        // directory, its data nil until the program opens the directory's data, or -1. Only c.dir
        // is read, as klisten's.
        public void Listen(DisVm vm, DisFrame frame)
        {
            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string dir = vm.ReadArgString(frame, 2) ?? string.Empty;
            Connected(vm, frame, Net.ListenAsync(Of(vm), dir), call => (-1, call.Ctl, call.Dir));
        }

        // fauth(fd, aname), as Sys_fauth: the authentication channel's descriptor, nil on failure.
        public void Fauth(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);

            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string aname = vm.ReadArgString(frame, 1) ?? string.Empty;
            Park(vm, frame, Of(vm).FauthAsync(fd, aname).AsTask(), auth => vm.SetReturnHandle(frame, NewFd(vm, auth)), () => vm.SetReturnHandle(frame, -1));
        }

        // pipe(fds), as Sys_pipe: an array shorter than two is -1 and left alone; otherwise both
        // slots are new descriptors and the result is 0.
        public void Pipe(DisVm vm, DisFrame frame)
        {
            if (vm.ReadArgRef(frame, 0) is not DisArray fds || fds.Length < 2)
            {
                vm.SetReturnWord(frame, -1);
                return;
            }

            Park(vm, frame, Of(vm).PipeAsync().AsTask(), ends =>
            {
                vm.Layout.WriteHandle(fds.Data, fds.Offset, NewFd(vm, ends.First));
                vm.Layout.WriteHandle(fds.Data, fds.Offset + fds.ElementType.Size, NewFd(vm, ends.Second));
                vm.SetReturnWord(frame, 0);
            });
        }

        // pctl(flags, movefd), as Sys_pctl: the calling Prog's environment changed as flags say, in
        // Sys_pctl's order, descriptors, then namespace, then environment group, then NODEVS, and
        // the Prog's id. A change of group gives the Prog an environment of its own, forked from the
        // one it had, which the Progs it spawns share; NEWPGRP makes the Prog a group of its own,
        // which killgrp ends. Sys_pctl makes the new Prog group first.
        public void Pctl(DisVm vm, DisFrame frame)
        {
            int flags = vm.ReadArgWord(frame, 0);
            int[] movefd = Words(vm.ReadArgRef(frame, 1) as DisList);
            Park(vm, frame, PctlAsync(vm, flags, movefd), id => vm.SetReturnWord(frame, id));
        }

        // werrstr(s), as Sys_werrstr: the Prog's error string, nil as "", and 0.
        public void Werrstr(DisVm vm, DisFrame frame)
        {
            vm.LastError = vm.ReadArgString(frame, 0) ?? string.Empty;
            vm.SetReturnWord(frame, 0);
        }

        // sleep(period), as Sys_sleep: a period that is not positive returns 0 without asking the
        // kernel; a sleep parks the Prog until the kernel's clock has passed it.
        public void Sleep(DisVm vm, DisFrame frame)
        {
            int period = vm.ReadArgWord(frame, 0);

            // Stryker disable once Equality : a sleep of 0 returns at once whether it returns here or asks the kernel for no time
            if (period <= 0)
            {
                vm.SetReturnWord(frame, 0);

                // Stryker disable once Statement : a sleep of no time returns at once through either path
                return;
            }

            Park(vm, frame, SleepAsync(Of(vm), period), _ => vm.SetReturnWord(frame, 0));
        }

        // millisec(), as Sys_millisec: the kernel's millisecond clock since it booted.
        public void Millisec(DisVm vm, DisFrame frame)
            => vm.SetReturnWord(frame, Of(vm).Millisec());

        // fversion(fd, msize, version): a later slice binds it on the mount driver. Until then a
        // module loads but the call fails, never succeeding silently.
        public void Fversion(DisVm vm, DisFrame frame)
        {
            vm.SetReturnTwoHandles(frame, -1, -1);
            vm.LastError = NotSupported;
        }

        // print(fmt, ...): the formatted text on descriptor 1; the bytes written. A nil fmt is "",
        // as string2c makes it.
        public void Print(DisVm vm, DisFrame frame)
        {
            // Stryker disable once String : limbo refuses a format that is not a string constant, so no compiled module passes nil
            WriteText(vm, frame, 1, SysNative.Format(vm, frame, vm.ReadArgString(frame, 0) ?? string.Empty, 1));
        }

        public void Fprint(DisVm vm, DisFrame frame)
        {
            // Stryker disable once String : limbo refuses a format that is not a string constant, so no compiled module passes nil
            WriteText(vm, frame, Fd(vm, frame, 0), SysNative.Format(vm, frame, vm.ReadArgString(frame, 1) ?? string.Empty, 2));
        }

        private static int[] Words(DisList? list)
        {
            var words = new List<int>();
            for (; list is not null; list = list.Tail)
            {
                words.Add(list.HeadData is { Length: >= 4 } raw ? BitConverter.ToInt32(raw, 0) : list.Head.AsInt);
            }

            return [.. words];
        }

        // Stryker disable once Boolean : nothing reads a DisFd's flags; the kernel checks the descriptor's own mode

        // fdchk: a nil FD is descriptor -1, which the kernel refuses with its own error.
        private static int Fd(DisVm vm, DisFrame frame, int argument) => vm.ReadArgRef(frame, argument) is DisFd fd ? fd.Fd : -1;

        // A failed stat or fstat: -1 and zerodir, where inferno.c leaves the tuple as it was.
        private static void FailedDir(DisVm vm, byte[] buffer, int offset, int at)
        {
            vm.Layout.WriteWord(buffer, offset, -1);
            DisDir.WriteNull(vm, buffer, at);
        }

        // The native ABI aligns a big argument to 8 bytes after the words before it, as runtimes'
        // _pad44 before LONG off and _pad36 before seek's do, so ArgumentOffset alone is a 32-bit lie.
        private static int BigOffset(DisVm vm, int argument) => DisDir.BigArgumentOffset(vm.Layout, vm.ArgumentOffset(argument));

        // packdir: the Dir argument of wstat and fwstat, which the native ABI passes inline after the
        // word before it (runt.h's F_Sys_wstat has Sys_Dir d, not a handle), 8-aligned as its big
        // fields need.
        private static Stat ReadDir(DisVm vm, DisFrame frame, int argument)
        {
            int at = DisDir.BigArgumentOffset(vm.Layout, vm.ArgumentOffset(argument));
            return DisDir.ToStat(DisDir.Read(vm, frame.Data.AsSpan(at, DisDir.Size(vm.Layout)), 0));
        }

        // Parks the calling Prog on a kernel call; its result, or the kernel's error, is written
        // back when the Prog runs again. A word result of -1 is the failure unless one is given.
        // The export served, its environment ended with the connection.
        private static async Task ServeAsync(ExportFs export, DisEnvironment environment)
        {
            try
            {
                await export.ServeAsync();
            }
            finally
            {
                environment.Release();
            }
        }

        private static void Park<T>(DisVm vm, DisFrame frame, Task<T> call, Action<T> done, Action? failed = null)
            => vm.BlockCurrentOn(call, () =>
            {
                try
                {
                    done(call.GetAwaiter().GetResult());
                }
                catch (SyscallException error)
                {
                    vm.LastError = InfernoOrder(error.Message);
                    if (failed is null)
                    {
                        vm.SetReturnWord(frame, -1);
                    }
                    else
                    {
                        failed();
                    }
                }
            });

        // A (int, Connection) result: the Connection follows the int, its dfd, cfd and dir; a
        // descriptor of -1 is nil. On failure both descriptors are nil and dir is left, as
        // Sys_dial's destroy of t1's descriptors leaves it.
        private void Connected<T>(DisVm vm, DisFrame frame, Task<T> call, Func<T, (int Data, int Ctl, string Dir)> made)
        {
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            int at = offset + vm.Layout.WordBytes;
            int w = vm.Layout.WordBytes;
            Park(
                vm,
                frame,
                call,
                result =>
                {
                    (int data, int ctl, string dir) = made(result);
                    vm.Layout.WriteHandle(buffer, at, data < 0 ? -1 : NewFd(vm, data));
                    vm.Layout.WriteHandle(buffer, at + w, NewFd(vm, ctl));
                    vm.Layout.WriteHandle(buffer, at + (2 * w), vm.Heap.NewString(dir).Handle);
                    vm.Layout.WriteWord(buffer, offset, 0);
                },
                () =>
                {
                    vm.Layout.WriteHandle(buffer, at, -1);
                    vm.Layout.WriteHandle(buffer, at + w, -1);
                    vm.Layout.WriteWord(buffer, offset, -1);
                });
        }

        // The calling Prog's environment: the one pctl gave it, or the process's own.
        private Process Of(DisVm vm) => vm.ProgHost is DisProg prog ? prog.Environment.Process : first;

        private int NewFd(DisVm vm, int fd)
        {
            DisFd made = vm.Heap.NewFd(fd, readable: true, writable: true);

            // The group it is open in, which the heap's drop of its last reference closes it in.
            made.Host = Of(vm);
            return made.Handle;
        }

        // Everything of the VM is read before the first await, while the call runs as its Prog.
        private async Task<int> PctlAsync(DisVm vm, int flags, int[] movefd)
        {
            int id = vm.CurrentProgId;
            Process current = Of(vm);
            RforkFlags groups = 0;
            if ((flags & (PctlNewFd | PctlForkFd)) != 0)
            {
                groups |= RforkFlags.Fdg;
            }

            if ((flags & (PctlNewNs | PctlForkNs)) == PctlForkNs)
            {
                groups |= RforkFlags.Nameg;
            }

            if ((flags & PctlNewEnv) != 0)
            {
                groups |= RforkFlags.Cenvg;
            }
            else if ((flags & PctlForkEnv) != 0)
            {
                groups |= RforkFlags.Envg;
            }

            var prog = vm.ProgHost as DisProg;
            if ((flags & PctlNewPgrp) != 0 && prog is not null)
            {
                prog.Group = prog.Id;
                vm.NewProgGroup();
            }

            if (prog is not null && (groups != 0 || (flags & PctlNewNs) != 0))
            {
                Process forked = current.ForkEnvironment(groups);
                var environment = new DisEnvironment(forked, made: true);
                progs.Made(environment);
                try
                {
                    if ((flags & PctlNewFd) != 0)
                    {
                        // newfgrp: only the descriptors movefd names, at their numbers.
                        foreach (int fd in forked.OpenDescriptors().Except(movefd))
                        {
                            await forked.CloseAsync(fd);
                        }
                    }
                    else if ((flags & PctlForkFd) != 0)
                    {
                        foreach (int fd in movefd.Intersect(forked.OpenDescriptors()))
                        {
                            await forked.CloseAsync(fd);
                        }
                    }

                    if ((flags & PctlNewNs) != 0)
                    {
                        forked.RootAtDirectory();
                    }
                }
                catch
                {
                    await environment.EndAsync();
                    throw;
                }

                DisEnvironment old = prog.Environment;
                prog.Environment = environment;
                old.Release();
                current = forked;
            }

            if ((flags & PctlNoDevs) != 0)
            {
                current.ForbidDevices();
            }

            return id;
        }

        private async Task<(int Count, string? Error)> ReadNAsync(Process process, int fd, DisArray buffer, int count)
        {
            int total = 0;
            try
            {
                while (total < count)
                {
                    ReadOnlyMemory<byte> data = await process.ReadAsync(fd, count - total);
                    if (data.IsEmpty)
                    {
                        break;
                    }

                    data.Span.CopyTo(buffer.Data.AsSpan(buffer.Offset + total, data.Length));
                    total += data.Length;
                }
            }
            catch (SyscallException error)
            {
                return (total == 0 ? -1 : total, InfernoOrder(error.Message));
            }

            return (total, null);
        }

        private async Task<(int Count, IReadOnlyList<Stat>? Entries, string? Error)> DirReadAsync(Process process, int fd)
        {
            ReadOnlyMemory<byte> block;
            try
            {
                block = await process.ReadAsync(fd, DirectoryBlock);
            }
            catch (SyscallException error)
            {
                return (-1, null, InfernoOrder(error.Message));
            }

            if (block.IsEmpty)
            {
                return (0, [], null);
            }

            try
            {
                var entries = new List<Stat>();
                int offset = 0;
                while (offset < block.Length)
                {
                    entries.Add(new Stat(block.Span, ref offset));
                }

                return (entries.Count, entries, null);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                return (-1, null, BadDirectory);
            }
        }

        private async Task<int> RemoveAsync(Process process, string path)
        {
            await process.RemoveAsync(path);
            return 0;
        }

        // Inferno's dot is the namespace group's: a chdir moves every environment of the run that
        // shares the group, as the Progs sharing a Pgrp share its dot.
        private async Task<int> ChdirAsync(Process process, string path)
        {
            await process.ChdirAsync(path);
            foreach (Process other in progs.Environments())
            {
                if (other != process && other.SharesNamespace(process))
                {
                    other.TakeDirectory(process);
                }
            }

            return 0;
        }

        private async Task<int> BindAsync(Process process, string name, string old, MountFlags flags)
        {
            await process.BindAsync(name, old, flags);
            return 0;
        }

        private async Task<int> MountAsync(Process process, int fd, int afd, string old, MountFlags flags, string spec)
        {
            await process.MountAsync(fd, afd, old, flags, spec);
            return 0;
        }

        private async Task<int> ExportAsync(Process process, int fd, string dir, bool async)
        {
            // namec(dir, Atodir): the directory's name in the namespace, as fd2path gives it.
            int at = await process.OpenAsync(dir, NinePConstants.OREAD);
            string path;
            try
            {
                if (((await process.FStatAsync(at)).Qid.Type & QidType.QTDIR) == 0)
                {
                    throw new SyscallException(Errors.NotDirectory);
                }

                path = await process.Fd2PathAsync(at);
            }
            finally
            {
                await process.CloseAsync(at);
            }

            // newfgrp(nil) with the channel kept: the export holds no other descriptor.
            await process.FStatAsync(fd);
            Process forked = process.ForkEnvironment(RforkFlags.Fdg);
            var environment = new DisEnvironment(forked, made: true);
            progs.Made(environment);
            foreach (int other in forked.OpenDescriptors().Where(other => other != fd))
            {
                await forked.CloseAsync(other);
            }

            Task served = ServeAsync(new ExportFs(forked, fd, path), environment);
            if (!async)
            {
                await served;
            }

            return 0;
        }

        private async Task<int> StreamAsync(Process process, int src, int dst, int size, CancellationToken ending)
        {
            // malloc(0) is a buffer of nothing, whose first read of nothing ends the copy.
            if (size <= 0)
            {
                return 0;
            }

            byte[] buffer = new byte[size];
            int held = 0;
            int total = 0;
            try
            {
                while (!ending.IsCancellationRequested)
                {
                    ReadOnlyMemory<byte> data = await process.ReadAsync(src, size - held, ending);
                    if (data.IsEmpty)
                    {
                        break;
                    }

                    data.CopyTo(buffer.AsMemory(held));
                    held += data.Length;
                    if (held >= size)
                    {
                        if (await process.WriteAsync(dst, buffer, ending) != held)
                        {
                            held = 0;
                            break;
                        }

                        total += held;
                        held = 0;
                    }
                }
            }
            catch (Exception error) when (error is SyscallException or OperationCanceledException)
            {
                // kread's error ends the loop as its end does.
            }

            if (held != 0)
            {
                try
                {
                    await process.WriteAsync(dst, buffer.AsMemory(0, held), CancellationToken.None);
                }
                catch (SyscallException)
                {
                    // kwrite's result is not looked at.
                }

                total += held;
            }

            return total;
        }

        private async Task<int> UnmountAsync(Process process, string? name, string old)
        {
            await process.UnmountAsync(name, old);
            return 0;
        }

        private async Task<int> WStatAsync(Process process, string path, Stat stat)
        {
            await process.WStatAsync(path, stat);
            return 0;
        }

        private async Task<int> FWStatAsync(Process process, int fd, Stat stat)
        {
            await process.FWStatAsync(fd, stat);
            return 0;
        }

        private async Task<int> SleepAsync(Process process, int period)
        {
            await process.SleepAsync(period);
            return 0;
        }

        private void WriteText(DisVm vm, DisFrame frame, int fd, string text)
            => Park(vm, frame, Of(vm).WriteAsync(fd, Encoding.UTF8.GetBytes(text)).AsTask(), written => vm.SetReturnWord(frame, written));
    }
}
