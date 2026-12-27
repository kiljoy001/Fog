using NinePSharp.Fog.Kernel;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>
/// Carries a system call's error from one silo to another as itself. Orleans has no codec for the
/// kernel's exception, and without one its caller is given a serializer's error in its place.
/// </summary>
[RegisterConverter]
public sealed class SyscallExceptionConverter : IConverter<SyscallException, SyscallError>
{
    /// <inheritdoc/>
    public SyscallException ConvertFromSurrogate(in SyscallError surrogate) => new(surrogate.Message);

    /// <inheritdoc/>
    public SyscallError ConvertToSurrogate(in SyscallException value) => new() { Message = value.Message };
}
