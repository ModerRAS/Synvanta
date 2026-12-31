using System.Collections.Immutable;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardClaimAttemptArchiveRulesTests
{
    private static readonly string[] Week1 = ["week-1"];
    private static readonly string[] Week1Dup = ["week-1", "week-1"];
    private static readonly string[] EmptyKey = [""];
    private static readonly string[] LoneHighSurrogateKey = ["\uD800"];
    private static readonly string[] ReplacementKey = ["\uFFFD"];

    private static WeeklyRewardClaimAttemptEntry Entry(long id, string weekKey = "week-1", string claimKey = "claim", WeeklyRewardClaimAttemptPhase phase = WeeklyRewardClaimAttemptPhase.Confirmed, int rejection = WeeklyRewardClaimAttemptRules.NoRejection)
        => new(id, weekKey, WeeklyRewardClaimFamily.WeeklyActivity, claimKey, 1000, phase, rejection);

    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Theory]
    [InlineData(WeeklyRewardClaimAttemptPhase.Confirmed)]
    [InlineData(WeeklyRewardClaimAttemptPhase.Rejected)]
    public void Partition_ArchiviesTerminalEntriesInClosedWeek(WeeklyRewardClaimAttemptPhase phase)
    {
        var rejection = phase == WeeklyRewardClaimAttemptPhase.Rejected ? (int)WeeklyRewardClaimRejectionCategory.ServerRejected : WeeklyRewardClaimAttemptRules.NoRejection;
        var state = Ledger(Entry(1, phase: phase, rejection: rejection));
        Assert.True(WeeklyRewardClaimAttemptRules.TryPartition(state, Week1, out var kept, out var archivable));
        Assert.Empty(kept!.Entries);
        Assert.Single(archivable!.Entries);
    }

    [Theory]
    [InlineData(WeeklyRewardClaimAttemptPhase.Reserved)]
    [InlineData(WeeklyRewardClaimAttemptPhase.Pending)]
    [InlineData(WeeklyRewardClaimAttemptPhase.LockedUnknown)]
    public void Partition_KeepsNonTerminalEntriesLiveEvenWhenWeekClosed(WeeklyRewardClaimAttemptPhase phase)
    {
        var state = Ledger(Entry(1, phase: phase));
        Assert.True(WeeklyRewardClaimAttemptRules.TryPartition(state, Week1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_KeepsTerminalEntriesInUndeclaredWeekLive()
    {
        var state = Ledger(Entry(1), Entry(2, weekKey: "week-2", claimKey: "other"));
        Assert.True(WeeklyRewardClaimAttemptRules.TryPartition(state, Week1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Equal("week-2", kept.Entries[0].WeekKey);
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_DuplicateClosedKeysAreDeduplicated()
    {
        var state = Ledger(Entry(1));
        Assert.True(WeeklyRewardClaimAttemptRules.TryPartition(state, Week1Dup, out _, out var archivable));
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_NullClosedSetIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryPartition(Ledger(Entry(1)), null, out _, out _));
    }

    [Fact]
    public void Partition_EmptyClosedSetPartitionsNothing()
    {
        Assert.True(WeeklyRewardClaimAttemptRules.TryPartition(Ledger(Entry(1)), Array.Empty<string>(), out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_EmptyKeyClosedSetIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryPartition(Ledger(Entry(1)), EmptyKey, out _, out _));
    }

    [Fact]
    public void Partition_NullKeyClosedSetIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryPartition(Ledger(Entry(1)), new string[] { null! }, out _, out _));
    }

    [Fact]
    public void Partition_OverlongUtf8KeyIsRejected()
    {
        var longKey = new string('x', 65);
        Assert.False(WeeklyRewardClaimAttemptRules.TryPartition(Ledger(Entry(1)), new[] { longKey }, out _, out _));
    }

    [Fact]
    public void IsValidPeriodKey_UsesUtf8ByteLength()
    {
        Assert.True(WeeklyRewardClaimAttemptRules.IsValidPeriodKey("week-1"));
        Assert.True(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(new string('x', 64)));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(new string('x', 65)));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(null));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(""));
        // 32 two-byte characters = 64 bytes (valid), 33 = 66 bytes (invalid).
        Assert.True(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(new string('\u00e9', 32)));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(new string('\u00e9', 33)));
    }

    [Fact]
    public void Merge_AcceptsTerminalEntriesSortedByAttemptId()
    {
        Assert.True(WeeklyRewardClaimAttemptRules.TryMergeArchive(Ledger(Entry(2, claimKey: "b")), new[] { Entry(1), Entry(3, claimKey: "c", phase: WeeklyRewardClaimAttemptPhase.Rejected, rejection: (int)WeeklyRewardClaimRejectionCategory.NotReached) }, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void Merge_IdenticalRetryIsIdempotent()
    {
        Assert.True(WeeklyRewardClaimAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(1) }, out var merged));
        Assert.Single(merged!.Entries);
    }

    [Fact]
    public void Merge_ConflictingAttemptIdIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(1, claimKey: "other") }, out _));
    }

    [Fact]
    public void Merge_DuplicateBusinessKeyIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2) }, out _));
    }

    [Fact]
    public void Merge_NonTerminalEntryIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(WeeklyRewardClaimAttemptLedger.Empty, new[] { Entry(1, phase: WeeklyRewardClaimAttemptPhase.Pending) }, out _));
    }

    [Fact]
    public void Merge_MixedWeekKeysIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2, weekKey: "week-2", claimKey: "b") }, out _));
    }

    [Fact]
    public void Merge_InvalidRejectionIsRejected()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(WeeklyRewardClaimAttemptLedger.Empty, new[] { Entry(1, phase: WeeklyRewardClaimAttemptPhase.Rejected, rejection: 99) }, out _));
    }

    [Fact]
    public void Merge_OverCapacityIsRejected()
    {
        var incoming = Enumerable.Range(1, 501).Select(i => Entry(i, claimKey: "c" + i)).ToArray();
        Assert.False(WeeklyRewardClaimAttemptRules.TryMergeArchive(WeeklyRewardClaimAttemptLedger.Empty, incoming, out _));
        Assert.True(WeeklyRewardClaimAttemptRules.TryMergeArchive(WeeklyRewardClaimAttemptLedger.Empty, incoming.Take(500).ToArray(), out var merged));
        Assert.Equal(500, merged!.Entries.Length);
    }

    [Fact]
    public void IsValid_WithMaxEntries_UsesExplicitCap()
    {
        var entries = Enumerable.Range(1, 501).Select(i => Entry(i, claimKey: "c" + i)).ToArray();
        Assert.False(WeeklyRewardClaimAttemptRules.IsValid(Ledger(entries)));
        Assert.True(WeeklyRewardClaimAttemptRules.IsValid(Ledger(entries), 501));
        Assert.False(WeeklyRewardClaimAttemptRules.IsValid(Ledger(entries), 500));
    }

    [Fact]
    public void IsValidPeriodKey_RejectsUnpairedSurrogates()
    {
        var loneHigh = new string(new[] { (char)0xD800 });
        var loneLow = new string(new[] { (char)0xDC00 });
        var reversedPair = new string(new[] { (char)0xDC00, (char)0xD800 });
        var embeddedLoneHigh = "a" + (char)0xD800 + "b";
        var loneHighEmoji = new string(new[] { (char)0xD83D });
        foreach (var periodKey in new[] { loneHigh, loneLow, reversedPair, embeddedLoneHigh, loneHighEmoji })
            Assert.False(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey));
    }

    [Theory]
    [InlineData("\uD83D\uDE00")]
    [InlineData("\uFFFD")]
    [InlineData("\u0000")]
    [InlineData("\u0001")]
    [InlineData("\u00E9")]
    [InlineData("week-1")]
    public void IsValidPeriodKey_AcceptsWellFormedUtf8(string periodKey)
        => Assert.True(WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey));

    [Fact]
    public void TryValidateClosedPeriodKeys_RejectsUnpairedSurrogateKey()
    {
        Assert.False(WeeklyRewardClaimAttemptRules.TryValidateClosedPeriodKeys(LoneHighSurrogateKey, out _));
        Assert.True(WeeklyRewardClaimAttemptRules.TryValidateClosedPeriodKeys(ReplacementKey, out _));
    }
}