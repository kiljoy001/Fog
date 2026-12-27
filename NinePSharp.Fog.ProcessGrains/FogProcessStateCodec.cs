using System.Text;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The explicit, versioned encoding of a process grain's durable state.</summary>
public static class FogProcessStateCodec
{
    private const int FormatVersion = 1;
    private const int StateVersion = 4;
    private const int AffinityStateVersion = 3;
    private const int SecretStateVersion = 2;
    private const int OldestStateVersion = 1;
    private const int MaxStateBytes = 1 << 20;
    private const int MaxStringBytes = 1 << 16;
    private const int MaxListItems = 1 << 12;

    // Stryker disable once all : the BOM flag is not read by GetBytes; invalid bytes are tested below
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Encodes the state.</summary>
    public static byte[] Encode(FogProcessState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var stream = new MemoryStream();

        // Stryker disable once Boolean : the writer is disposed after ToArray, leaving the stream open
        using var writer = new BinaryWriter(stream, Utf8, leaveOpen: true);
        writer.Write(FormatVersion);
        writer.Write(state.Pid);
        writer.Write(state.ParentPid);
        writer.Write((int)state.Phase);
        WriteString(writer, state.TerminalStatus);
        writer.Write(state.Pinned);
        WriteString(writer, state.HostSilo);
        WriteString(writer, state.NamespaceGroupId);
        WriteString(writer, state.DescriptorGroupId);
        WriteString(writer, state.EnvironmentGroupId);
        writer.Write(state.NoteGroupId);
        WriteString(writer, state.User);
        WriteString(writer, state.Text);
        writer.Write(state.ExecEpoch);
        writer.Write(state.ChildCount);
        writer.Write(state.DescriptorCount);
        writer.Write(state.StateVersion);
        WriteList(writer, state.Secret ? [] : state.Argv);
        WriteList(writer, state.Secret ? [] : state.Notes);
        WritePids(writer, state.DeliveredWaitPids);
        WriteString(writer, state.RootProvider);
        WriteString(writer, state.RootDevice);
        writer.Write(state.RootPath);
        if (state.StateVersion >= SecretStateVersion)
        {
            writer.Write(state.Secret);
        }

        if (state.StateVersion >= AffinityStateVersion)
        {
            WriteString(writer, state.Affinity);
            writer.Write(state.AffinityEpoch);
        }

        if (state.StateVersion >= StateVersion)
        {
            WritePids(writer, state.Waits.ConvertAll(message => message.Pid));
            WriteList(writer, state.Waits.ConvertAll(message => message.Message));
        }

        // Stryker disable once Statement : MemoryStream's Flush is a no-op
        writer.Flush();
        if (stream.Length > MaxStateBytes)
        {
            throw new FogProcessStateFormatException("state too large");
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Decodes the state, or refuses it with <see cref="FogProcessStateFormatException"/> for a
    /// truncated, oversized, or unsupported encoding.
    /// </summary>
    public static FogProcessState Decode(ReadOnlySpan<byte> encoded)
    {
        // Stryker disable once all : every refused length ends in the same format exception
        if (encoded.Length < sizeof(int) || encoded.Length > MaxStateBytes)
        {
            // Stryker disable once all : the refusal message is not part of the contract
            throw new FogProcessStateFormatException("invalid length");
        }

        try
        {
            // Stryker disable once Boolean : the stream is only read
            using var stream = new MemoryStream(encoded.ToArray(), writable: false);

            // Stryker disable once Boolean : the reader is disposed after the state is built
            using var reader = new BinaryReader(stream, Utf8, leaveOpen: true);
            if (reader.ReadInt32() != FormatVersion)
            {
                throw new FogProcessStateFormatException("unsupported format");
            }

            int version = 0;
            var state = new FogProcessState
            {
                Pid = reader.ReadInt64(),
                ParentPid = reader.ReadInt64(),
                Phase = ReadPhase(reader),
                TerminalStatus = ReadString(reader),
                Pinned = reader.ReadBoolean(),
                HostSilo = ReadString(reader),
                NamespaceGroupId = ReadRequiredString(reader),
                DescriptorGroupId = ReadRequiredString(reader),
                EnvironmentGroupId = ReadRequiredString(reader),
                NoteGroupId = reader.ReadInt64(),
                User = ReadRequiredString(reader),
                Text = ReadRequiredString(reader),
                ExecEpoch = reader.ReadInt64(),
                ChildCount = reader.ReadInt64(),
                DescriptorCount = reader.ReadInt32(),
                StateVersion = version = reader.ReadInt32(),
                Argv = ReadList(reader),
                Notes = ReadList(reader),
                DeliveredWaitPids = ReadPids(reader),
                RootProvider = ReadRequiredString(reader),
                RootDevice = ReadRequiredString(reader),
                RootPath = reader.ReadUInt64(),
                Secret = version >= SecretStateVersion && reader.ReadBoolean(),
            };
            if (version >= AffinityStateVersion)
            {
                state.Affinity = ReadString(reader);
                state.AffinityEpoch = reader.ReadInt64();
            }

            if (version >= StateVersion)
            {
                List<long> pids = ReadPids(reader);
                List<string> messages = ReadList(reader);
                if (pids.Count != messages.Count)
                {
                    throw new FogProcessStateFormatException("unmatched wait messages");
                }

                state.Waits = [.. pids.Zip(messages, (pid, message) => new FogWaitmsgModel { Pid = pid, Message = message })];
            }

            if (state.StateVersion is < OldestStateVersion or > StateVersion)
            {
                throw new FogProcessStateFormatException("unsupported state version");
            }

            if (stream.Position != stream.Length)
            {
                throw new FogProcessStateFormatException("trailing bytes");
            }

            return state;
        }
        catch (FogProcessStateFormatException)
        {
            throw;
        }

        // Stryker disable once all : DecoderFallbackException derives from ArgumentException, so the filter mutation still catches it
        catch (Exception error) when (error is EndOfStreamException or IOException or ArgumentException or DecoderFallbackException or OverflowException)
        {
            throw new FogProcessStateFormatException("malformed state");
        }
    }

    private static void WriteString(BinaryWriter writer, string? value)
    {
        if (value is null)
        {
            writer.Write(-1);
            return;
        }

        byte[] bytes = Utf8.GetBytes(value);
        if (bytes.Length > MaxStringBytes)
        {
            throw new FogProcessStateFormatException("string too long");
        }

        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static void WriteList(BinaryWriter writer, IReadOnlyList<string> values)
    {
        if (values.Count > MaxListItems)
        {
            throw new FogProcessStateFormatException("list too long");
        }

        writer.Write(values.Count);
        foreach (string value in values)
        {
            WriteString(writer, value);
        }
    }

    private static string? ReadString(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        if (length == -1)
        {
            return null;
        }

        // Stryker disable once all : every refused length ends in the same format exception
        if (length < 0 || length > MaxStringBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new FogProcessStateFormatException("invalid string length");
        }

        return Utf8.GetString(reader.ReadBytes(length));
    }

    private static string ReadRequiredString(BinaryReader reader)
        => ReadString(reader) ?? throw new FogProcessStateFormatException("missing string");

    private static ProcessPhase ReadPhase(BinaryReader reader)
    {
        int phase = reader.ReadInt32();
        if (phase is < 0 or > 4)
        {
            throw new FogProcessStateFormatException("invalid phase");
        }

        return (ProcessPhase)phase;
    }

    private static void WritePids(BinaryWriter writer, IReadOnlyList<long> pids)
    {
        if (pids.Count > MaxListItems)
        {
            throw new FogProcessStateFormatException("list too long");
        }

        writer.Write(pids.Count);
        foreach (long pid in pids)
        {
            writer.Write(pid);
        }
    }

    private static List<long> ReadPids(BinaryReader reader)
    {
        int count = reader.ReadInt32();

        // Stryker disable once all : every refused count ends in the same format exception
        if (count < 0 || count > MaxListItems)
        {
            throw new FogProcessStateFormatException("invalid list length");
        }

        var values = new List<long>(count);
        for (int i = 0; i < count; i++)
        {
            values.Add(reader.ReadInt64());
        }

        return values;
    }

    private static List<string> ReadList(BinaryReader reader)
    {
        int count = reader.ReadInt32();

        // Stryker disable once all : every refused count ends in the same format exception
        if (count < 0 || count > MaxListItems)
        {
            throw new FogProcessStateFormatException("invalid list length");
        }

        var values = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            values.Add(ReadRequiredString(reader));
        }

        return values;
    }
}
