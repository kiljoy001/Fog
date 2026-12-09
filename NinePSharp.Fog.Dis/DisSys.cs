using System.Text;
using DisVM;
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

    public static DisNativeModule Create(Process process)
    {
        var sys = new Calls(process);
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
            .Export("fprint", SysNative.Signatures["fprint"], sys.Fprint);
    }

    private sealed class Calls(Process process)
    {
        // kdirread asks the device for one block of directory entries; 2048 is DIRREADLIM.
        private const int DirectoryBlock = 2048;
        private const string BadDirectory = "bad directory format";
        private const string NotSupported = "not supported";

        // fildes(fd): a new descriptor duplicating fd, as Sys_fildes's kdup(fd, -1); nil when fd is
        // not open.
        public void Fildes(DisVm vm, DisFrame frame)
        {
            int fd = vm.ReadArgWord(frame, 0);
            Park(vm, frame, process.DupAsync(fd, -1).AsTask(), duplicate => vm.SetReturnHandle(frame, NewFd(vm, duplicate)), () => vm.SetReturnHandle(frame, -1));
        }

        public void Open(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            int mode = vm.ReadArgWord(frame, 1);
            Park(vm, frame, process.OpenAsync(path, mode).AsTask(), fd => vm.SetReturnHandle(frame, NewFd(vm, fd)), () => vm.SetReturnHandle(frame, -1));
        }

        // create(s, mode, perm), as Sys_create: nil when the kernel refuses the name, the mode or the
        // permission, and a new descriptor otherwise.
        public void Create(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            int mode = vm.ReadArgWord(frame, 1);
            uint perm = unchecked((uint)vm.ReadArgWord(frame, 2));
            Park(vm, frame, process.CreateAsync(path, mode, perm).AsTask(), fd => vm.SetReturnHandle(frame, NewFd(vm, fd)), () => vm.SetReturnHandle(frame, -1));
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

            Park(vm, frame, process.ReadAsync(Fd(vm, frame, 0), Math.Min(count, buffer.Length)).AsTask(), data =>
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

            Park(vm, frame, ReadNAsync(Fd(vm, frame, 0), buffer, Math.Min(count, buffer.Length)), result =>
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
            Park(vm, frame, process.PReadAsync(Fd(vm, frame, 0), Math.Min(count, buffer.Length), offset).AsTask(), data =>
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
            Park(vm, frame, process.WriteAsync(Fd(vm, frame, 0), data).AsTask(), written => vm.SetReturnWord(frame, written));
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
            Park(vm, frame, process.PWriteAsync(Fd(vm, frame, 0), data, offset).AsTask(), written => vm.SetReturnWord(frame, written));
        }

        // seek(fd, off, start), as Sys_seek: the new offset, or -1 and the kernel's error.
        public void Seek(DisVm vm, DisFrame frame)
        {
            int at = BigOffset(vm, 1);
            long offset = vm.Layout.ReadBig(frame.Data, at);
            int start = vm.Layout.ReadWord(frame.Data, at + 8);
            Park(vm, frame, process.SeekAsync(Fd(vm, frame, 0), offset, start).AsTask(), to => vm.SetReturnBig(frame, to), () => vm.SetReturnBig(frame, -1));
        }

        // dup(old, new), as Sys_dup: kdup's result, which is old's number when new is -1 and new
        // otherwise, or -1.
        public void Dup(DisVm vm, DisFrame frame)
        {
            int old = vm.ReadArgWord(frame, 0);
            int target = vm.ReadArgWord(frame, 1);
            Park(vm, frame, process.DupAsync(old, target).AsTask(), fd => vm.SetReturnWord(frame, fd));
        }

        // fd2path(fd), as Sys_fd2path: the rooted name the descriptor was opened by, nil on failure.
        public void Fd2Path(DisVm vm, DisFrame frame)
            => Park(vm, frame, process.Fd2PathAsync(Fd(vm, frame, 0)).AsTask(), path => vm.SetReturnHandle(frame, vm.Heap.NewString(path).Handle));

        // iounit(fd), as Sys_iounit: kiounit's unit, and 0 for a descriptor that is not open, whose
        // error text the kernel still sets.
        public void IoUnit(DisVm vm, DisFrame frame)
            => Park(vm, frame, process.IoUnitAsync(Fd(vm, frame, 0)).AsTask(), unit => vm.SetReturnWord(frame, unit), () => vm.SetReturnWord(frame, 0));

        // stat(s), as Sys_stat: (0, the Dir) or (-1, zerodir).
        public void Stat(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            int at = DisDir.Offset(vm.Layout, offset);
            Park(
                vm,
                frame,
                process.StatAsync(path).AsTask(),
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
                process.FStatAsync(Fd(vm, frame, 0)).AsTask(),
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
            Park(vm, frame, WStatAsync(path, ReadDir(vm, frame, 1)), _ => vm.SetReturnWord(frame, 0));
        }

        // fwstat(fd, d), as Sys_fwstat: as wstat, for the descriptor's file.
        public void FWStat(DisVm vm, DisFrame frame)
            => Park(vm, frame, FWStatAsync(Fd(vm, frame, 0), ReadDir(vm, frame, 1)), _ => vm.SetReturnWord(frame, 0));

        // dirread(fd), as Sys_dirread: one kdirread, the entries that one read held, 0 at the end,
        // -1 on failure.
        public void DirRead(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            Park(
                vm,
                frame,
                DirReadAsync(fd),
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

                    // Stryker disable once all : a native Dir array's type id is unused; its size and pointer map are what the heap reads
                    var type = new DisTypeDescriptor { Id = -1, Size = size, PointerMap = [0xf0], FileOffset = 0 };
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
            Park(vm, frame, RemoveAsync(path), _ => vm.SetReturnWord(frame, 0));
        }

        public void Chdir(DisVm vm, DisFrame frame)
        {
            string path = vm.ReadArgString(frame, 0) ?? string.Empty;
            Park(vm, frame, ChdirAsync(path), _ => vm.SetReturnWord(frame, 0));
        }

        public void Bind(DisVm vm, DisFrame frame)
        {
            string name = vm.ReadArgString(frame, 0) ?? string.Empty;
            string old = vm.ReadArgString(frame, 1) ?? string.Empty;
            var flags = (MountFlags)vm.ReadArgWord(frame, 2);
            Park(vm, frame, BindAsync(name, old, flags), _ => vm.SetReturnWord(frame, 0));
        }

        public void Mount(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);
            int afd = Fd(vm, frame, 1);

            // Stryker disable once all : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string old = vm.ReadArgString(frame, 2) ?? string.Empty;
            var flags = (MountFlags)vm.ReadArgWord(frame, 3);

            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string spec = vm.ReadArgString(frame, 4) ?? string.Empty;
            Park(vm, frame, MountAsync(fd, afd, old, flags, spec), _ => vm.SetReturnWord(frame, 0));
        }

        // unmount(s1, s2), as Sys_unmount: every mount on s2, or the one from s1 when s1 is not
        // empty or nil. kunmount treats an empty s1 as no name at all.
        public void Unmount(DisVm vm, DisFrame frame)
        {
            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string name = vm.ReadArgString(frame, 0) ?? string.Empty;
            string old = vm.ReadArgString(frame, 1) ?? string.Empty;
            Park(vm, frame, UnmountAsync(name.Length == 0 ? null : name, old), _ => vm.SetReturnWord(frame, 0));
        }

        // fauth(fd, aname), as Sys_fauth: the authentication channel's descriptor, nil on failure.
        public void Fauth(DisVm vm, DisFrame frame)
        {
            int fd = Fd(vm, frame, 0);

            // Stryker disable once NullCoalescing : ReadArgString gives a nil Limbo string as "" already, as string2c does; this coalesce is the nullable guard
            string aname = vm.ReadArgString(frame, 1) ?? string.Empty;
            Park(vm, frame, process.FauthAsync(fd, aname).AsTask(), auth => vm.SetReturnHandle(frame, NewFd(vm, auth)), () => vm.SetReturnHandle(frame, -1));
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

            Park(vm, frame, process.PipeAsync().AsTask(), ends =>
            {
                vm.Layout.WriteHandle(fds.Data, fds.Offset, NewFd(vm, ends.First));
                vm.Layout.WriteHandle(fds.Data, fds.Offset + fds.ElementType.Size, NewFd(vm, ends.Second));

                // Stryker disable once Statement : a successful pipe returns 0, which is the return slot's default
                vm.SetReturnWord(frame, 0);
            });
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

            Park(vm, frame, SleepAsync(period), _ => vm.SetReturnWord(frame, 0));
        }

        // millisec(), as Sys_millisec: the kernel's millisecond clock since it booted.
        public void Millisec(DisVm vm, DisFrame frame)
            => vm.SetReturnWord(frame, process.Millisec());

        // fversion(fd, msize, version): a later slice binds it on the mount driver. Until then a
        // module loads but the call fails, never succeeding silently.
        public void Fversion(DisVm vm, DisFrame frame)
        {
            (byte[] buffer, int offset) = vm.ReturnStorage(frame);
            vm.Layout.WriteWord(buffer, offset, -1);

            // Stryker disable once all : the VM's return tuple starts with nil handles, so this write is the contract made explicit
            vm.Layout.WriteHandle(buffer, offset + vm.Layout.WordBytes, -1);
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

        // Stryker disable once Boolean : nothing reads a DisFd's flags; the kernel checks the descriptor's own mode
        private static int NewFd(DisVm vm, int fd) => vm.Heap.NewFd(fd, readable: true, writable: true).Handle;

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
        private static void Park<T>(DisVm vm, DisFrame frame, Task<T> call, Action<T> done, Action? failed = null)
            => vm.BlockCurrentOn(call, () =>
            {
                try
                {
                    done(call.GetAwaiter().GetResult());
                }
                catch (SyscallException error)
                {
                    vm.LastError = error.Message;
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

        private async Task<(int Count, string? Error)> ReadNAsync(int fd, DisArray buffer, int count)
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
                return (total == 0 ? -1 : total, error.Message);
            }

            return (total, null);
        }

        private async Task<(int Count, IReadOnlyList<Stat>? Entries, string? Error)> DirReadAsync(int fd)
        {
            ReadOnlyMemory<byte> block;
            try
            {
                block = await process.ReadAsync(fd, DirectoryBlock);
            }
            catch (SyscallException error)
            {
                return (-1, null, error.Message);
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

        private async Task<int> RemoveAsync(string path)
        {
            await process.RemoveAsync(path);
            return 0;
        }

        private async Task<int> ChdirAsync(string path)
        {
            await process.ChdirAsync(path);
            return 0;
        }

        private async Task<int> BindAsync(string name, string old, MountFlags flags)
        {
            await process.BindAsync(name, old, flags);
            return 0;
        }

        private async Task<int> MountAsync(int fd, int afd, string old, MountFlags flags, string spec)
        {
            await process.MountAsync(fd, afd, old, flags, spec);
            return 0;
        }

        private async Task<int> UnmountAsync(string? name, string old)
        {
            await process.UnmountAsync(name, old);
            return 0;
        }

        private async Task<int> WStatAsync(string path, Stat stat)
        {
            await process.WStatAsync(path, stat);
            return 0;
        }

        private async Task<int> FWStatAsync(int fd, Stat stat)
        {
            await process.FWStatAsync(fd, stat);
            return 0;
        }

        private async Task<int> SleepAsync(int period)
        {
            await process.SleepAsync(period);
            return 0;
        }

        private void WriteText(DisVm vm, DisFrame frame, int fd, string text)
            => Park(vm, frame, process.WriteAsync(fd, Encoding.UTF8.GetBytes(text)).AsTask(), written => vm.SetReturnWord(frame, written));
    }
}
