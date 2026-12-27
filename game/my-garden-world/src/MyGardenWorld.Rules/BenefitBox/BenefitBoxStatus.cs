using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.BenefitBox;

/// <summary>Read-only lazy box accumulation. Never applies the simulated count back to server state or plans a draw.</summary>
public sealed record BenefitBoxStatusReport(
    bool LedgerKnown,
    string Phase,
    string? Reason,
    long DrawCnt,
    int AvailableCount,
    int BoxMax,
    int BoxCdSeconds,
    long ResetAtUnixMs,
    long? NextBoxAtUnixMs,
    double? SecondsToNextBox,
    bool CappedAtMax,
    bool ConfigAvailable);

public sealed record BenefitBoxLedgerSnapshot(long DrawCnt, long ResetAtUnixMs);

public static class BenefitBoxStatusReader
{
    public const string PhaseKnown = "known";
    public const string PhaseUnknown = "unknown";
    public const string ReasonLedgerMissing = "benefit-box-ledger-missing";
    public const string ReasonLedgerInvalid = "benefit-box-ledger-invalid";
    public const string ReasonResetUnknown = "benefit-box-reset-time-unknown";
    public const string ReasonClockInvalid = "benefit-box-clock-invalid";

    public static bool TryReadLedger(JsonNode? syncValue, out BenefitBoxLedgerSnapshot snapshot, out string? reason)
    {
        snapshot = null!;
        reason = null;
        if (syncValue is not JsonObject root || root["benefitBoxTot"] is not JsonObject total
            || total["benefitBox"] is not JsonObject ledger) { reason = ReasonLedgerMissing; return false; }
        if (!ledger.TryGetPropertyValue("drawCnt", out var drawNode) || !TryNonNegativeInteger(drawNode, out var drawCnt))
        { reason = ReasonLedgerInvalid; return false; }
        if (!ledger.TryGetPropertyValue("resetCntTime", out var resetNode)
            || !MailExpiryResolver.TryParseTime(resetNode, out var resetAtMs) || resetAtMs <= 0)
        { reason = ReasonResetUnknown; return false; }
        snapshot = new BenefitBoxLedgerSnapshot(drawCnt, resetAtMs);
        return true;
    }

    public static JsonObject ToSyncValue(BenefitBoxLedgerSnapshot snapshot) => new()
    {
        ["benefitBoxTot"] = new JsonObject
        {
            ["benefitBox"] = new JsonObject
            {
                ["drawCnt"] = snapshot.DrawCnt,
                ["resetCntTime"] = snapshot.ResetAtUnixMs,
            },
        },
    };

    public static BenefitBoxStatusReport Read(JsonNode? syncValue, BenefitBoxConfig? config, long nowUnixMs)
    {
        config ??= BenefitBoxConfig.Defaults(false);
        if (nowUnixMs <= 0) return Unknown(ReasonClockInvalid, config);
        if (!TryReadLedger(syncValue, out var snapshot, out var ledgerReason))
            return Unknown(ledgerReason!, config);
        var drawCnt = snapshot.DrawCnt;
        var resetAtMs = snapshot.ResetAtUnixMs;
        try
        {
            long available = drawCnt;
            long nextReset = resetAtMs;
            if (drawCnt < config.BoxMax)
            {
                var elapsedSeconds = Math.Max(0L, (nowUnixMs - resetAtMs) / 1000L);
                if (elapsedSeconds >= config.BoxCdSeconds)
                {
                    var gained = elapsedSeconds / config.BoxCdSeconds;
                    available = Math.Min(drawCnt + gained, config.BoxMax);
                    nextReset = checked(resetAtMs + gained * config.BoxCdSeconds * 1000L);
                }
            }
            var capped = available >= config.BoxMax;
            long? nextAt = null;
            double? secondsToNext = null;
            if (!capped)
            {
                nextAt = checked(nextReset + config.BoxCdSeconds * 1000L);
                secondsToNext = Math.Max(0d, (nextAt.Value - nowUnixMs) / 1000d);
            }
            return new BenefitBoxStatusReport(true, PhaseKnown, null, drawCnt, (int)Math.Min(available, config.BoxMax),
                config.BoxMax, config.BoxCdSeconds, nextReset, nextAt, secondsToNext, capped, config.Available);
        }
        catch (OverflowException)
        {
            return Unknown(ReasonLedgerInvalid, config);
        }
    }

    private static bool TryNonNegativeInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue jsonValue) return false;
        if (jsonValue.TryGetValue<long>(out value)) return value >= 0;
        if (jsonValue.TryGetValue<int>(out var small)) { value = small; return small >= 0; }
        if (jsonValue.TryGetValue<double>(out var real) && double.IsFinite(real) && real >= 0 && Math.Truncate(real) == real && real <= long.MaxValue)
        { value = (long)real; return true; }
        return false;
    }

    private static BenefitBoxStatusReport Unknown(string reason, BenefitBoxConfig config) =>
        new(false, PhaseUnknown, reason, 0, 0, config.BoxMax, config.BoxCdSeconds, 0, null, null, false, config.Available);
}
