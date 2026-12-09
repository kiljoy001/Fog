using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Tpm2Lib;

namespace NinePSharp.Fog.Auth.Tests.Support;

/// <summary>
/// A swtpm process with its own state directory, started already initialised and powered on. Its
/// command port takes raw TPM 2.0 commands. It runs under a shell that kills it when its standard
/// input closes, so it cannot outlive the test process even when that is killed.
/// </summary>
internal sealed class SoftwareTpm : IDisposable
{
    private readonly Process process;
    private readonly int port;
    private readonly string pidFile;
    private readonly string errorFile;

    private SoftwareTpm(Process process, int port, string stateDirectory, string pidFile, string errorFile)
    {
        this.process = process;
        this.port = port;
        this.pidFile = pidFile;
        this.errorFile = errorFile;
        StateDirectory = stateDirectory;
    }

    internal static string Binary
        => Environment.GetEnvironmentVariable("FOG_SWTPM") is { Length: > 0 } binary ? binary : "swtpm";

    internal static bool Configured
        => Environment.GetEnvironmentVariable("FOG_SWTPM") is { Length: > 0 }
            || (Environment.GetEnvironmentVariable("PATH") is { } path
                && path.Split(':').Any(directory => File.Exists(Path.Combine(directory, "swtpm"))));

    // Why no software TPM can be started, or null when one can.
    internal static string? Unavailable
        => Configured ? null : "no swtpm on the path: set FOG_SWTPM or put swtpm on the path";

    internal string StateDirectory { get; }

