using System.Text;
using DisVM;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// $Sys made of the process's own kernel calls, as emu's sysmod is made of kopen, kread and the rest
// (fog-v1-profiles/Dis.md, "Sys is the kernel"). A call that waits for the kernel parks only its
// Prog. A failing call returns what sys.m gives for failure and sets the error string %r formats
// to the kernel's own text. Slice 1 binds what Inferno's echo and cat need; the functions that need
// no kernel come from the VM.
internal static class DisSys
{
    public static DisNativeModule Create(Process process)
    {
        var sys = new Calls(process);
        return SysNative.AddPure(new DisNativeModule("Sys"))
            .Export("fildes", SysNative.Signatures["fildes"], sys.Fildes)
            .Export("open", SysNative.Signatures["open"], sys.Open)
            .Export("read", SysNative.Signatures["read"], sys.Read)
            .Export("write", SysNative.Signatures["write"], sys.Write)
            .Export("print", SysNative.Signatures["print"], sys.Print)
            .Export("fprint", SysNative.Signatures["fprint"], sys.Fprint);
    }

    private sealed class Calls(Process process)
    {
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

        private void WriteText(DisVm vm, DisFrame frame, int fd, string text)
            => Park(vm, frame, process.WriteAsync(fd, Encoding.UTF8.GetBytes(text)).AsTask(), written => vm.SetReturnWord(frame, written));
    }
}
