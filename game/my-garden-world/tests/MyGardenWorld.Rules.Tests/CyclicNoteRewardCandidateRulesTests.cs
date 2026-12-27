using System.Collections.Immutable;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardCandidateRulesTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes, CyclicNoteFact claimed = CyclicNoteFact.No) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel GreenSlots() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33, ready: CyclicNoteFact.No));
    private static CyclicNoteRewardDecision Decide(CyclicNoteRewardPolicy? policy = null, CyclicNoteRewardReadModel? model = null) => policy is null && model is null ? CyclicNoteRewardCandidateRules.Evaluate(On, GreenSlots()) : CyclicNoteRewardCandidateRules.Evaluate(policy ?? On, model ?? GreenSlots());
    private static void AssertNo(CyclicNoteRewardDecision d, string reason) { Assert.False(d.Eligible); Assert.Equal(reason, d.Reason); Assert.Empty(d.Candidates); }

    [Fact]
    public void Reward_claim_policy_defaults_off_is_independent_from_story_and_all_activity_snapshot_gates_fail_closed()
    {
        Assert.False(new CyclicNoteRewardPolicy().RewardClaimEnabled); Assert.Equal(4002L, CyclicNoteRewardCandidateRules.ActivityType); Assert.Equal(1107L, CyclicNoteRewardCandidateRules.ScoreItemId); Assert.Equal(2, CyclicNoteRewardCandidateRules.ActivePhase); Assert.Equal(3, CyclicNoteRewardCandidateRules.MaxTaskSlots);
        AssertNo(CyclicNoteRewardCandidateRules.Evaluate(new(false), GreenSlots()), "cyclic-note-reward-disabled"); AssertNo(CyclicNoteRewardCandidateRules.Evaluate(null, GreenSlots()), "cyclic-note-reward-policy-missing");
        var storyOnly = new CyclicStoryOrderPolicy(true, true); Assert.True(storyOnly.SubmitEnabled); Assert.False(new CyclicNoteRewardPolicy().RewardClaimEnabled); AssertNo(CyclicNoteRewardCandidateRules.Evaluate(new(false), GreenSlots()), "cyclic-note-reward-disabled");
        AssertNo(CyclicNoteRewardCandidateRules.Evaluate(On, null), "cyclic-note-reward-model-missing"); var valid = GreenSlots();
        AssertNo(Decide(model: valid with { ActivityExists = false }), "cyclic-note-activity-missing");
        foreach (var type in new long[] { 0, 4003, 4004 }) AssertNo(Decide(model: valid with { ActivityType = type }), "cyclic-note-activity-type-invalid");
        foreach (var phase in new[] { 0, 1, 3, 4, 99 }) AssertNo(Decide(model: valid with { Phase = phase }), "cyclic-note-phase-not-active");
        foreach (var batch in new long?[] { null, 0, -1 }) AssertNo(Decide(model: valid with { BatchId = batch }), "cyclic-note-batch-invalid");
        AssertNo(Decide(model: valid with { ServerTimeTrusted = false }), "cyclic-note-time-untrusted"); AssertNo(Decide(model: valid with { SessionAndGuardAllows = false }), "cyclic-note-session-or-guard-blocks"); AssertNo(Decide(model: valid with { AuthoritativeSnapshotConfirmed = false }), "cyclic-note-snapshot-not-authoritative");
        AssertNo(Decide(model: valid with { NoNaturalProgressionOrOtherWritesConfirmed = false }), "cyclic-note-natural-or-other-effects-not-excluded"); AssertNo(Decide(model: valid with { RecvMapReadable = false }), "cyclic-note-recv-map-unreadable");
        var ok = Decide(); Assert.True(ok.Eligible); Assert.Equal("cyclic-note-reward-further-checks-candidates", ok.Reason); Assert.Equal(11, Assert.Single(ok.Candidates).TaskId);
    }

    [Fact]
    public void Exactly_three_positive_unique_slots_with_valid_facts_are_required_before_any_candidate_is_returned()
    {
        foreach (var slots in new[] { Array.Empty<CyclicNoteTaskSlot>(), new[] { S(1), S(2) }, new[] { S(1), S(2), S(3), S(4) } }) AssertNo(Decide(model: Model(slots)), "cyclic-note-task-slot-shape-invalid");
        AssertNo(Decide(model: Model(S(1), S(2), S(3)) with { Slots = default }), "cyclic-note-task-slot-shape-invalid");
        AssertNo(Decide(model: Model(S(1), S(2), S(2))), "cyclic-note-task-slot-model-invalid"); AssertNo(Decide(model: Model(S(0), S(2), S(3))), "cyclic-note-task-slot-model-invalid"); AssertNo(Decide(model: Model(S(1), S(-2), S(3))), "cyclic-note-task-slot-model-invalid");
        AssertNo(Decide(model: Model(S(1), null!, S(3))), "cyclic-note-task-slot-model-invalid"); AssertNo(Decide(model: Model(S(1), S(2, done: (CyclicNoteFact)9), S(3))), "cyclic-note-task-slot-model-invalid"); AssertNo(Decide(model: Model(S(1), S(2, ready: (CyclicNoteFact)9), S(3))), "cyclic-note-task-slot-model-invalid"); AssertNo(Decide(model: Model(S(1), S(2, claimed: (CyclicNoteFact)9), S(3))), "cyclic-note-task-slot-model-invalid");
        AssertNo(Decide(model: Model(S(1, done: CyclicNoteFact.No), S(2, ready: CyclicNoteFact.No), S(3, claimed: CyclicNoteFact.Yes))), "cyclic-note-no-claimable-task"); AssertNo(Decide(model: Model(S(1, done: CyclicNoteFact.Unknown), S(2, ready: CyclicNoteFact.Unknown), S(3, claimed: CyclicNoteFact.Unknown))), "cyclic-note-no-claimable-task");
        Assert.True(Decide(model: Model(S(long.MaxValue), S(1, done: CyclicNoteFact.No), S(2, done: CyclicNoteFact.No))).Candidates.Single().TaskId == long.MaxValue);
    }

    [Fact]
    public void Only_completed_recvmap_claimable_and_not_already_claimed_slots_become_candidates_in_original_slot_order_without_enter_calls()
    {
        var model = Model(S(30, done: CyclicNoteFact.No), S(10, ready: CyclicNoteFact.Unknown), S(20));
        var one = Decide(model: model); Assert.True(one.Eligible); Assert.Equal(new long[] { 20 }, one.Candidates.Select(c => c.TaskId));
        var all = Model(S(30), S(10), S(20)); var ordered = Decide(model: all); Assert.Equal("cyclic-note-reward-further-checks-candidates", ordered.Reason); Assert.Equal(new long[] { 30, 10, 20 }, ordered.Candidates.Select(c => c.TaskId));
        var mix = Model(S(1, claimed: CyclicNoteFact.Unknown), S(2, ready: CyclicNoteFact.No), S(1)); AssertNo(Decide(model: mix), "cyclic-note-task-slot-model-invalid");
        var none = Model(S(1, done: CyclicNoteFact.No), S(2, done: CyclicNoteFact.Unknown), S(3, claimed: CyclicNoteFact.Yes)); AssertNo(Decide(model: none), "cyclic-note-no-claimable-task");
        var only = Model(S(1, claimed: CyclicNoteFact.Yes), S(2, ready: CyclicNoteFact.Yes, done: CyclicNoteFact.Yes), S(3, done: CyclicNoteFact.No)); var result = Decide(model: only); Assert.Equal(new long[] { 2 }, result.Candidates.Select(c => c.TaskId)); Assert.NotEqual(new long[] { 1, 2, 3 }, result.Candidates.Select(c => c.TaskId));
    }

    [Fact]
    public void Natural_completion_is_not_a_policy_capability_and_unsafe_claim_facts_cannot_be_bypassed_by_story_flags_or_callers_guessing()
    {
        Assert.Single(typeof(CyclicNoteRewardPolicy).GetProperties());
        Assert.DoesNotContain(typeof(CyclicNoteRewardPolicy).GetProperties(), p => p.Name.Contains("Natural", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(CyclicNoteRewardPolicy).GetProperties(), p => p.Name.Contains("Complete", StringComparison.OrdinalIgnoreCase));
        var model = GreenSlots(); var denied = Decide(model: model with { NoNaturalProgressionOrOtherWritesConfirmed = false }); AssertNo(denied, "cyclic-note-natural-or-other-effects-not-excluded");
        var story = new CyclicStoryOrderPolicy(true, false); Assert.True(story.SubmitEnabled); Assert.False(story.OnlyHighestExperience); var noteDefault = new CyclicNoteRewardPolicy(); Assert.False(noteDefault.RewardClaimEnabled);
        AssertNo(CyclicNoteRewardCandidateRules.Evaluate(noteDefault, model), "cyclic-note-reward-disabled");
        var candidate = Decide(model: Model(S(7), S(8, ready: CyclicNoteFact.No), S(9, claimed: CyclicNoteFact.Yes))); Assert.True(candidate.Eligible); Assert.Equal(7, Assert.Single(candidate.Candidates).TaskId);
        Assert.Equal(4003L, CyclicStoryOrderCandidateRules.ActivityType); Assert.NotEqual(CyclicStoryOrderCandidateRules.ActivityType, CyclicNoteRewardCandidateRules.ActivityType);
        Assert.False(Decide(policy: new(false), model: model).Eligible); Assert.Empty(Decide(policy: new(false), model: model).Candidates);
    }
}