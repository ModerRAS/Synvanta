namespace MyGardenWorld.Rules.ResidentOrders;

public sealed record ResidentDailyTargetEvaluation(bool CanSubmitOrdinary, string Reason);

/// <summary>
/// Pure daily-target and board stop-point gates (R-04/R-08). The daily target defaults to 200
/// with a valid range of 0..1000 (0 closes ordinary submissions); reaching it stops only
/// ordinary submissions. Board counts 49 and 99 are stop points: an action that would
/// advance the board count must not cross them. Pure only: no request.
/// </summary>
public static class ResidentOrderBoardRules
{
    public const int DefaultDailyTarget = 200;
    public const int MaxDailyTarget = 1000;
    public const string ReasonDisabled = "resident-daily-target-disabled";
    public const string ReasonTargetClosed = "resident-daily-target-closed";
    public const string ReasonTargetInvalid = "resident-daily-target-invalid";
    public const string ReasonCountUnknown = "resident-daily-target-count-unknown";
    public const string ReasonTargetReached = "resident-daily-target-reached";
    public const string ReasonOk = "resident-daily-target-ok";
    public const string ReasonStopPoint = "resident-board-stop-point";
    public const string ReasonBoardOk = "resident-board-ok";

    public static ResidentDailyTargetEvaluation EvaluateDailyTarget(bool enabled, int? completedCount, int dailyTarget)
    {
        if (!enabled) return new(false, ReasonDisabled);
        if (dailyTarget < 0 || dailyTarget > MaxDailyTarget) return new(false, ReasonTargetInvalid);
        if (dailyTarget == 0) return new(false, ReasonTargetClosed);
        if (completedCount is null || completedCount.Value < 0) return new(false, ReasonCountUnknown);
        if (completedCount.Value >= dailyTarget) return new(false, ReasonTargetReached);
        return new(true, ReasonOk);
    }

    public static bool IsStopPoint(int boardCount) => boardCount is 49 or 99;

    /// <summary>An action is blocked only when it would advance the board from a stop point.</summary>
    public static (bool CanAdvance, string Reason) EvaluateStopPoint(int? boardCount, bool willAdvanceBoard)
    {
        if (boardCount is null || boardCount.Value < 0) return (false, ReasonCountUnknown);
        if (willAdvanceBoard && IsStopPoint(boardCount.Value)) return (false, ReasonStopPoint);
        return (true, ReasonBoardOk);
    }
}