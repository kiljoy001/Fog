namespace NinePSharp.Fuzzer;

// The Fog fuzz targets, named as scripts/fuzz.sh names them.
public static class Program
{
    public static void Main(string[] args)
    {
        Action<Stream> target = args.FirstOrDefault() switch
        {
            "fog" => FogControlFuzz.Run,
            "fog-files" => FogFileFuzz.Run,
            "fog-dispatcher" => FogDispatcherFuzz.Run,
            "fog-wasm" => FogWasmFuzz.Run,
            "fog-wasm-9p" => FogWasmNinePFuzz.Run,
            "fog-dis" => FogDisFuzz.Run,
            "fog-dis-load" => FogDisLoadFuzz.Run,
            "fog-process-state" => FogProcessStateFuzz.Run,
            "fog-membership" => FogMembershipFuzz.Run,
            _ => throw new ArgumentException("usage: NinePSharp.Fog.Fuzzer fog|fog-files|fog-dispatcher|fog-wasm|fog-wasm-9p|fog-dis|fog-dis-load|fog-process-state|fog-membership"),
        };
        SharpFuzz.Fuzzer.OutOfProcess.Run(target);
    }
}
