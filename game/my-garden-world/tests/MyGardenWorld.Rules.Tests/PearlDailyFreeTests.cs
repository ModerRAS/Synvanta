using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlDailyFreeTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone(
        "test-utc8", TimeSpan.FromHours(8), "test UTC+8", "test UTC+8");

    private static JsonObject Sync(JsonNode? recvDailyDate) => new()
    {
        ["pearlTot"] = new JsonObject
        {
            ["pearl"] = new JsonObject { ["recvDailyDate"] = recvDailyDate },
        },
    };

    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    [Fact]
    public void Default_disabled_and_invalid_clock_expose_no_request()
    {
        var now = Unix("2026-12-31T16:30:00Z");
        var sync = Sync("2026-12-31T15:00:00Z");
        var disabled = PearlDailyFreePlanner.Plan(sync, null, now, Utc8);
        Assert.Equal(PearlDailyFreePlanner.PhaseBlocked, disabled.Phase);
        Assert.Equal([PearlDailyFreePlanner.ReasonDisabled], disabled.Reasons);
        Assert.Null(disabled.PlannedRequest);
        Assert.False(disabled.WritesSupported);
        Assert.False(disabled.DurableIntentSupported);

        var invalidClock = PearlDailyFreePlanner.Plan(sync, new PearlDailyFreePolicy(true), 0, Utc8);
        Assert.Equal([PearlDailyFreePlanner.ReasonClockInvalid], invalidClock.Reasons);
        Assert.Null(invalidClock.PlannedRequest);
    }

    [Fact]
    public void Local_day_is_resolved_in_explicit_timezone_and_eligible_date_produces_only_one_empty_args_request()
    {
        var now = Unix("2026-12-31T16:30:00Z");
        var utcPreviousDayButLocalYesterday = "2026-12-31T15:00:00Z";
        var plan = PearlDailyFreePlanner.Plan(Sync(utcPreviousDayButLocalYesterday),
            new PearlDailyFreePolicy(true), now, Utc8);

        Assert.Equal(PearlDailyFreePlanner.PhaseReady, plan.Phase);
        Assert.Empty(plan.Reasons);
        Assert.Equal(Unix(utcPreviousDayButLocalYesterday), plan.RecvDailyDateUnixMs);
        Assert.Equal("2026-12-31", plan.ReceivedLocalDay);
        Assert.Equal("2027-01-01", plan.NowLocalDay);
        var request = Assert.IsType<PearlDailyFreePlannedRequest>(plan.PlannedRequest);
        Assert.Equal("gs.pearl.recvDailyFree", request.Interface);
        Assert.Empty(request.Args);
        Assert.False(plan.WritesSupported);
        Assert.False(plan.DurableIntentSupported);

        // In UTC both timestamps fall on 2026-12-31; the explicit UTC+8 zone makes the ledger date local today.
        var receivedToday = PearlDailyFreePlanner.Plan(Sync("2026-12-31T16:05:00Z"),
            new PearlDailyFreePolicy(true), now, Utc8);
        Assert.Equal(PearlDailyFreePlanner.PhaseBlocked, receivedToday.Phase);
        Assert.Equal([PearlDailyFreePlanner.ReasonAlreadyReceived], receivedToday.Reasons);
        Assert.Null(receivedToday.PlannedRequest);
        Assert.Equal("2027-01-01", receivedToday.ReceivedLocalDay);
        Assert.Equal("2027-01-01", receivedToday.NowLocalDay);

        var offsetDate = PearlDailyFreePlanner.Plan(Sync("2026-12-31T23:00:00+08:00"),
            new PearlDailyFreePolicy(true), now, Utc8);
        Assert.Equal(PearlDailyFreePlanner.PhaseReady, offsetDate.Phase);
        Assert.Equal("2026-12-31", offsetDate.ReceivedLocalDay);

        var numeric = PearlDailyFreePlanner.Plan(Sync(JsonValue.Create(now - 3_600_000)),
            new PearlDailyFreePolicy(true), now, Utc8);
        Assert.Equal(PearlDailyFreePlanner.PhaseReady, numeric.Phase);
        Assert.Equal(now - 3_600_000, numeric.RecvDailyDateUnixMs);
    }

    [Fact]
    public void Missing_or_non_explicit_ledger_date_is_blocked_without_request()
    {
        var now = Unix("2026-12-31T16:30:00Z");
        var policy = new PearlDailyFreePolicy(true);
        JsonNode?[] invalidDates =
        [
            null,
            JsonValue.Create(""),
            JsonValue.Create("1700000000000"),
            JsonValue.Create("2026-12-31T23:00:00"),
            JsonValue.Create("2027-01-01"),
            JsonValue.Create("fixture-not-a-date"),
            JsonValue.Create(0),
            JsonValue.Create(-1),
            JsonValue.Create(1.5),
        ];
        foreach (var invalid in invalidDates)
        {
            var result = PearlDailyFreePlanner.Plan(Sync(invalid), policy, now, Utc8);
            Assert.Equal(PearlDailyFreePlanner.PhaseBlocked, result.Phase);
            Assert.Equal([PearlDailyFreePlanner.ReasonDateUnknown], result.Reasons);
            Assert.Null(result.PlannedRequest);
            Assert.Null(result.RecvDailyDateUnixMs);
        }

        JsonNode?[] missingLedgers =
        [
            null,
            new JsonArray(),
            new JsonObject(),
            new JsonObject { ["pearlTot"] = new JsonObject() },
            new JsonObject { ["pearlTot"] = new JsonObject { ["pearl"] = new JsonArray() } },
            new JsonObject { ["pearlTot"] = new JsonArray() },
        ];
        foreach (var invalid in missingLedgers)
        {
            var result = PearlDailyFreePlanner.Plan(invalid, policy, now, Utc8);
            Assert.Equal(PearlDailyFreePlanner.PhaseBlocked, result.Phase);
            Assert.Equal([PearlDailyFreePlanner.ReasonLedgerMissing], result.Reasons);
            Assert.Null(result.PlannedRequest);
        }

        var missingProperty = PearlDailyFreePlanner.Plan(new JsonObject
        {
            ["pearlTot"] = new JsonObject { ["pearl"] = new JsonObject() },
        }, policy, now, Utc8);
        Assert.Equal([PearlDailyFreePlanner.ReasonDateUnknown], missingProperty.Reasons);
    }
}
