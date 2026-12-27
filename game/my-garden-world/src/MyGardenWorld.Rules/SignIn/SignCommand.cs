using System.Globalization;

namespace MyGardenWorld.Rules.SignIn;

/// <summary>
/// A whitelisted sign-in request. Construction is private and only the two factories exist, so a paid
/// make-up parameter (patchDay != null) cannot be represented or serialized through this type.
/// </summary>
public sealed record SignCommand
{
    private SignCommand(SignActionKind kind, int? gradeIndex)
    {
        Kind = kind;
        GradeIndex = gradeIndex;
    }

    public SignActionKind Kind { get; }

    public int? GradeIndex { get; }

    public string InterfaceName => Kind switch
    {
        SignActionKind.DailySign => SignInterfaces.DailySign,
        SignActionKind.GradeReward => SignInterfaces.GradeReward,
        _ => throw new InvalidOperationException("Unknown sign action kind."),
    };

    public string ArgumentsJson => Kind switch
    {
        SignActionKind.DailySign => "{\"patchDay\":null}",
        SignActionKind.GradeReward => "{\"gradeIdx\":" + GradeIndex!.Value.ToString(CultureInfo.InvariantCulture) + "}",
        _ => throw new InvalidOperationException("Unknown sign action kind."),
    };

    /// <summary>Stable action identity within one account/business day; used to correlate retries and results.</summary>
    public string DedupKey => Kind switch
    {
        SignActionKind.DailySign => "sign:daily",
        SignActionKind.GradeReward => "sign:grade:" + GradeIndex!.Value.ToString(CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException("Unknown sign action kind."),
    };

    public static SignCommand FreeDailySign() => new(SignActionKind.DailySign, null);

    public static SignCommand GradeReward(int gradeIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(gradeIndex);
        return new SignCommand(SignActionKind.GradeReward, gradeIndex);
    }
}

public static class SignInterfaces
{
    public const string DailySign = "gs.sign.sign";
    public const string GradeReward = "gs.sign.recvGradeRwd";
}
