using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeGuardLedgerCodecTests
{
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("codec-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

    [Fact]
    public void Roundtrips_empty_and_every_pending_phase_and_deserialized_state_continues_immutable_transitions()
    {
        var empty = new FlowerUpgradeGuardLedgerState("2026-12-31", 3, 240, null);
        var json = FlowerUpgradeGuardLedgerCodec.Serialize(empty);
        Assert.Contains("\"version\":1", json); Assert.Contains("\"pending\":null", json);
        Assert.True(FlowerUpgradeGuardLedgerCodec.TryDeserialize(json, out var emptyBack, out var error)); Assert.Null(error); Assert.Equal(empty, emptyBack);
        foreach (var phase in Enum.GetValues<FlowerUpgradeLedgerPhase>())
        {
            var state = new FlowerUpgradeGuardLedgerState("2026-12-31", 1, 80, new FlowerUpgradeLedgerPending(23001, 1, 80, 22001, 1, phase));
            var serialized = FlowerUpgradeGuardLedgerCodec.Serialize(state);
            Assert.True(FlowerUpgradeGuardLedgerCodec.TryDeserialize(serialized, out var restored, out error)); Assert.Null(error); Assert.Equal(state, restored);
            Assert.Equal(serialized, FlowerUpgradeGuardLedgerCodec.Serialize(restored!));
        }
        var reserved = FlowerUpgradeGuardLedgerRules.Prepare(null, T0, Utc8, Cost).State!;
        Assert.True(FlowerUpgradeGuardLedgerCodec.TryDeserialize(FlowerUpgradeGuardLedgerCodec.Serialize(reserved), out var loaded, out _));
        var flight = FlowerUpgradeGuardLedgerRules.MarkInFlight(loaded); Assert.True(flight.Accepted);
        var back = FlowerUpgradeGuardLedgerCodec.Serialize(flight.State!);
        Assert.True(FlowerUpgradeGuardLedgerCodec.TryDeserialize(back, out var settledInput, out _));
        var settled = FlowerUpgradeGuardLedgerRules.Settle(settledInput, FlowerUpgradeLedgerPhase.Confirmed); Assert.True(settled.Accepted); Assert.Equal(1, settled.State!.AttemptsToday);
    }

    [Fact]
    public void Empty_whitespace_wrong_version_and_invalid_serializable_state_fail_closed()
    {
        Assert.Equal("flower-upgrade-ledger-json-empty", DeserializeError(""));
        Assert.Equal("flower-upgrade-ledger-json-empty", DeserializeError("   "));
        Assert.Equal("flower-upgrade-ledger-version-invalid", DeserializeError("""{"version":2,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":null}"""));
        Assert.Throws<ArgumentException>(() => FlowerUpgradeGuardLedgerCodec.Serialize(new FlowerUpgradeGuardLedgerState("bad-day", 0, 0, null)));
        Assert.Throws<ArgumentException>(() => FlowerUpgradeGuardLedgerCodec.Serialize(new FlowerUpgradeGuardLedgerState("2026-12-31", 0, 0, new FlowerUpgradeLedgerPending(23001, 1, 80, 22001, 1, (FlowerUpgradeLedgerPhase)99))));
    }

    [Theory]
    [InlineData("""not json""")]
    [InlineData("""null""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":null,"extra":1}""")]
    [InlineData("""{"version":1,"dayKey":"2026-13-40","attemptsToday":0,"goldSpentToday":0,"pending":null}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":-1,"goldSpentToday":0,"pending":null}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":1.5,"pending":null}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":{"flowerId":23001,"level":1,"goldCost":80,"eliteItemId":22001,"eliteCost":1,"phase":"bogus"}}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":{"flowerId":23001,"level":1,"goldCost":0,"eliteItemId":22001,"eliteCost":1,"phase":"pending"}}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":{"flowerId":23001,"level":0,"goldCost":80,"eliteItemId":22001,"eliteCost":1,"phase":"pending"}}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":{"flowerId":23001,"level":1,"goldCost":80,"eliteItemId":22001,"eliteCost":1,"phase":"pending","extra":1}}""")]
    [InlineData("""{"version":1,"dayKey":"2026-12-31","attemptsToday":0,"goldSpentToday":0,"pending":{"flowerId":23001,"level":1,"eliteItemId":22001,"eliteCost":1,"phase":"pending"}}""")]
    public void Malformed_extra_missing_wrong_type_or_invalid_pending_json_is_rejected(string json)
    {
        Assert.Equal("flower-upgrade-ledger-json-invalid", DeserializeError(json));
    }

    private static string? DeserializeError(string json)
    {
        var ok = FlowerUpgradeGuardLedgerCodec.TryDeserialize(json, out var state, out var error);
        Assert.False(ok); Assert.Null(state); Assert.NotNull(error); return error;
    }
}
