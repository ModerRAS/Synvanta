namespace MyGardenWorld.Rules.SignIn;

/// <summary>
/// Pure sign-in rule layer. It plans new write candidates only; it does not persist intents, send requests,
/// or decide that an action succeeded. The engine owns those steps.
/// </summary>
public static class SignClaimPlanner
{
    public const int DefaultMaxActionsPerRound = 5;

    public static SignPlan Plan(
        SignLedgerSnapshot? ledger,
        SignConfig? config,
        SignClaimSettings? settings,
        DateOnly? businessDay,
        Func<long, DateOnly?>? resolveLastSignDay,
        int maxActionsPerRound = DefaultMaxActionsPerRound)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxActionsPerRound, 1);

        var reasons = new List<SignBlockReason>();
        void AddReason(SignBlockReason reason)
        {
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        if (settings is null || !settings.EnableDailySign)
        {
            AddReason(SignBlockReason.Disabled);
            return new SignPlan([], reasons);
        }

        if (ledger is null)
        {
            AddReason(SignBlockReason.LedgerMissing);
            return new SignPlan([], reasons);
        }

        if (config is null)
        {
            AddReason(SignBlockReason.ConfigMissing);
            return new SignPlan([], reasons);
        }

        if (!config.IsValid)
        {
            AddReason(SignBlockReason.InvalidConfig);
            return new SignPlan([], reasons);
        }

        if (businessDay is null)
        {
            AddReason(SignBlockReason.BusinessDayUnresolved);
            return new SignPlan([], reasons);
        }

        if (ledger.DoneCount < 0 || ledger.PatchesCount < 0 || ledger.LastSign is SignLastSignTime.SignedAt { UnixMilliseconds: < 0 })
        {
            AddReason(SignBlockReason.InvalidLedger);
            return new SignPlan([], reasons);
        }

        if (ledger.LastSign is null)
        {
            AddReason(SignBlockReason.LastSignTimeUnknown);
            return new SignPlan([], reasons);
        }

        var today = businessDay.Value;
        var signedToday = false;
        if (ledger.LastSign is SignLastSignTime.SignedAt signedAt)
        {
            var lastSignDay = resolveLastSignDay?.Invoke(signedAt.UnixMilliseconds);
            if (lastSignDay is null)
            {
                AddReason(SignBlockReason.LastSignDayUnresolved);
                return new SignPlan([], reasons);
            }

            if (lastSignDay.Value > today)
            {
                AddReason(SignBlockReason.LastSignInFuture);
                return new SignPlan([], reasons);
            }

            signedToday = lastSignDay.Value == today;
        }

        var commands = new List<SignCommand>();
        if (signedToday)
        {
            AddReason(SignBlockReason.DailyAlreadySigned);
        }
        else
        {
            commands.Add(SignCommand.FreeDailySign());
        }

        if (!settings.EnableGradeRewards)
        {
            AddReason(SignBlockReason.GradeRewardsDisabled);
        }
        else if (ledger.ClaimedGradeIndexes is null)
        {
            AddReason(SignBlockReason.GradeRecordUnknown);
        }
        else if (!HasValidGradeRecord(ledger.ClaimedGradeIndexes, config.GradeDays.Count))
        {
            AddReason(SignBlockReason.InvalidGradeRecord);
        }
        else
        {
            var totalSignDays = ledger.TotalSignDays;
            for (var index = 0; index < config.GradeDays.Count; index++)
            {
                if (totalSignDays >= config.GradeDays[index] && !ledger.ClaimedGradeIndexes.Contains(index))
                {
                    commands.Add(SignCommand.GradeReward(index));
                }
            }
        }

        if (commands.Count > maxActionsPerRound)
        {
            AddReason(SignBlockReason.BudgetExhausted);
            commands = commands.GetRange(0, maxActionsPerRound);
        }

        return new SignPlan(commands, reasons);
    }

    private static bool HasValidGradeRecord(IReadOnlySet<int> claimedGradeIndexes, int tierCount)
    {
        foreach (var index in claimedGradeIndexes)
        {
            if (index < 0 || index >= tierCount)
            {
                return false;
            }
        }

        return true;
    }
}
