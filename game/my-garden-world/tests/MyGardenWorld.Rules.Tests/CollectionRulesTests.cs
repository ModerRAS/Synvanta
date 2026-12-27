using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Collection;

namespace MyGardenWorld.Rules.Tests;

public sealed class CollectionRulesTests
{
    private static JsonObject Row(long type, long id, long lvl, double exp) => new()
    {
        ["type"] = type,
        ["id"] = id,
        ["lvl"] = lvl,
        ["exp"] = exp,
    };

    private static JsonObject Entry(double exp, params long[] recvIds) => new()
    {
        ["exp"] = exp,
        ["recvIds"] = new JsonArray(recvIds.Select(static id => (JsonNode)JsonValue.Create(id)!).ToArray()),
    };

    private static JsonObject Map(JsonNode? type11, JsonNode? type12, JsonNode? type13) => new()
    {
        ["11"] = type11,
        ["12"] = type12,
        ["13"] = type13,
    };

    private static JsonObject Sync(JsonObject rwdMap, bool alias = false) => new()
    {
        [alias ? "$collectRwdTot" : "collectRwdTot"] = new JsonObject { ["rwdMap"] = rwdMap },
    };

    private static JsonObject Sync(JsonNode? type11, JsonNode? type12, JsonNode? type13, bool alias = false) =>
        Sync(Map(type11, type12, type13), alias);

    private static CollectionStaticConfig StandardConfig() => CollectionStaticConfigReader.Create([
        new JsonObject { ["id"] = -1 },
        Row(14, 140001, 0, 0),
        Row(11, 11000, 0, 0), Row(11, 11002, 2, 20), Row(11, 11001, 1, 10),
        Row(12, 12002, 2, 10), Row(12, 12001, 1, 5),
        Row(13, 13001, 1, 30),
    ]);

    [Fact]
    public void Config_sorts_tiers_by_lvl_then_id_ignores_other_types_and_rejects_bad_rows()
    {
        var config = StandardConfig();
        Assert.True(config.Available);
        Assert.Null(config.Error);
        Assert.Equal([14], config.OtherTypes);
        Assert.Equal([11, 12, 13], config.Series.Select(static series => series.Type));
        var type11 = Assert.Single(config.Series, static series => series.Type == 11);
        Assert.Equal([11000L, 11001L, 11002L], type11.Tiers.Select(static tier => tier.Id));
        Assert.Equal([10d, 20d], type11.Tiers.Where(static tier => tier.Lvl > 0).Select(static tier => tier.Exp));

        Assert.Equal("config-table-missing", CollectionStaticConfigReader.Load(null).Error);
        foreach (var rows in new List<JsonObject>[]
        {
            [Row(11, 11001, 1, -1)],
            [Row(11, 11001, 1, double.NaN)],
            [Row(11, 11001, 1, 10), Row(11, 11001, 2, 20)],
            [Row(14, 14001, 1, 10)],
            [new JsonObject { ["type"] = 11, ["id"] = 11001, ["lvl"] = 1 }],
            [new JsonObject { ["type"] = "11", ["id"] = 11001, ["lvl"] = 1, ["exp"] = 10 }],
            [new JsonObject { ["type"] = 11, ["id"] = 11001, ["lvl"] = 1, ["exp"] = "10" }],
        })
        {
            Assert.False(CollectionStaticConfigReader.Create(rows).Available);
        }
    }

    [Fact]
    public void Scan_marks_only_exp_positive_reached_and_unclaimed_tiers_using_strict_roots()
    {
        var config = StandardConfig();
        var sync = Sync(Entry(20, 11001), Entry(5), Entry(29));
        var scan = CollectionScanPlanner.Scan(sync, config);

        Assert.True(scan.ScanOnly);
        Assert.False(scan.RequestAttempted);
        Assert.Equal("scan-observed", scan.Phase);
        Assert.True(scan.ConfigAvailable);
        Assert.True(scan.LedgerKnown);
        Assert.Equal([11, 12], scan.ClaimableTypes);
        Assert.Equal(2, scan.ClaimableTypeCount);
        Assert.Equal(2, scan.ClaimableTierCount);
        var type11 = scan.Types.Single(static item => item.Type == 11);
        Assert.Equal([11002L], type11.ClaimableTierIds);
        Assert.Equal([11001L], type11.ClaimedTierIds);
        Assert.Equal(20d, type11.Exp);
        Assert.Equal([12001L], scan.Types.Single(static item => item.Type == 12).ClaimableTierIds);
        Assert.Empty(scan.Types.Single(static item => item.Type == 13).ClaimableTierIds);
        Assert.Equal([14L], scan.OtherTypes);
    }

