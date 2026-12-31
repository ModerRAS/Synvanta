using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicStoryAttemptArchiveRulesTests
{
    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] P1Dup = ["period-1", "period-1"];
    private static readonly string[] EmptyKey = [""];
    private static readonly string[] BadKeySet = ["period-1", ""];
    private static readonly string[] LoneHighSurrogateKey = ["\uD800"];

    private static CyclicStoryAttemptEntry Entry(long id, long batchId = 1, string periodKey = "period-1", long orderIdx = 10, CyclicStoryAttemptPhase phase = CyclicStoryAttemptPhase.Confirmed)
        => new(id, new CyclicStoryAttemptKey(batchId, periodKey, orderIdx), phase);

    private static CyclicStoryAttemptLedger Ledger(params CyclicStoryAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Theory]
    [InlineData(CyclicStoryAttemptPhase.Confirmed)]
    [InlineData(CyclicStoryAttemptPhase.BusinessRejected)]
    public void Partition_ArchivesTerminalEntriesInClosedPeriod(CyclicStoryAttemptPhase phase)
    {
        var state = Ledger(Entry(1, phase: phase));
        Assert.True(CyclicStoryAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Empty(kept!.Entries);
        Assert.Single(archivable!.Entries);
        Assert.Equal(phase, archivable.Entries[0].Phase);
    }

    [Theory]
    [InlineData(CyclicStoryAttemptPhase.Pending)]
    [InlineData(CyclicStoryAttemptPhase.InFlight)]
    [InlineData(CyclicStoryAttemptPhase.Unknown)]
    public void Partition_KeepsNonTerminalEntriesLiveEvenWhenPeriodClosed(CyclicStoryAttemptPhase phase)
    {
        var state = Ledger(Entry(1, phase: phase));
        Assert.True(CyclicStoryAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_KeepsTerminalEntriesInUndeclaredPeriodLive()
    {
        var state = Ledger(Entry(1), Entry(2, batchId: 2, periodKey: "period-2", orderIdx: 20));
        Assert.True(CyclicStoryAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Equal("period-2", kept.Entries[0].Key.PeriodKey);
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_DuplicateClosedKeysAreDeduplicated()
    {
        var state = Ledger(Entry(1));
        Assert.True(CyclicStoryAttemptRules.TryPartition(state, P1Dup, out _, out var archivable));
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_NullClosedSetIsRejected()
        => Assert.False(CyclicStoryAttemptRules.TryPartition(Ledger(Entry(1)), null, out _, out _));

    [Fact]
    public void Partition_EmptyClosedSetIsValidAndArchivesNothing()
    {
        Assert.True(CyclicStoryAttemptRules.TryPartition(Ledger(Entry(1)), Array.Empty<string>(), out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_InvalidClosedKeyIsRejected()
        => Assert.False(CyclicStoryAttemptRules.TryPartition(Ledger(Entry(1)), EmptyKey, out _, out _));

    [Fact]
    public void Partition_InvalidStateIsRejected()
        => Assert.False(CyclicStoryAttemptRules.TryPartition(Ledger(Entry(1), Entry(1, orderIdx: 11)), P1, out _, out _));

    [Theory]
    [InlineData("p")]
    [InlineData("period-1")]
    [InlineData("CON")]
    [InlineData("a/b")]
    public void IsValidPeriodKey_AcceptsOpaqueKeys(string periodKey)
        => Assert.True(CyclicStoryAttemptRules.IsValidPeriodKey(periodKey));

    [Fact]
    public void IsValidPeriodKey_UsesUtf8ByteLength()
    {
        Assert.True(CyclicStoryAttemptRules.IsValidPeriodKey(new string('é', 32)));
        Assert.False(CyclicStoryAttemptRules.IsValidPeriodKey(new string('é', 33)));
    }

    [Fact]
    public void IsValidPeriodKey_RejectsNullEmptyAndOver64Bytes()
    {
        Assert.False(CyclicStoryAttemptRules.IsValidPeriodKey(null));
        Assert.False(CyclicStoryAttemptRules.IsValidPeriodKey(string.Empty));
        Assert.False(CyclicStoryAttemptRules.IsValidPeriodKey(new string('a', 65)));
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
            Assert.False(CyclicStoryAttemptRules.IsValidPeriodKey(periodKey));
    }

    [Theory]
    [InlineData("\uD83D\uDE00")]
    [InlineData("\uFFFD")]
    [InlineData("\u0000")]
    [InlineData("\u0001")]
    public void IsValidPeriodKey_AcceptsWellFormedUtf8(string periodKey)
        => Assert.True(CyclicStoryAttemptRules.IsValidPeriodKey(periodKey));

    [Fact]
    public void TryValidateClosedPeriodKeys_RejectsUnpairedSurrogateKey()
        => Assert.False(CyclicStoryAttemptRules.TryValidateClosedPeriodKeys(LoneHighSurrogateKey, out _));

    [Fact]
    public void TryValidateClosedPeriodKeys_NullIsRejected()
        => Assert.False(CyclicStoryAttemptRules.TryValidateClosedPeriodKeys(null, out _));

    [Fact]
    public void TryValidateClosedPeriodKeys_DeduplicatesAndAccepts()
    {
        Assert.True(CyclicStoryAttemptRules.TryValidateClosedPeriodKeys(P1Dup, out var closed));
        Assert.Single(closed);
    }

    [Fact]
    public void TryValidateClosedPeriodKeys_BadKeyFailsWholeSet()
        => Assert.False(CyclicStoryAttemptRules.TryValidateClosedPeriodKeys(BadKeySet, out _));

    [Fact]
    public void IsValid_WithMaxEntries_EnforcesShardCapOnly()
    {
        var state = Ledger(Entry(1), Entry(2, orderIdx: 11));
        Assert.True(CyclicStoryAttemptRules.IsValid(state, 2));
        Assert.False(CyclicStoryAttemptRules.IsValid(state, 1));
        Assert.True(CyclicStoryAttemptRules.IsValid(state));
    }

    [Fact]
    public void MergeArchive_MergesTerminalEntriesSortedByAttemptId()
    {
        var archive = Ledger(Entry(5, orderIdx: 50));
        Assert.True(CyclicStoryAttemptRules.TryMergeArchive(archive, new[] { Entry(3, orderIdx: 30) }, out var merged));
        Assert.Equal(2, merged!.Entries.Length);
        Assert.Equal(3, merged.Entries[0].AttemptId);
        Assert.Equal(5, merged.Entries[1].AttemptId);
    }

    [Fact]
    public void MergeArchive_IdempotentForIdenticalRetry()
    {
        var archive = Ledger(Entry(1));
        Assert.True(CyclicStoryAttemptRules.TryMergeArchive(archive, new[] { Entry(1) }, out var merged));
        Assert.Equal(archive, merged);
    }

    [Fact]
    public void MergeArchive_RejectsSameKeyDifferentContent()
        => Assert.False(CyclicStoryAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2) }, out _));

    [Fact]
    public void MergeArchive_RejectsDuplicateAttemptIdWithDifferentKey()
        => Assert.False(CyclicStoryAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(1, orderIdx: 99) }, out _));

    [Fact]
    public void MergeArchive_RejectsNonTerminalIncoming()
        => Assert.False(CyclicStoryAttemptRules.TryMergeArchive(CyclicStoryAttemptLedger.Empty, new[] { Entry(1, phase: CyclicStoryAttemptPhase.Pending) }, out _));

    [Fact]
    public void MergeArchive_RejectsNonTerminalExisting()
        => Assert.False(CyclicStoryAttemptRules.TryMergeArchive(Ledger(Entry(1, phase: CyclicStoryAttemptPhase.InFlight)), new[] { Entry(2, orderIdx: 11) }, out _));

    [Fact]
    public void MergeArchive_RejectsMixedPeriodKeys()
        => Assert.False(CyclicStoryAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2, periodKey: "period-2", orderIdx: 11) }, out _));

    [Fact]
    public void MergeArchive_EnforcesPerPeriodCap()
    {
        var incoming = Enumerable.Range(1, 501).Select(i => Entry(i, orderIdx: i)).ToArray();
        Assert.False(CyclicStoryAttemptRules.TryMergeArchive(CyclicStoryAttemptLedger.Empty, incoming, out _));
    }

    [Fact]
    public void MergeArchive_AcceptsExactly500()
    {
        var incoming = Enumerable.Range(1, 500).Select(i => Entry(i, orderIdx: i)).ToArray();
        Assert.True(CyclicStoryAttemptRules.TryMergeArchive(CyclicStoryAttemptLedger.Empty, incoming, out var merged));
        Assert.Equal(500, merged!.Entries.Length);
    }
}
