using NinePSharp.Fog;

namespace NinePSharp.Fuzzer;

/// <summary>Parses each membership record from arbitrary bytes; only declared rejection is acceptable.</summary>
public static class FogMembershipFuzz
{
    private const int MaximumBytes = 16384;
    private const int MaximumRows = 64;

    public static void Run(Stream input)
    {
        byte[] buffer = new byte[MaximumBytes + 1];
        int length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        Run(buffer.AsSpan(0, length));
    }

    public static void Run(ReadOnlySpan<byte> source)
    {
        byte[] bytes = source[..Math.Min(source.Length, MaximumBytes + 1)].ToArray();

        FogMembershipRequest? request = null;
        try
        {
            request = FogMembershipCodec.ParseRequest(bytes, MaximumBytes);
        }
        catch (FogException)
        {
        }

        if (request is not null)
        {
            Check(bytes.SequenceEqual(FogMembershipCodec.SerializeRequest(request, MaximumBytes)), "request canonical round-trip");
        }

        IReadOnlyList<FogMembershipRow>? rows = null;
        try
        {
            rows = FogMembershipCodec.ParseRows(bytes, MaximumBytes, MaximumRows);
        }
        catch (FogException)
        {
        }

        if (rows is not null)
        {
            Check(bytes.SequenceEqual(FogMembershipCodec.SerializeRows(rows, MaximumBytes, MaximumRows)), "row canonical round-trip");
        }

        IReadOnlyList<FogMembershipVote>? votes = null;
        try
        {
            votes = FogMembershipCodec.ParseVotes(bytes, MaximumBytes, MaximumRows);
        }
        catch (FogException)
        {
        }

        if (votes is not null)
        {
            Check(bytes.SequenceEqual(FogMembershipCodec.SerializeVotes(votes, MaximumBytes, MaximumRows)), "vote canonical round-trip");
        }

        FogMembershipReply? reply = null;
        try
        {
            reply = FogMembershipCodec.ParseReply(bytes, MaximumBytes);
        }
        catch (FogException)
        {
        }

        if (reply is not null)
        {
            Check(bytes.SequenceEqual(FogMembershipCodec.SerializeReply(reply, MaximumBytes)), "reply canonical round-trip");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