    public void Dispose()
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        process.Dispose();
        Directory.Delete(StateDirectory, recursive: true);
    }

    internal static SoftwareTpm Start()
        => Start(null, null, TimeSpan.FromSeconds(30), attempts: 5);

    // A start on fixed ports, for a test that occupies one of them.
    internal static SoftwareTpm StartForTest(int port, TimeSpan patience)
        => Start(port, port, patience, attempts: 1);

    internal Tpm2Device OpenDevice() => new RawTcpDevice(port);

    internal int PersistentHandles()
    {
        using Tpm2 tpm = Connect();
        tpm.GetCapability(Cap.Handles, (uint)Ht.Persistent << 24, 64, out ICapabilitiesUnion capabilities);
        return ((HandleArray)capabilities).handle.Length;
    }

    internal int TransientHandles()
    {
        using Tpm2 tpm = Connect();
        tpm.GetCapability(Cap.Handles, (uint)Ht.Transient << 24, 64, out ICapabilitiesUnion capabilities);
        return ((HandleArray)capabilities).handle.Length;
    }

    internal void ExtendPcr(int index)
    {
        using Tpm2 tpm = Connect();
        tpm.PcrExtend(TpmHandle.Pcr(index), [new TpmHash(TpmAlgId.Sha256, Enumerable.Repeat((byte)index, 32).ToArray())]);
    }

    private static SoftwareTpm Start(int? serverPort, int? controlPort, TimeSpan patience, int attempts)
    {
        if (Unavailable is string reason)
        {
            throw new InvalidOperationException(reason);
        }

        Exception? last = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            string state = Directory.CreateTempSubdirectory("swtpm-").FullName;
            int[] ports = serverPort is int server && controlPort is int control ? [server, control] : FreePorts(2);
            string pidFile = Path.Combine(state, "swtpm.pid");
            string errorFile = Path.Combine(state, "swtpm.err");
            string swtpm = $"'{Binary}' socket --tpm2 --tpmstate dir={state} --server type=tcp,port={ports[0]},bindaddr=127.0.0.1 " +
                $"--ctrl type=tcp,port={ports[1]},bindaddr=127.0.0.1 --flags not-need-init,startup-clear 2>'{errorFile}'";
            var start = new ProcessStartInfo("sh")
            {
                // The watchdog: when the test process's end of stdin closes, read returns and swtpm is killed.
                ArgumentList = { "-c", $"{swtpm} & tpm=$!; echo $tpm >'{pidFile}'; read -r _; kill $tpm; wait $tpm" },
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            Process process = Process.Start(start) ?? throw new InvalidOperationException("swtpm did not start");
            var tpm = new SoftwareTpm(process, ports[0], state, pidFile, errorFile);
            try
            {
                tpm.WaitUntilListening(patience);
                return tpm;
            }
            catch (Exception failure)
            {
                tpm.Abort();
                last = failure;
                if (attempt + 1 >= attempts || !IsBindFailure(failure.Message))
                {
                    throw;
                }
            }
        }

        throw new InvalidOperationException($"swtpm did not start after {attempts} attempts: {last?.Message}", last);
    }

    private static bool IsBindFailure(string message)
        => message.Contains("bind", StringComparison.OrdinalIgnoreCase)
            || message.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
            || message.Contains("in use", StringComparison.OrdinalIgnoreCase);

    private static int[] FreePorts(int count)
    {
        var listeners = new List<TcpListener>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                listeners.Add(listener);
            }

            return [.. listeners.Select(listener => ((IPEndPoint)listener.LocalEndpoint).Port)];
        }
        finally
        {
            foreach (TcpListener listener in listeners)
            {
                listener.Stop();
            }
        }
    }

    private Tpm2 Connect()
    {
#pragma warning disable CA2000 // The returned Tpm2 owns the device and disposes it.
        Tpm2Device device = OpenDevice();
#pragma warning restore CA2000
        device.Connect();
        return new Tpm2(device);
    }

    // Up to the patience given, as a loaded CI runner may take more than a few to start swtpm.
    private void WaitUntilListening(TimeSpan patience)
    {
        int attempts = Math.Max(1, (int)(patience.TotalMilliseconds / 50));
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (SwtpmExited())
            {
                throw new InvalidOperationException("swtpm exited: " + ErrorText());
            }

            if (process.HasExited)
            {
                throw new InvalidOperationException("swtpm did not start: " + process.StandardError.ReadToEnd() + ErrorText());
            }

            try
            {
                using var probe = new TcpClient();
                probe.Connect(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException)
            {
                System.Threading.Thread.Sleep(50);
            }
        }

        throw new InvalidOperationException("swtpm did not start listening: " + ErrorText());
    }

    private bool SwtpmExited()
    {
        if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile).Trim(), out int pid))
        {
            return false;
        }

        try
        {
            using Process swtpm = Process.GetProcessById(pid);
            if (swtpm.HasExited)
            {
                return true;
            }
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }

        // The wrapper has not waited on it yet, so a failed swtpm is a zombie: HasExited is false,
        // but Linux names its state Z.
        string status = $"/proc/{pid}/stat";
        if (OperatingSystem.IsLinux() && File.Exists(status))
        {
            try
            {
                string stat = File.ReadAllText(status);
                int name = stat.LastIndexOf(')');
                return name >= 0 && stat.Length > name + 2 && stat[name + 2] == 'Z';
            }
            catch (IOException)
            {
                return true;
            }
        }

        return false;
    }

    private string ErrorText()
    {
        string errors = File.Exists(errorFile) ? File.ReadAllText(errorFile).Trim() : string.Empty;
        return errors.Length == 0 ? "no error output" : errors;
    }

    private void Abort()
    {
        process.StandardInput.Close();
        if (!process.WaitForExit(TimeSpan.FromSeconds(5)))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }

        process.Dispose();
        Directory.Delete(StateDirectory, recursive: true);
    }

    private sealed class RawTcpDevice(int port) : Tpm2Device
    {
        private TcpClient? client;

        public override void Connect() => client = new TcpClient("127.0.0.1", port);

        public override void Close() => client?.Dispose();

        public override void DispatchCommand(CommandModifier mod, byte[] command, out byte[] response)
        {
            NetworkStream stream = client!.GetStream();
            stream.Write(command);
            var header = new byte[10];
            stream.ReadExactly(header);
            int size = (header[2] << 24) | (header[3] << 16) | (header[4] << 8) | header[5];
            response = new byte[size];
            header.CopyTo(response, 0);
            stream.ReadExactly(response, 10, size - 10);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                client?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
