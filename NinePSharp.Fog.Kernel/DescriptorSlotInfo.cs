namespace NinePSharp.Fog.Kernel;

/// <summary>One descriptor slot as a process group shares it.</summary>
/// <param name="Number">The descriptor number.</param>
/// <param name="Path">The namespace path that names the open file, or null for a pipe.</param>
/// <param name="Mode">The open mode.</param>
/// <param name="Offset">The shared implicit offset.</param>
/// <param name="CloseOnExec">Whether exec closes the slot.</param>
public sealed record DescriptorSlotInfo(int Number, string? Path, int Mode, long Offset, bool CloseOnExec);
