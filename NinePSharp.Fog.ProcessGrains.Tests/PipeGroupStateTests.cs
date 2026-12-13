using System.Text;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-025: one pipe group queues ordered bytes and reports hangup.</summary>
public sealed class PipeGroupStateTests
{
    [Fact]
    public void WriteThenReadReturnsTheBytesInOrder()
    {
        var pipe = new PipeGroupState();
        pipe.Write(Encoding.UTF8.GetBytes("hello"));

        Assert.Equal("hello", Encoding.UTF8.GetString(pipe.Read(5).Span));
        Assert.Equal(0, pipe.Length);
    }

    [Fact]
    public void ReadRejectsANegativeCount()
    {
        var pipe = new PipeGroupState();
        pipe.Write(Encoding.UTF8.GetBytes("hello"));

        Assert.Throws<ArgumentOutOfRangeException>(() => pipe.Read(-1));
    }

    [Fact]
    public void ReadReturnsOnlyTheBytesAskedFor()
    {
        var pipe = new PipeGroupState();
        pipe.Write(Encoding.UTF8.GetBytes("hello"));

        Assert.Equal("he", Encoding.UTF8.GetString(pipe.Read(2).Span));
        Assert.Equal(3, pipe.Length);
    }

    [Fact]
    public void WriteAfterHangupThrows()
    {
        var pipe = new PipeGroupState();
        pipe.Hangup();

        IOException error = Assert.Throws<IOException>(() => pipe.Write(Encoding.UTF8.GetBytes("hello")));
        Assert.Equal("i/o on hungup channel", error.Message);
    }

    [Fact]
    public void ReadinessReportsQueuedBytesWithoutReading()
    {
        var pipe = new PipeGroupState();
        pipe.Write(Encoding.UTF8.GetBytes("hello"));

        PipeReadinessModel readiness = pipe.Readiness();

        Assert.Equal(5, readiness.Queued);
        Assert.False(readiness.HungUp);
        Assert.Equal(5, pipe.Length);
    }

    [Fact]
    public void HangupIsVisibleToTheOtherEnd()
    {
        var pipe = new PipeGroupState();

        pipe.Hangup();

        Assert.True(pipe.HungUp);
        Assert.True(pipe.Readiness().HungUp);
    }
}
