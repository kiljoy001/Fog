using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-013: the process state has a versioned codec and refuses malformed input.</summary>
public sealed class FogProcessStateCodecTests
{
    [Fact]
    public void StateRoundTripsThroughTheCodec()
    {
        var state = new FogProcessState
        {
            Pid = 7,
            ParentPid = 1,
            Phase = ProcessPhase.Running,
            TerminalStatus = null,
            Pinned = true,
            HostSilo = "silo-2",
            NamespaceGroupId = "ns",
            DescriptorGroupId = "fd",
            EnvironmentGroupId = "env",
            NoteGroupId = 7,
            User = "glenda",
            Text = "echo",
            ExecEpoch = 3,
            ChildCount = 2,
            DescriptorCount = 4,
            Argv = ["echo", "hi"],
            Notes = ["alarm"],
        };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal(state.Pid, decoded.Pid);
        Assert.Equal(state.ParentPid, decoded.ParentPid);
        Assert.Equal(state.Phase, decoded.Phase);
        Assert.Equal(state.Pinned, decoded.Pinned);
        Assert.Equal(state.HostSilo, decoded.HostSilo);
        Assert.Equal(state.NamespaceGroupId, decoded.NamespaceGroupId);
        Assert.Equal(state.DescriptorGroupId, decoded.DescriptorGroupId);
        Assert.Equal(state.EnvironmentGroupId, decoded.EnvironmentGroupId);
        Assert.Equal(state.NoteGroupId, decoded.NoteGroupId);
        Assert.Equal(state.User, decoded.User);
        Assert.Equal(state.Text, decoded.Text);
        Assert.Equal(state.ExecEpoch, decoded.ExecEpoch);
        Assert.Equal(state.ChildCount, decoded.ChildCount);
        Assert.Equal(state.DescriptorCount, decoded.DescriptorCount);
        Assert.Equal(state.Argv, decoded.Argv);
        Assert.Equal(state.Notes, decoded.Notes);
        Assert.Equal(state.StateVersion, decoded.StateVersion);
    }

    [Fact]
    public void ASecretStateRoundTripsVersionTwo()
    {
        var state = new FogProcessState { Pid = 1, Secret = true, StateVersion = 2 };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.True(decoded.Secret);
        Assert.Equal(2, decoded.StateVersion);
    }

    [Fact]
    public void AnAffinityStateRoundTripsVersionThree()
    {
        var state = new FogProcessState
        {
            Pid = 1,
            Affinity = "console-1",
            AffinityEpoch = 7,
            StateVersion = 3,
        };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal("console-1", decoded.Affinity);
        Assert.Equal(7, decoded.AffinityEpoch);
        Assert.Equal(3, decoded.StateVersion);
    }

    [Fact]
    public void WaitMessagesRoundTripVersionFour()
    {
        var state = new FogProcessState
        {
            Pid = 1,
            DeliveredWaitPids = [8, 9, 10],
            Waits = [new FogWaitmsgModel { Pid = 9, Message = "one" }, new FogWaitmsgModel { Pid = 10, Message = string.Empty }],
        };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal(4, decoded.StateVersion);
        Assert.Equal(state.DeliveredWaitPids, decoded.DeliveredWaitPids);
        Assert.Equal([(9L, "one"), (10L, string.Empty)], decoded.Waits.Select(message => (message.Pid, message.Message)));
    }

    [Fact]
    public void DecodeRejectsAPidWithoutItsMessage()
    {
        byte[] encoded = FogProcessStateCodec.Encode(new FogProcessState { Pid = 1 });
        byte[] unmatched = [.. encoded[..^8], 1, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(unmatched));
        Assert.Equal("unmatched wait messages", error.Message);
    }

    [Fact]
    public void ASecretStateIsEncodedWithoutItsArgumentsOrNotes()
    {
        var state = new FogProcessState { Pid = 1, Secret = true, Argv = ["argument"], Notes = ["note"] };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Empty(decoded.Argv);
        Assert.Empty(decoded.Notes);
    }

