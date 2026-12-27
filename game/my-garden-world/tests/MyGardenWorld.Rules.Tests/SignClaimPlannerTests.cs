using System.Reflection;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Rules.Tests;

public sealed class SignClaimPlannerTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);
    private static readonly DateOnly Yesterday = new(2026, 12, 26);
    private static readonly DateOnly Tomorrow = new(2026, 12, 28);
    private static readonly SignClaimSettings DailyOnly = new(EnableDailySign: true, EnableGradeRewards: false);
    private static readonly SignClaimSettings DailyAndGrades = new(EnableDailySign: true, EnableGradeRewards: true);
    private static readonly SignConfig FourTiers = new([7, 14, 21, 28]);

    [Fact]
    public void Disabled_settings_plan_no_commands_even_when_everything_is_ready()
    {
        var plan = SignClaimPlanner.Plan(Ledger(28, 0, null, new HashSet<int>()), FourTiers, SignClaimSettings.Disabled, Today, NoSignTime, 5);

        Assert.Empty(plan.Commands);
        Assert.Contains(SignBlockReason.Disabled, plan.Reasons);
    }

    [Fact]
    public void Missing_settings_plan_no_commands()
    {
        var plan = SignClaimPlanner.Plan(Ledger(28, 0, null, new HashSet<int>()), FourTiers, null, Today, NoSignTime);

        Assert.Empty(plan.Commands);
        Assert.Equal([SignBlockReason.Disabled], plan.Reasons);
    }

    [Fact]
    public void Enabling_grade_rewards_alone_does_not_allow_any_claim()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(28, 0, null, new HashSet<int>()),
            FourTiers,
            new SignClaimSettings(EnableDailySign: false, EnableGradeRewards: true),
            Today,
            NoSignTime);

        Assert.Empty(plan.Commands);
        Assert.Equal([SignBlockReason.Disabled], plan.Reasons);
    }

    [Fact]
    public void Unsigned_ledger_plans_daily_first_then_reached_unclaimed_grades()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(14, 0, null, new HashSet<int> { 0 }),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime);

        Assert.Collection(
            plan.Commands,
            command => Assert.Equal(SignActionKind.DailySign, command.Kind),
            command =>
            {
                Assert.Equal(SignActionKind.GradeReward, command.Kind);
                Assert.Equal(1, command.GradeIndex);
            });
        Assert.Empty(plan.Reasons);
    }

    [Fact]
    public void Already_signed_today_still_allows_reached_unclaimed_grades()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(7, 0, 1_000, new HashSet<int>()),
            FourTiers,
            DailyAndGrades,
            Today,
            _ => Today);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.GradeReward, command.Kind);
        Assert.Equal(0, command.GradeIndex);
        Assert.Contains(SignBlockReason.DailyAlreadySigned, plan.Reasons);
    }

    [Fact]
    public void Already_signed_today_with_no_due_grade_plans_nothing()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(1, 0, 1_000, new HashSet<int>()),
            FourTiers,
            DailyAndGrades,
            Today,
            _ => Today);

        Assert.Empty(plan.Commands);
        Assert.Contains(SignBlockReason.DailyAlreadySigned, plan.Reasons);
    }

    [Fact]
    public void Last_sign_yesterday_allows_today_sign()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(3, 0, 1_000, new HashSet<int>()),
            FourTiers,
            DailyOnly,
            Today,
            _ => Yesterday);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.DailySign, command.Kind);
        Assert.Contains(SignBlockReason.GradeRewardsDisabled, plan.Reasons);
    }

    [Fact]
    public void Unknown_grade_record_blocks_only_grades_and_not_daily()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(28, 0, null, null),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.DailySign, command.Kind);
        Assert.Contains(SignBlockReason.GradeRecordUnknown, plan.Reasons);
    }

    [Fact]
    public void Out_of_range_claimed_grade_index_makes_grade_record_invalid()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(28, 0, null, new HashSet<int> { 4 }),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.DailySign, command.Kind);
        Assert.Contains(SignBlockReason.InvalidGradeRecord, plan.Reasons);
    }

    [Fact]
    public void Unreached_grades_are_not_planned_and_claimed_grades_are_not_repeated()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(7, 2, null, new HashSet<int> { 0 }),
            new SignConfig([7, 8, 10]),
            DailyAndGrades,
            Today,
            NoSignTime);

        Assert.Collection(
            plan.Commands,
            command => Assert.Equal(SignActionKind.DailySign, command.Kind),
            command =>
            {
                Assert.Equal(SignActionKind.GradeReward, command.Kind);
                Assert.Equal(1, command.GradeIndex);
            });
    }

    [Fact]
    public void Already_claimed_reached_grades_produce_no_duplicate()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(28, 0, null, new HashSet<int> { 0, 1 }),
            new SignConfig([7, 14]),
            DailyAndGrades,
            Today,
            NoSignTime);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.DailySign, command.Kind);
    }

    [Theory]
    [MemberData(nameof(MissingOrInvalidInputs))]
    public void Missing_or_invalid_ledger_config_and_time_plan_nothing(
        SignLedgerSnapshot? ledger,
        SignConfig? config,
        DateOnly? today,
        Func<long, DateOnly?>? resolve,
        SignBlockReason expectedReason)
    {
        var plan = SignClaimPlanner.Plan(ledger, config, DailyAndGrades, today, resolve);

        Assert.Empty(plan.Commands);
        Assert.Contains(expectedReason, plan.Reasons);
    }

    public static TheoryData<SignLedgerSnapshot?, SignConfig?, DateOnly?, Func<long, DateOnly?>?, SignBlockReason> MissingOrInvalidInputs() => new()
    {
        { null, FourTiers, Today, NoSignTime, SignBlockReason.LedgerMissing },
        { Ledger(28, 0, null, new HashSet<int>()), null, Today, NoSignTime, SignBlockReason.ConfigMissing },
        { Ledger(28, 0, null, new HashSet<int>()), new SignConfig([]), Today, NoSignTime, SignBlockReason.InvalidConfig },
        { Ledger(28, 0, null, new HashSet<int>()), new SignConfig([7, 7]), Today, NoSignTime, SignBlockReason.InvalidConfig },
        { Ledger(28, 0, null, new HashSet<int>()), new SignConfig([14, 7]), Today, NoSignTime, SignBlockReason.InvalidConfig },
        { Ledger(28, 0, null, new HashSet<int>()), new SignConfig([0, 7]), Today, NoSignTime, SignBlockReason.InvalidConfig },
        { Ledger(28, 0, null, new HashSet<int>()), FourTiers, null, NoSignTime, SignBlockReason.BusinessDayUnresolved },
        { Ledger(28, 0, 1_000, new HashSet<int>()), FourTiers, Today, null, SignBlockReason.LastSignDayUnresolved },
        { Ledger(28, 0, 1_000, new HashSet<int>()), FourTiers, Today, _ => Tomorrow, SignBlockReason.LastSignInFuture },
        { Ledger(-1, 0, null, new HashSet<int>()), FourTiers, Today, NoSignTime, SignBlockReason.InvalidLedger },
        { Ledger(0, -1, null, new HashSet<int>()), FourTiers, Today, NoSignTime, SignBlockReason.InvalidLedger },
        { Ledger(0, 0, -1, new HashSet<int>()), FourTiers, Today, NoSignTime, SignBlockReason.InvalidLedger },
    };

    [Fact]
    public void Unknown_last_sign_time_blocks_all_writes()
    {
        var plan = SignClaimPlanner.Plan(
            new SignLedgerSnapshot(28, 0, null, new HashSet<int>()),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime);

        Assert.Empty(plan.Commands);
        Assert.Contains(SignBlockReason.LastSignTimeUnknown, plan.Reasons);
    }

    [Fact]
    public void Default_round_budget_is_five_and_daily_keeps_priority()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(10, 0, null, new HashSet<int>()),
            new SignConfig([1, 2, 3, 4, 5, 6]),
            DailyAndGrades,
            Today,
            NoSignTime);

        Assert.Equal(5, plan.Commands.Count);
        Assert.Equal(SignActionKind.DailySign, plan.Commands[0].Kind);
        Assert.Equal([0, 1, 2, 3], plan.Commands.Skip(1).Select(command => command.GradeIndex!.Value));
        Assert.Contains(SignBlockReason.BudgetExhausted, plan.Reasons);
    }

    [Fact]
    public void Configured_round_limit_shorter_than_daily_keeps_only_daily()
    {
        var plan = SignClaimPlanner.Plan(
            Ledger(28, 0, null, new HashSet<int>()),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime,
            maxActionsPerRound: 1);

        var command = Assert.Single(plan.Commands);
        Assert.Equal(SignActionKind.DailySign, command.Kind);
        Assert.Contains(SignBlockReason.BudgetExhausted, plan.Reasons);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_round_limit_is_rejected(int maxActionsPerRound)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SignClaimPlanner.Plan(
            Ledger(28, 0, null, new HashSet<int>()),
            FourTiers,
            DailyAndGrades,
            Today,
            NoSignTime,
            maxActionsPerRound));
    }

    [Fact]
    public void Daily_command_serializes_only_null_patch_day()
    {
        var command = SignCommand.FreeDailySign();

        Assert.Equal(SignActionKind.DailySign, command.Kind);
        Assert.Equal("gs.sign.sign", command.InterfaceName);
        Assert.Equal("{\"patchDay\":null}", command.ArgumentsJson);
        Assert.Equal("sign:daily", command.DedupKey);
        Assert.Null(command.GradeIndex);
    }

    [Fact]
    public void Grade_command_uses_ledger_index_and_whitelisted_interface()
    {
        var command = SignCommand.GradeReward(2);

        Assert.Equal(SignActionKind.GradeReward, command.Kind);
        Assert.Equal("gs.sign.recvGradeRwd", command.InterfaceName);
        Assert.Equal("{\"gradeIdx\":2}", command.ArgumentsJson);
        Assert.Equal("sign:grade:2", command.DedupKey);
    }

    [Fact]
    public void Negative_grade_index_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SignCommand.GradeReward(-1));
    }

    [Fact]
    public void Command_has_no_public_constructor_that_could_take_paid_makeup_parameters()
    {
        var constructors = typeof(SignCommand).GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.Empty(constructors);
    }

    private static SignLedgerSnapshot Ledger(long doneCount, int patches, long? lastSignUnixMs, IReadOnlySet<int>? claimedGrades) =>
        new(doneCount, patches, lastSignUnixMs is long ms ? new SignLastSignTime.SignedAt(ms) : SignLastSignTime.NeverSigned.Instance, claimedGrades);

    private static DateOnly? NoSignTime(long unixMs) => throw new InvalidOperationException("The sign time resolver must not be called without a sign timestamp.");
}
