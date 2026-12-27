using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterEligibilityTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long Noon = DateTimeOffset.Parse("2026-12-28T04:00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static JsonObject Sync(string rTime = "2026-12-27T12:00:00+08:00", params int[] idx) => new()
    {
        ["freeWater"] = new JsonObject
        {
            ["rTime"] = rTime,
            ["recvIdx"] = new JsonArray(idx.Select(static i => JsonValue.Create(i)).ToArray()),
        },
    };
    private static FreeWaterEligibilityReport Plan(JsonNode? sync, bool enabled = true, long? water = 15, int threshold = 16,
        IReadOnlyList<FreeWaterWindow>? windows = null, long? now = null) =>
        FreeWaterEligibilityPlanner.Plan(sync, windows, enabled, water, threshold, now ?? Noon, Utc8);

    [Fact]
    public void Eligible_low_water_in_open_default_slot_yields_only_one_idx_request_for_explicit_timezone()
    {
        var report = Plan(Sync());
        Assert.Equal(FreeWaterEligibilityPlanner.PhaseReady, report.Phase);
        Assert.Null(report.Reason);
        Assert.Equal(0, report.ActiveSlotIndex);
        Assert.Empty(report.ReceivedTodayIndices);
        var request = Assert.IsType<FreeWaterPlannedRequest>(report.PlannedRequest);
        Assert.Equal("gs.freeWater.recv", request.Interface);
        Assert.Equal(0, request.Idx);
        Assert.True(report.PreflightOnly);
        Assert.False(report.WritesSupported);

        var disabled = Plan(Sync(), enabled: false);
        Assert.Equal("free-water-disabled", disabled.Reason);
        Assert.Null(disabled.PlannedRequest);
        Assert.Equal("free-water-authority-unknown", Plan(Sync(), water: null).Reason);
        Assert.Equal("free-water-authority-unknown", Plan(Sync(), water: -1).Reason);
        Assert.Equal("free-water-water-not-low", Plan(Sync(), water: 16).Reason);
    }

    [Fact]
    public void Same_local_day_received_idx_is_respected_while_previous_day_indices_are_ignored()
    {
        var sameDay = Sync("2026-12-28T00:00:00+08:00", 0, 1, 0);
        var report = Plan(sameDay);
        Assert.Equal("free-water-slot-already-received-today", report.Reason);
        Assert.Equal([0, 1], report.ReceivedTodayIndices.OrderBy(static i => i).ToArray());
        Assert.Null(report.PlannedRequest);

        var otherIndex = Plan(Sync("2026-12-28T00:00:00+08:00", 1));
        Assert.Equal(FreeWaterEligibilityPlanner.PhaseReady, otherIndex.Phase);
        Assert.Equal(0, otherIndex.PlannedRequest!.Idx);
        Assert.Equal([1], otherIndex.ReceivedTodayIndices);

        Assert.Empty(Plan(Sync("2026-12-27T23:59:59+08:00", 0, 1)).ReceivedTodayIndices);
        Assert.Equal("free-water-received-indices-invalid", Plan(Sync("2026-12-28T00:00:00+08:00", -1)).Reason);
        Assert.Equal("free-water-ledger-time-unknown", Plan(Sync("2026-12-28T12:00:00")).Reason);
    }

    [Fact]
    public void Explicit_windows_are_left_closed_right_open_and_invalid_or_empty_configs_fail_closed()
    {
        var window = new[] { new FreeWaterWindow(12, 13) };
        Assert.Equal(FreeWaterEligibilityPlanner.PhaseReady, Plan(Sync(), windows: window).Phase);
        Assert.Equal("free-water-no-active-window", Plan(Sync(), windows: window, now: Noon + 3_600_000).Reason);
        Assert.Equal("free-water-no-active-window", Plan(Sync(), windows: window, now: Noon - 1_000).Reason);
        Assert.Equal("free-water-no-active-window", Plan(Sync(), now: Noon - 7_200_000).Reason);
        Assert.Equal("free-water-window-config-invalid", Plan(Sync(), windows: []).Reason);
        Assert.Equal("free-water-window-config-invalid", Plan(Sync(), windows: [new FreeWaterWindow(14, 11)]).Reason);
        Assert.Equal("free-water-threshold-invalid", Plan(Sync(), threshold: -1).Reason);
    }

    [Fact]
    public void Missing_conflicting_or_malformed_ledger_blocks_without_a_guessed_slot()
    {
        Assert.Equal("free-water-ledger-missing", Plan(null).Reason);
        Assert.Equal("free-water-ledger-missing", Plan(new JsonObject()).Reason);
        var conflict = new JsonObject
        {
            ["freeWater"] = new JsonObject { ["rTime"] = "2026-12-27T12:00:00+08:00", ["recvIdx"] = new JsonArray() },
            ["freeWaterTot"] = new JsonObject { ["freeWater"] = new JsonObject { ["rTime"] = "2026-12-26T12:00:00+08:00", ["recvIdx"] = new JsonArray() } },
        };
        Assert.Equal("free-water-ledger-conflict", Plan(conflict).Reason);
        Assert.Equal("free-water-ledger-shape-invalid", Plan(new JsonObject { ["freeWater"] = new JsonArray() }).Reason);
        Assert.Equal("free-water-clock-invalid", Plan(Sync(), now: 0).Reason);
    }
}
