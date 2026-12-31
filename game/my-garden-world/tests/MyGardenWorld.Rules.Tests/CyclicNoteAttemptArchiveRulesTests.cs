using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteAttemptArchiveRulesTests
{
    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] P1Dup = ["period-1", "period-1"];
    private static readonly string[] EmptyKey = [""];
    private static readonly string[] BadKeySet = ["period-1", ""];
    private static readonly string[] LoneHighSurrogateKey = ["\uD800"];

    private static CyclicNoteAttemptEntry Entry(long id, long batchId = 1, string periodKey = "period-1", long taskId = 10, CyclicNoteAttemptPhase phase = CyclicNoteAttemptPhase.Confirmed)
        => new(id, new CyclicNoteAttemptKey(batchId, periodKey, taskId), phase);

    private static CyclicNoteAttemptLedger Ledger(params CyclicNoteAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Theory]
    [InlineData(CyclicNoteAttemptPhase.Confirmed)]
    [InlineData(CyclicNoteAttemptPhase.BusinessRejected)]
    [InlineData(CyclicNoteAttemptPhase.Abandoned)]
    public void Partition_ArchivesTerminalEntriesInClosedPeriod(CyclicNoteAttemptPhase phase)
    {
        var state = Ledger(Entry(1, phase: phase));
        Assert.True(CyclicNoteAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Empty(kept!.Entries);
        Assert.Single(archivable!.Entries);
        Assert.Equal(phase, archivable.Entries[0].Phase);
    }

    [Theory]
    [InlineData(CyclicNoteAttemptPhase.Pending)]
    [InlineData(CyclicNoteAttemptPhase.InFlight)]
    [InlineData(CyclicNoteAttemptPhase.Unknown)]
    public void Partition_KeepsNonTerminalEntriesLiveEvenWhenPeriodClosed(CyclicNoteAttemptPhase phase)
    {
        var state = Ledger(Entry(1, phase: phase));
        Assert.True(CyclicNoteAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_KeepsTerminalEntriesInUndeclaredPeriodLive()
    {
        var state = Ledger(Entry(1), Entry(2, batchId: 2, periodKey: "period-2", taskId: 20));
        Assert.True(CyclicNoteAttemptRules.TryPartition(state, P1, out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Equal("period-2", kept.Entries[0].Key.PeriodKey);
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_DuplicateClosedKeysAreDeduplicated()
    {
        var state = Ledger(Entry(1));
        Assert.True(CyclicNoteAttemptRules.TryPartition(state, P1Dup, out _, out var archivable));
        Assert.Single(archivable!.Entries);
    }

    [Fact]
    public void Partition_NullClosedSetIsRejected()
        => Assert.False(CyclicNoteAttemptRules.TryPartition(Ledger(Entry(1)), null, out _, out _));

    [Fact]
    public void Partition_EmptyClosedSetIsValidAndArchivesNothing()
    {
        Assert.True(CyclicNoteAttemptRules.TryPartition(Ledger(Entry(1)), Array.Empty<string>(), out var kept, out var archivable));
        Assert.Single(kept!.Entries);
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void Partition_InvalidClosedKeyIsRejected()
        => Assert.False(CyclicNoteAttemptRules.TryPartition(Ledger(Entry(1)), EmptyKey, out _, out _));

    [Fact]
    public void Partition_InvalidStateIsRejected()
        => Assert.False(CyclicNoteAttemptRules.TryPartition(Ledger(Entry(1), Entry(1, taskId: 11)), P1, out _, out _));

    [Theory]
    [InlineData("p")]
    [InlineData("period-1")]
    [InlineData("CON")]
    [InlineData("a/b")]
    public void IsValidPeriodKey_AcceptsOpaqueKeys(string periodKey)
        => Assert.True(CyclicNoteAttemptRules.IsValidPeriodKey(periodKey));

    [Fact]
    public void IsValidPeriodKey_UsesUtf8ByteLength()
    {
        Assert.True(CyclicNoteAttemptRules.IsValidPeriodKey(new string('é', 32)));
        Assert.False(CyclicNoteAttemptRules.IsValidPeriodKey(new string('é', 33)));
    }

    [Fact]
    public void IsValidPeriodKey_RejectsNullEmptyAndOver64Bytes()
    {
        Assert.False(CyclicNoteAttemptRules.IsValidPeriodKey(null));
        Assert.False(CyclicNoteAttemptRules.IsValidPeriodKey(string.Empty));
        Assert.False(CyclicNoteAttemptRules.IsValidPeriodKey(new string('a', 65)));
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
            Assert.False(CyclicNoteAttemptRules.IsValidPeriodKey(periodKey));
    }

    [Theory]
    [InlineData("\uD83D\uDE00")]
    [InlineData("\uFFFD")]
    [InlineData("\u0000")]
    [InlineData("\u0001")]
    public void IsValidPeriodKey_AcceptsWellFormedUtf8(string periodKey)
        => Assert.True(CyclicNoteAttemptRules.IsValidPeriodKey(periodKey));

    [Fact]
    public void TryValidateClosedPeriodKeys_RejectsUnpairedSurrogateKey()
        => Assert.False(CyclicNoteAttemptRules.TryValidateClosedPeriodKeys(LoneHighSurrogateKey, out _));

    [Fact]
    public void TryValidateClosedPeriodKeys_NullIsRejected()
        => Assert.False(CyclicNoteAttemptRules.TryValidateClosedPeriodKeys(null, out _));

    [Fact]
    public void TryValidateClosedPeriodKeys_DeduplicatesAndAccepts()
    {
        Assert.True(CyclicNoteAttemptRules.TryValidateClosedPeriodKeys(P1Dup, out var closed));
        Assert.Single(closed);
    }

    [Fact]
    public void TryValidateClosedPeriodKeys_BadKeyFailsWholeSet()
        => Assert.False(CyclicNoteAttemptRules.TryValidateClosedPeriodKeys(BadKeySet, out _));

    [Fact]
    public void IsValid_WithMaxEntries_EnforcesShardCapOnly()
    {
        var state = Ledger(Entry(1), Entry(2, taskId: 11));
        Assert.True(CyclicNoteAttemptRules.IsValid(state, 2));
        Assert.False(CyclicNoteAttemptRules.IsValid(state, 1));
        Assert.True(CyclicNoteAttemptRules.IsValid(state));
    }

    [Fact]
    public void MergeArchive_MergesTerminalEntriesSortedByAttemptId()
    {
        var archive = Ledger(Entry(5, taskId: 50));
        Assert.True(CyclicNoteAttemptRules.TryMergeArchive(archive, new[] { Entry(3, taskId: 30) }, out var merged));
        Assert.Equal(2, merged!.Entries.Length);
        Assert.Equal(3, merged.Entries[0].AttemptId);
        Assert.Equal(5, merged.Entries[1].AttemptId);
    }

    [Fact]
    public void MergeArchive_IdempotentForIdenticalRetry()
    {
        var archive = Ledger(Entry(1));
        Assert.True(CyclicNoteAttemptRules.TryMergeArchive(archive, new[] { Entry(1) }, out var merged));
        Assert.Equal(archive, merged);
    }

    [Fact]
    public void MergeArchive_RejectsSameKeyDifferentContent()
        => Assert.False(CyclicNoteAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2) }, out _));

    [Fact]
    public void MergeArchive_RejectsDuplicateAttemptIdWithDifferentKey()
        => Assert.False(CyclicNoteAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(1, taskId: 99) }, out _));

    [Fact]
    public void MergeArchive_RejectsNonTerminalIncoming()
        => Assert.False(CyclicNoteAttemptRules.TryMergeArchive(CyclicNoteAttemptLedger.Empty, new[] { Entry(1, phase: CyclicNoteAttemptPhase.Pending) }, out _));

    [Fact]
    public void MergeArchive_RejectsNonTerminalExisting()
        => Assert.False(CyclicNoteAttemptRules.TryMergeArchive(Ledger(Entry(1, phase: CyclicNoteAttemptPhase.InFlight)), new[] { Entry(2, taskId: 11) }, out _));

    [Fact]
    public void MergeArchive_RejectsMixedPeriodKeys()
        => Assert.False(CyclicNoteAttemptRules.TryMergeArchive(Ledger(Entry(1)), new[] { Entry(2, periodKey: "period-2", taskId: 11) }, out _));

    [Fact]
    public void MergeArchive_EnforcesPerPeriodCap()
    {
        var incoming = Enumerable.Range(1, 501).Select(i => Entry(i, taskId: i)).ToArray();
        Assert.False(CyclicNoteAttemptRules.TryMergeArchive(CyclicNoteAttemptLedger.Empty, incoming, out _));
    }

    [Fact]
    public void MergeArchive_AcceptsExactly500()
    {
        var incoming = Enumerable.Range(1, 500).Select(i => Entry(i, taskId: i)).ToArray();
        Assert.True(CyclicNoteAttemptRules.TryMergeArchive(CyclicNoteAttemptLedger.Empty, incoming, out var merged));
        Assert.Equal(500, merged!.Entries.Length);
    }
}