    [Fact]
    public void Config_and_ledger_accept_equivalent_long_or_double_integral_json_backing()
    {
        var rows = new List<JsonObject>
        {
            new() { ["id"] = -1 },
            new() { ["type"] = JsonValue.Create(11d), ["id"] = JsonValue.Create(11001d), ["lvl"] = JsonValue.Create(1d), ["exp"] = JsonValue.Create(10L) },
            Row(12, 12001, 1, 5), Row(13, 13001, 1, 30),
        };
        var config = CollectionStaticConfigReader.Create(rows);
        Assert.True(config.Available);
        Assert.Equal(11001L, config.FindSeries(11)!.Tiers[0].Id);
        var sync = new JsonObject
        {
            ["collectRwdTot"] = new JsonObject
            {
                ["rwdMap"] = new JsonObject
                {
                    ["11"] = new JsonObject { ["exp"] = JsonValue.Create(10L), ["recvIds"] = new JsonArray(JsonValue.Create(11001d)) },
                    ["12"] = new JsonObject { ["exp"] = JsonValue.Create(5), ["recvIds"] = new JsonArray() },
                    ["13"] = new JsonObject { ["exp"] = 30.0, ["recvIds"] = new JsonArray() },
                },
            },
        };
        var scan = CollectionScanPlanner.Scan(sync, config);
        Assert.True(scan.LedgerKnown);
        Assert.Equal([12001L], scan.Types.Single(static item => item.Type == 12).ClaimableTierIds);
        Assert.Empty(scan.Types.Single(static item => item.Type == 11).ClaimableTierIds);
    }

    [Fact]
    public void Scan_accepts_dollar_fallback_and_identical_aliases_but_rejects_bare_or_conflicting_maps()
    {
        var config = StandardConfig();
        var map = Map(Entry(20), Entry(5), Entry(30));
        Assert.True(CollectionScanPlanner.Scan(Sync(map, alias: true), config).LedgerKnown);

        var both = new JsonObject
        {
            ["collectRwdTot"] = new JsonObject { ["rwdMap"] = map.DeepClone() },
            ["$collectRwdTot"] = new JsonObject { ["rwdMap"] = map.DeepClone() },
        };
        Assert.True(CollectionScanPlanner.Scan(both, config).LedgerKnown);
        ((JsonObject)both["$collectRwdTot"]!)["rwdMap"] = new JsonObject();
        Assert.False(CollectionScanPlanner.Scan(both, config).LedgerKnown);
        Assert.Equal("collection-ledger-roots-conflict", CollectionScanPlanner.Scan(both, config).Reasons[0]);

        var bare = new JsonObject { ["rwdMap"] = map.DeepClone() };
        var bareScan = CollectionScanPlanner.Scan(bare, config);
        Assert.False(bareScan.LedgerKnown);
        Assert.Equal("collection-ledger-unknown", bareScan.Reasons[0]);
        Assert.Empty(bareScan.ClaimableTypes);
    }

    [Fact]
    public void Scan_ledger_unknown_if_any_supported_type_entry_or_reward_list_is_malformed()
    {
        var config = StandardConfig();
        var missing = Sync(Map(Entry(20), Entry(5), null));
        Assert.False(CollectionScanPlanner.Scan(missing, config).LedgerKnown);
        Assert.Empty(CollectionScanPlanner.Scan(missing, config).ClaimableTypes);

        var invalidEntries = new JsonNode?[]
        {
            new JsonObject { ["exp"] = 20, ["recvIds"] = "11001" },
            new JsonObject { ["exp"] = "20", ["recvIds"] = new JsonArray() },
            new JsonObject { ["exp"] = -1, ["recvIds"] = new JsonArray() },
            new JsonObject { ["exp"] = double.NaN, ["recvIds"] = new JsonArray() },
            new JsonObject { ["exp"] = 20, ["recvIds"] = new JsonArray(JsonValue.Create("11001")) },
            new JsonObject { ["exp"] = 20, ["recvIds"] = new JsonArray(JsonValue.Create(11001.5)) },
            new JsonObject { ["exp"] = 20, ["recvIds"] = new JsonArray(JsonValue.Create(11001), JsonValue.Create(11001)) },
            new JsonObject { ["exp"] = 20 },
        };
        foreach (var invalid in invalidEntries)
        {
            var scan = CollectionScanPlanner.Scan(Sync(invalid, Entry(5), Entry(30)), config);
            Assert.False(scan.LedgerKnown);
            Assert.Equal("scan-blocked", scan.Phase);
            Assert.Empty(scan.ClaimableTypes);
        }
    }

    [Fact]
    public void Planner_is_disabled_by_default_and_blocks_on_missing_config_or_unknown_ledger()
    {
        var config = StandardConfig();
        var sync = Sync(Entry(25), Entry(10), Entry(30));
        foreach (var policy in new CollectionClaimPolicy?[] { null, CollectionClaimPolicy.Disabled, new(false) })
        {
            var decision = CollectionClaimPlanner.Plan(sync, config, policy);
            Assert.Equal("disabled", decision.Phase);
            Assert.False(decision.CanDispatchSingleClaim);
            Assert.Empty(decision.Requests);
            Assert.Null(decision.SelectedType);
        }

        var blocked = CollectionClaimPlanner.Plan(sync, CollectionStaticConfig.Empty("config-row-invalid"), new(true));
        Assert.Equal("preflight-blocked", blocked.Phase);
        Assert.Equal("config-row-invalid", Assert.Single(blocked.Reasons));
        Assert.False(blocked.CanDispatchSingleClaim);

        var unknownLedger = CollectionClaimPlanner.Plan(new JsonObject(), config, new(true));
        Assert.Equal("preflight-blocked", unknownLedger.Phase);
        Assert.Empty(unknownLedger.Requests);

        var noEligible = CollectionClaimPlanner.Plan(Sync(Entry(9), Entry(4), Entry(29)), config, new(true));
        Assert.Equal("no-eligible", noEligible.Phase);
        Assert.False(noEligible.CanDispatchSingleClaim);
    }

