using System.Collections.Immutable;
using MyGardenWorld.Rules.Mail;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new MailAttemptLedger(ImmutableArray.Create(
            new MailAttemptEntry(1, new MailAttemptKey(10, 20), MailAttemptPhase.Reserved)));
        Assert.True(MailAttemptCodec.TryDeserialize(MailAttemptCodec.Serialize(ledger), out var roundtrip, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries[0], roundtrip!.Entries[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"msId\":10,\"allId\":20,\"phase\":9}]}")]
    public void bad_shapes_rejected(string json) => Assert.False(MailAttemptCodec.TryDeserialize(json, out _, out var error), error);
}