    [Fact]
    public void TheLongestPidListRoundTripsAndALongerOneIsRefused()
    {
        var state = new FogProcessState { Pid = 1, DeliveredWaitPids = [.. Enumerable.Range(1, 1 << 12).Select(pid => (long)pid)] };

        Assert.Equal(state.DeliveredWaitPids, FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state)).DeliveredWaitPids);

        state.DeliveredWaitPids.Add(1);
        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Encode(state));
        Assert.Equal("list too long", error.Message);
    }

    [Fact]
    public void AnOlderVersionWithoutSecretStillReads()
    {
        var state = new FogProcessState { Pid = 1, Secret = false, StateVersion = 1 };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.False(decoded.Secret);
        Assert.Equal(1, decoded.StateVersion);
    }

    [Fact]
    public void DecodeRefusesATruncatedState()
    {
        Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode([0x01]));
    }

    [Fact]
    public void DecodeRefusesAnUnsupportedVersion()
    {
        var state = new FogProcessState { Pid = 1, StateVersion = 99 };
        byte[] encoded = FogProcessStateCodec.Encode(state);

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
        Assert.Equal("unsupported state version", error.Message);
    }

    [Fact]
    public void ANewStateRoundTrips()
    {
        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(new FogProcessState()));

        Assert.Equal(ProcessPhase.Spawned, decoded.Phase);
        Assert.Empty(decoded.Argv);
        Assert.Empty(decoded.Notes);
    }

    [Fact]
    public void AFailedStateRoundTrips()
    {
        var state = new FogProcessState { Pid = 1, Phase = ProcessPhase.Failed, TerminalStatus = "sys: silo lost" };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal(ProcessPhase.Failed, decoded.Phase);
        Assert.Equal("sys: silo lost", decoded.TerminalStatus);
    }

    [Fact]
    public void EncodeRejectsANullState()
    {
        Assert.Throws<ArgumentNullException>(() => FogProcessStateCodec.Encode(null!));
    }

    [Fact]
    public void DecodeRejectsAnEmptyInput()
    {
        Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode([]));
    }

    [Fact]
    public void DecodeRejectsAnotherFormatVersion()
    {
        byte[] encoded = FogProcessStateCodec.Encode(new FogProcessState { Pid = 1 });
        encoded[0] = 2;

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
        Assert.Equal("unsupported format", error.Message);
    }

    [Fact]
    public void DecodeRejectsInvalidUtf8()
    {
        var state = new FogProcessState { Pid = 1, User = "ZZZ" };
        byte[] encoded = FogProcessStateCodec.Encode(state);
        int at = Array.IndexOf(encoded, (byte)'Z');
        encoded[at] = 0xFF;

        Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
    }

    [Fact]
    public void DecodeRejectsTrailingBytes()
    {
        byte[] encoded = FogProcessStateCodec.Encode(new FogProcessState { Pid = 1 });
        byte[] longer = [.. encoded, 0];

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(longer));
        Assert.Equal("trailing bytes", error.Message);
    }

    [Fact]
    public void DecodeRejectsAHeaderOnlyInput()
    {
        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode([1, 0, 0, 0]));
        Assert.Equal("malformed state", error.Message);
    }

    [Fact]
    public void TheLargestStateRoundTrips()
    {
        const int full = 1 << 20;
        const int chunk = 1 << 16;
        int overhead = FogProcessStateCodec.Encode(new FogProcessState { Pid = 1 }).Length;
        int remaining = full - overhead;
        var argv = new List<string>();
        while (remaining > 4 + chunk)
        {
            argv.Add(new string('x', chunk));
            remaining -= 4 + chunk;
        }

        argv.Add(new string('x', remaining - 4));
        var state = new FogProcessState { Pid = 1, Argv = argv };

        byte[] encoded = FogProcessStateCodec.Encode(state);
        FogProcessState decoded = FogProcessStateCodec.Decode(encoded);

        Assert.Equal(full, encoded.Length);
        Assert.Equal(state.Argv, decoded.Argv);
    }

    [Fact]
    public void TheLargestStringRoundTrips()
    {
        var state = new FogProcessState { Pid = 1, Text = new string('x', 1 << 16) };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal(state.Text, decoded.Text);
    }

    [Fact]
    public void TheLargestListRoundTrips()
    {
        var state = new FogProcessState { Pid = 1, Argv = [.. Enumerable.Repeat("x", 1 << 12)] };

        FogProcessState decoded = FogProcessStateCodec.Decode(FogProcessStateCodec.Encode(state));

        Assert.Equal(state.Argv, decoded.Argv);
    }

    [Fact]
    public void EncodeRejectsAnOverlongString()
    {
        var state = new FogProcessState { Pid = 1, Text = new string('x', (1 << 16) + 1) };

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Encode(state));
        Assert.Equal("string too long", error.Message);
    }

    [Fact]
    public void EncodeRejectsAnOverlongList()
    {
        var state = new FogProcessState { Pid = 1, Argv = [.. Enumerable.Repeat("x", (1 << 12) + 1)] };

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Encode(state));
        Assert.Equal("list too long", error.Message);
    }

    [Fact]
    public void EncodeRejectsAnOversizedState()
    {
        var argv = new List<string>();
        for (int i = 0; i < 17; i++)
        {
            argv.Add(new string('x', 1 << 16));
        }

        var state = new FogProcessState { Pid = 1, Argv = argv };

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Encode(state));
        Assert.Equal("state too large", error.Message);
    }

    [Fact]
    public void DecodeRejectsAMissingRequiredString()
    {
        byte[] encoded = FogProcessStateCodec.Encode(new FogProcessState { Pid = 1 });
        BitConverter.GetBytes(-1).CopyTo(encoded, 33);

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
        Assert.Equal("missing string", error.Message);
    }

    [Fact]
    public void DecodeRejectsAnInvalidPhase()
    {
        var state = new FogProcessState { Pid = 1, Phase = (ProcessPhase)99 };
        byte[] encoded = FogProcessStateCodec.Encode(state);

        FogProcessStateFormatException error = Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
        Assert.Equal("invalid phase", error.Message);
    }
}
