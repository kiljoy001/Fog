using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>A system call's error string, as it is sent between silos.</summary>
[GenerateSerializer]
[Alias("NinePSharp.Fog.SyscallError.v1")]
public struct SyscallError
{
    /// <summary>The error string.</summary>
    [Id(0)]
    public string Message;
}
