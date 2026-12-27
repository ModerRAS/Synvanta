namespace MyGardenWorld.Rules.SignIn;

/// <summary>The two and only two sign-in writes this rule layer can produce.</summary>
public enum SignActionKind
{
    DailySign,
    GradeReward,
}

/// <summary>Machine-readable explanations for actions that were not planned. They are diagnostics, never evidence of server state.</summary>
public enum SignBlockReason
{
    Disabled,
    LedgerMissing,
    ConfigMissing,
    InvalidConfig,
    BusinessDayUnresolved,
    InvalidLedger,
    LastSignDayUnresolved,
    LastSignTimeUnknown,
    LastSignInFuture,
    DailyAlreadySigned,
    GradeRewardsDisabled,
    GradeRecordUnknown,
    InvalidGradeRecord,
    BudgetExhausted,
}

/// <summary>
/// Opt-in switches for write actions. Both default to false. Cumulative tier claims only become
/// effective when the daily sign-in switch is also explicitly enabled; enabling only the tier does nothing.
/// </summary>
public sealed record SignClaimSettings(bool EnableDailySign, bool EnableGradeRewards)
{
    public static SignClaimSettings Disabled { get; } = new(false, false);
}

/// <summary>Whether and when the account last signed. Missing timestamps are represented by a null LastSign, not by NeverSigned.</summary>
public abstract record SignLastSignTime
{
    private SignLastSignTime()
    {
    }

    /// <summary>Explicitly known that the account has never signed.</summary>
    public sealed record NeverSigned : SignLastSignTime
    {
        private NeverSigned()
        {
        }

        public static NeverSigned Instance { get; } = new();
    }

    /// <summary>A normalized sign timestamp in Unix milliseconds, known not to be in the future.</summary>
    public sealed record SignedAt(long UnixMilliseconds) : SignLastSignTime;
}

/// <summary>
/// A typed sign ledger extracted from the authoritative sync snapshot. A missing or malformed
/// ledger must be represented as <see langword="null"/> by the caller, never as a synthetic zero record.
/// LastSign null means the timestamp needed to tell whether today is signed is unknown; unknown input must fail closed.
/// ClaimedGradeIndexes null means the grade record was unknown/missing; an empty set means known and none claimed.
/// </summary>
public sealed record SignLedgerSnapshot(
    long DoneCount,
    int PatchesCount,
    SignLastSignTime? LastSign,
    IReadOnlySet<int>? ClaimedGradeIndexes)
{
    public long TotalSignDays => DoneCount + PatchesCount;
}

/// <summary>Cumulative sign-in tier days, ascending from config. Invalid configs fail closed.</summary>
public sealed record SignConfig(IReadOnlyList<int> GradeDays)
{
    public bool IsValid
    {
        get
        {
            if (GradeDays is null || GradeDays.Count == 0)
            {
                return false;
            }

            var previous = 0;
            foreach (var day in GradeDays)
            {
                if (day <= previous)
                {
                    return false;
                }

                previous = day;
            }

            return true;
        }
    }
}

/// <summary>Pure planning result. Commands are in dispatch priority order; reasons describe why other actions were not planned.</summary>
public sealed record SignPlan(IReadOnlyList<SignCommand> Commands, IReadOnlyList<SignBlockReason> Reasons);