    [Fact]
    public void Enabled_planner_selects_one_type_in_order_and_keeps_all_reachable_tiers_as_evidence_only()
    {
        var config = StandardConfig();
        var decision = CollectionClaimPlanner.Plan(Sync(Entry(25), Entry(10), Entry(30)), config, new(true));

        Assert.True(decision.CanDispatchSingleClaim);
        Assert.Equal("eligible", decision.Phase);
        Assert.Equal(3, decision.CandidateTypeCount);
        Assert.Equal(5, decision.CandidateTierCount);
        Assert.Equal(11, decision.SelectedType);
        Assert.Equal([11001L, 11002L], decision.SelectedTierIds);
        var request = Assert.Single(decision.Requests);
        Assert.Equal(11, request.Type);
        Assert.Equal(25d, request.CurrentExp);
        Assert.Equal([11001L, 11002L], request.CandidateTierIds);
        Assert.Empty(request.BeforeRecvIds);
        Assert.Equal(1, CollectionClaimPlanner.MaxRequestsPerPlanningCall);

        var afterType11 = CollectionClaimPlanner.Plan(Sync(Entry(25, 11001, 11002), Entry(10), Entry(30)), config, new(true));
        Assert.Equal(12, afterType11.SelectedType);
        Assert.Equal([12001L, 12002L], afterType11.SelectedTierIds);
        Assert.Single(afterType11.Requests);
    }

    [Fact]
    public void Response_evidence_confirms_only_new_expected_ids_without_removing_prior_ids()
    {
        var before = new long[] { 11001 };
        var expected = new long[] { 11002 };
        var confirmed = CollectionClaimPlanner.SummarizeResponse(null, Sync(Entry(20, 11001, 11002), Entry(5), Entry(30)), 11, expected, before);
        Assert.True(confirmed.LedgerKnown);
        Assert.False(confirmed.Rejected);
        Assert.True(confirmed.Confirmed);
        Assert.Equal([11002L], confirmed.AddedTierIds);
        Assert.Equal([11001L, 11002L], confirmed.AfterRecvIds);

        var unchanged = CollectionClaimPlanner.SummarizeResponse(null, Sync(Entry(20, 11001), Entry(5), Entry(30)), 11, expected, before);
        Assert.True(unchanged.LedgerKnown);
        Assert.False(unchanged.Confirmed);
        Assert.Empty(unchanged.AddedTierIds);

        var removedPrior = CollectionClaimPlanner.SummarizeResponse(null, Sync(Entry(20, 11002), Entry(5), Entry(30)), 11, expected, before);
        Assert.False(removedPrior.Confirmed);
        Assert.Equal([11002L], removedPrior.AddedTierIds);

        var unrelated = CollectionClaimPlanner.SummarizeResponse(null, Sync(Entry(20, 11001, 99999), Entry(5), Entry(30)), 11, expected, before);
        Assert.False(unrelated.Confirmed);
        Assert.Empty(unrelated.AddedTierIds);

        var expOnly = CollectionClaimPlanner.SummarizeResponse(null, Sync(Entry(99, 11001), Entry(5), Entry(30)), 11, expected, before);
        Assert.False(expOnly.Confirmed);
    }

    [Fact]
    public void Response_evidence_never_confirms_business_error_or_malformed_or_unsupported_answers()
    {
        var sync = Sync(Entry(20, 11001, 11002), Entry(5), Entry(30));
        var rejected = CollectionClaimPlanner.SummarizeResponse("busy", sync, 11, [11002], [11001]);
        Assert.True(rejected.Rejected);
        Assert.False(rejected.LedgerKnown);
        Assert.False(rejected.Confirmed);
        Assert.Null(rejected.AfterRecvIds);

        var unsupported = CollectionClaimPlanner.SummarizeResponse(null, sync, 14, [14001], []);
        Assert.False(unsupported.LedgerKnown);
        Assert.False(unsupported.Confirmed);

        foreach (var bad in new JsonNode?[] { null, new JsonObject(), Sync(new JsonObject { ["exp"] = 20, ["recvIds"] = "11002" }, Entry(5), Entry(30)) })
        {
            var evidence = CollectionClaimPlanner.SummarizeResponse(null, bad, 11, [11002], [11001]);
            Assert.False(evidence.LedgerKnown);
            Assert.False(evidence.Confirmed);
        }
    }
}
