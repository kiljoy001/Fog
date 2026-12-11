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
    public void DecodeRefusesATruncatedState()
    {
        Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode([0x01]));
    }

    [Fact]
    public void DecodeRefusesAnUnsupportedVersion()
    {
        var state = new FogProcessState { Pid = 1, StateVersion = 99 };
        byte[] encoded = FogProcessStateCodec.Encode(state);

        Assert.Throws<FogProcessStateFormatException>(() => FogProcessStateCodec.Decode(encoded));
    }
}
