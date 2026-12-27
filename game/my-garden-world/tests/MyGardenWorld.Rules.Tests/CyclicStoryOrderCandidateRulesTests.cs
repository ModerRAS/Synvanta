using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicStoryOrderCandidateRulesTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly CyclicStoryOrderPolicy Highest = new(true, true);
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryOrderDecision Decide(CyclicStoryOrderPolicy? policy = null, CyclicStoryOrderReadModel? model = null) => policy is null && model is null ? CyclicStoryOrderCandidateRules.Evaluate(On, Model(O(0))) : CyclicStoryOrderCandidateRules.Evaluate(policy ?? On, model ?? Model(O(0)));
    private static void AssertNone(CyclicStoryOrderDecision d, string reason) { Assert.Empty(d.Candidates); Assert.Equal(reason, d.Reason); }

    [Fact]
    public void Default_off_independent_high_mode_and_activity_phase_time_session_resource_batch_gates_return_no_candidates()
    {
        Assert.False(new CyclicStoryOrderPolicy().SubmitEnabled); Assert.False(new CyclicStoryOrderPolicy().OnlyHighestExperience); Assert.Equal(4003L, CyclicStoryOrderCandidateRules.ActivityType); Assert.Equal(2, CyclicStoryOrderCandidateRules.ActivePhase); Assert.Equal(3, CyclicStoryOrderCandidateRules.MaxCandidatesPerCycle);
        AssertNone(CyclicStoryOrderCandidateRules.Evaluate(null, Model(O(0))), "cyclic-story-policy-missing");
        AssertNone(CyclicStoryOrderCandidateRules.Evaluate(new(false, true), Model(O(0))), "cyclic-story-submit-disabled");
        AssertNone(CyclicStoryOrderCandidateRules.Evaluate(new(true, true), null), "cyclic-story-model-missing");
        var valid = Model(O(0));
        AssertNone(Decide(model: valid with { ActivityExists = false }), "cyclic-story-activity-missing");
        foreach (var type in new long[] { 0, 4002, 4004 }) AssertNone(Decide(model: valid with { ActivityType = type }), "cyclic-story-activity-type-invalid");
        foreach (var phase in new[] { 0, 1, 3, 4, 99 }) AssertNone(Decide(model: valid with { Phase = phase }), "cyclic-story-phase-not-active");
        AssertNone(Decide(model: valid with { ServerTimeTrusted = false }), "cyclic-story-time-untrusted");
        AssertNone(Decide(model: valid with { SessionAndGuardAllows = false }), "cyclic-story-session-or-guard-blocks");
        AssertNone(Decide(model: valid with { MaterialAndResourceGuardAllows = false }), "cyclic-story-resource-guard-blocks");
        foreach (var batch in new long?[] { null, 0, -1 }) AssertNone(Decide(model: valid with { BatchId = batch }), "cyclic-story-batch-invalid");
        Assert.True(Decide(model: valid with { BatchId = long.MaxValue }).Candidates.Length == 1);
    }

    [Fact]
    public void Unknown_or_exhausted_experience_quota_blocks_and_normal_mode_caps_by_min_of_three_and_positive_allowance_in_original_order()
    {
        var valid = Model(O(0), O(1), O(2), O(3));
        foreach (var (used, max) in new (long?, long?)[] { (null, 5), (1, null), (-1, 5), (1, -1), (6, 5) }) AssertNone(Decide(model: valid with { ExpOrderNum = used, ExpOrderMax = max }), "cyclic-story-experience-quota-unknown");
        AssertNone(Decide(model: valid with { ExpOrderNum = 5, ExpOrderMax = 5 }), "cyclic-story-experience-quota-exhausted");
        var five = Model(O(9), O(4), O(7), O(1));
        var cap3 = Decide(model: five with { ExpOrderNum = 0, ExpOrderMax = 10 }); Assert.Equal("cyclic-story-candidates-further-checks", cap3.Reason); Assert.Equal(new long[] { 9, 4, 7 }, cap3.Candidates.Select(c => c.OrderIdx)); Assert.Equal(new long?[] { 10, 10, 10 }, cap3.Candidates.Select(c => c.EstimatedExperience));
        foreach (var remaining in new long[] { 1, 2, 3 }) { var d = Decide(model: five with { ExpOrderNum = 0, ExpOrderMax = remaining }); Assert.Equal(remaining, d.Candidates.Length); Assert.Equal(new long[] { 9, 4, 7 }.Take((int)remaining), d.Candidates.Select(c => c.OrderIdx)); }
        var over3 = Decide(model: five with { ExpOrderNum = 1, ExpOrderMax = 100 }); Assert.Equal(3, over3.Candidates.Length);
        var filtered = Decide(model: Model(O(0, ready: CyclicStoryFact.Unknown), O(1, attempted: true), O(2, ready: CyclicStoryFact.No, remaining: 5000, exp: 999, cooling: CyclicStoryFact.Unknown), O(3, cooling: CyclicStoryFact.Yes, remaining: 999, exp: null, attempted: false), O(4, exp: null)));
        Assert.Equal("cyclic-story-candidates-further-checks", filtered.Reason); Assert.Equal(new long[] { 3, 4 }, filtered.Candidates.Select(c => c.OrderIdx)); Assert.Null(filtered.Candidates[1].EstimatedExperience);
        AssertNone(Decide(model: Model(O(0, ready: CyclicStoryFact.No), O(1, attempted: true))), "cyclic-story-no-eligible-order");
        AssertNone(Decide(model: Model()), "cyclic-story-no-eligible-order");
    }

    [Fact]
    public void Highest_mode_requires_ready_not_cooling_zero_remaining_known_experience_and_sorts_experience_descending_then_idx_ascending()
    {
        var orders = new[]
        {
            O(30, exp: 100), O(2, cooling: CyclicStoryFact.Unknown, remaining: 0, exp: 999), O(8, remaining: 1, exp: 500),
            O(1, exp: null), O(5, attempted: true, exp: 900), O(4, ready: CyclicStoryFact.No, exp: 900),
            O(6, remaining: null, exp: 500), O(7, cooling: CyclicStoryFact.Yes, remaining: 0, exp: 500),
            O(9, exp: 100), O(3, exp: 80),
        };
        var d = Decide(Highest, Model(orders)); Assert.Equal("cyclic-story-highest-experience-candidate-further-checks", d.Reason); Assert.Single(d.Candidates); Assert.Equal(9, d.Candidates[0].OrderIdx); Assert.Equal(100, d.Candidates[0].EstimatedExperience);
        var none = Decide(Highest, Model(O(0, cooling: CyclicStoryFact.Unknown, exp: 100), O(1, remaining: null, exp: 100), O(2, cooling: CyclicStoryFact.Unknown, remaining: 0, exp: 100), O(3, exp: null), O(4, remaining: 5, exp: 100), O(5, ready: CyclicStoryFact.Unknown, exp: 100), O(6, attempted: true, exp: 100)));
        AssertNone(none, "cyclic-story-no-highest-experience-eligible-order");
        var zero = Decide(Highest, Model(O(4, exp: 0), O(2, exp: 0))); Assert.Equal("cyclic-story-highest-experience-candidate-further-checks", zero.Reason); Assert.Equal(2, Assert.Single(zero.Candidates).OrderIdx); Assert.Equal(0, zero.Candidates[0].EstimatedExperience);
        var lowAllowance = Decide(Highest, Model(O(1, exp: 50), O(2, exp: 20)) with { ExpOrderNum = 4, ExpOrderMax = 5 }); Assert.Equal(1, Assert.Single(lowAllowance.Candidates).OrderIdx); Assert.Equal(50, lowAllowance.Candidates[0].EstimatedExperience);
    }

    [Fact]
    public void Duplicate_or_malformed_order_models_including_impossible_cooldown_or_negative_values_yield_zero_candidates()
    {
        foreach (var orders in new[] { new[] { O(1), O(1) }, new[] { O(-1) }, new[] { O(0, ready: (CyclicStoryFact)9) }, new[] { O(0, cooling: (CyclicStoryFact)9) }, new[] { O(0, remaining: -1) }, new[] { O(0, exp: -1) } }) AssertNone(Decide(model: Model(orders)), "cyclic-story-order-model-invalid");
        AssertNone(Decide(model: Model(O(0)) with { Orders = default }), "cyclic-story-order-model-invalid");
        var withNull = new CyclicStoryOrderReadModel(true, 4003, 2, 99, true, true, true, 1, 5, new CyclicStoryOrderSnapshot[] { null! }.ToImmutableArray()); AssertNone(Decide(model: withNull), "cyclic-story-order-model-invalid");
        var good = Decide(); Assert.Equal("cyclic-story-candidates-further-checks", good.Reason); Assert.Single(good.Candidates); Assert.Equal(0, good.Candidates[0].OrderIdx); Assert.Equal(10, good.Candidates[0].EstimatedExperience);
        AssertNone(Decide(Highest, Model(O(0), O(1), O(2), O(3)) with { ExpOrderNum = 3, ExpOrderMax = 3 }), "cyclic-story-experience-quota-exhausted");
        Assert.True(Decide(Highest, Model(O(0, exp: 1), O(long.MaxValue, exp: 2))).Candidates.Single().OrderIdx == long.MaxValue);
    }
}