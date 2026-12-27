using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlDailyFreeReceiptTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone(
        "test-utc8", TimeSpan.FromHours(8), "test UTC+8", "test UTC+8");

    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    private static JsonObject Sync(string iso) => new()
    {
        ["pearlTot"] = new JsonObject
        {
            ["pearl"] = new JsonObject { ["recvDailyDate"] = iso },
        },
    };

    private static PearlDailyFreePlan ReadyBaseline()
    {
        var plan = PearlDailyFreePlanner.Plan(
            Sync("2026-12-31T15:00:00Z"), new PearlDailyFreePolicy(true), Unix("2026-12-31T16:30:00Z"), Utc8);
        Assert.Equal(PearlDailyFreePlanner.PhaseReady, plan.Phase);
        return plan;
    }

    [Fact]
    public void Confirms_only_when_after_ledger_date_advances_into_the_baseline_dispatch_local_day()
    {
        var baseline = ReadyBaseline();
        var after = Sync("2026-12-31T16:05:00Z");
        var receipt = PearlDailyFreeReceiptVerifier.Verify(baseline, after, Utc8);

        Assert.True(receipt.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonConfirmed, receipt.Reason);
        Assert.Equal(Unix("2026-12-31T16:05:00Z"), receipt.AfterRecvDailyDateUnixMs);
        Assert.Equal("2027-01-01", receipt.AfterLocalDay);
        Assert.False(receipt.RewardEvidenceEvaluated);
    }

    [Fact]
    public void Same_date_or_different_local_day_never_confirms_and_does_not_use_utc_day()
    {
        var baseline = ReadyBaseline();
        var unchanged = PearlDailyFreeReceiptVerifier.Verify(baseline, Sync("2026-12-31T15:00:00Z"), Utc8);
        Assert.False(unchanged.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonUnexpectedDay, unchanged.Reason);
        Assert.Equal("2026-12-31", unchanged.AfterLocalDay);
        Assert.False(unchanged.RewardEvidenceEvaluated);

        // 2027-01-01T16:05Z is 2027-01-02 in UTC+8, not the dispatch local day 2027-01-01.
        var nextLocalDay = PearlDailyFreeReceiptVerifier.Verify(baseline, Sync("2027-01-01T16:05:00Z"), Utc8);
        Assert.False(nextLocalDay.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonUnexpectedDay, nextLocalDay.Reason);
        Assert.Equal("2027-01-02", nextLocalDay.AfterLocalDay);

        var nonAdvancingSameDayBaseline = baseline with
        {
            RecvDailyDateUnixMs = Unix("2027-01-02T16:00:00Z"),
        };
        var notAdvanced = PearlDailyFreeReceiptVerifier.Verify(nonAdvancingSameDayBaseline,
            Sync("2026-12-31T16:05:00Z"), Utc8);
        Assert.False(notAdvanced.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonNotAdvanced, notAdvanced.Reason);
        Assert.Equal("2027-01-01", notAdvanced.AfterLocalDay);
    }

    [Fact]
    public void Unavailable_or_malformed_after_ledger_and_non_ready_baseline_are_pending_without_throw()
    {
        var baseline = ReadyBaseline();
        var missing = PearlDailyFreeReceiptVerifier.Verify(baseline, new JsonObject(), Utc8);
        Assert.False(missing.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonLedgerUnavailable, missing.Reason);
        Assert.Null(missing.AfterRecvDailyDateUnixMs);

        var malformed = PearlDailyFreeReceiptVerifier.Verify(baseline,
            Sync("2027-01-01T00:05:00"), Utc8);
        Assert.False(malformed.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonDateUnknown, malformed.Reason);
        Assert.Null(malformed.AfterLocalDay);

        var disabled = PearlDailyFreePlanner.Plan(Sync("2026-12-31T15:00:00Z"), null,
            Unix("2026-12-31T16:30:00Z"), Utc8);
        var invalid = PearlDailyFreeReceiptVerifier.Verify(disabled, Sync("2026-12-31T16:05:00Z"), Utc8);
        Assert.False(invalid.Confirmed);
        Assert.Equal(PearlDailyFreeReceiptVerifier.ReasonInvalidBaseline, invalid.Reason);
        Assert.False(invalid.RewardEvidenceEvaluated);
    }
}
