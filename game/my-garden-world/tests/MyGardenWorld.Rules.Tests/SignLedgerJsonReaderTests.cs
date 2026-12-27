using System.Text.Json;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Rules.Tests;

public sealed class SignLedgerJsonReaderTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Fact]
    public void Reads_canonical_usrtot_sign_ledger()
    {
        var ledger = ReadSync("""
            {"$usrTot":{"sign":{"doneCount":14,"patches":["p1","p2"],"lTime":1700000000000,"gradeRecord":[0,2]}}}
            """);

        Assert.NotNull(ledger);
        Assert.Equal(14, ledger.DoneCount);
        Assert.Equal(2, ledger.PatchesCount);
        Assert.Equal(new SignLastSignTime.SignedAt(1_700_000_000_000), ledger.LastSign);
        Assert.Equal([0, 2], ledger.ClaimedGradeIndexes!.Order());
    }

    [Theory]
    [InlineData("""{"usrTot":{"sign":{"doneCount":1,"patches":[],"lTime":0}}}""")]
    [InlineData("""{"$usrTot":{"usr":{"sign":{"doneCount":1,"patches":[],"lTime":0}}}}""")]
    [InlineData("""{"usrTot":{"usr":{"sign":{"doneCount":1,"patches":[],"lTime":0}}}}""")]
    public void Reads_alternate_historical_sync_paths(string json)
    {
        var ledger = ReadSync(json);

        Assert.NotNull(ledger);
        Assert.Equal(1, ledger.DoneCount);
        Assert.Equal(new SignLastSignTime.SignedAt(0), ledger.LastSign);
    }

    [Fact]
    public void Numeric_strings_and_seconds_timestamp_are_normalized()
    {
        var ledger = ReadLedger("""
            {"doneCount":"7","patches":[],"lTime":1700000000,"gradeRecord":["0","2"]}
            """);

        Assert.NotNull(ledger);
        Assert.Equal(7, ledger.DoneCount);
        Assert.Equal(new SignLastSignTime.SignedAt(1_700_000_000_000), ledger.LastSign);
        Assert.Equal([0, 2], ledger.ClaimedGradeIndexes!.Order());
    }

    [Fact]
    public void Iso_time_is_converted_to_unix_milliseconds()
    {
        var ledger = ReadLedger("""
            {"doneCount":1,"patches":[],"lTime":"2026-12-26T12:00:00Z"}
            """);

        var expected = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.NotNull(ledger);
        Assert.Equal(new SignLastSignTime.SignedAt(expected), ledger.LastSign);
    }

    [Fact]
    public void Missing_last_sign_time_is_unknown_and_planner_refuses_to_write()
    {
        var ledger = ReadLedger("""{"doneCount":14,"patches":[],"gradeRecord":[]}""");

        Assert.NotNull(ledger);
        Assert.Null(ledger.LastSign);
        var plan = SignClaimPlanner.Plan(ledger, new SignConfig([7, 14, 21, 28]), new SignClaimSettings(true, true), Today, null);
        Assert.Empty(plan.Commands);
        Assert.Contains(SignBlockReason.LastSignTimeUnknown, plan.Reasons);
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""{}""")]
    [InlineData("""{"doneCount":-1,"patches":[]}""")]
    [InlineData("""{"doneCount":"abc","patches":[]}""")]
    [InlineData("""{"doneCount":1.5,"patches":[]}""")]
    [InlineData("""{"doneCount":true,"patches":[]}""")]
    [InlineData("""{"doneCount":1}""")]
    [InlineData("""{"doneCount":1,"patches":{}}""")]
    [InlineData("""{"doneCount":1,"patches":[],"lTime":-5}""")]
    [InlineData("""{"doneCount":1,"patches":[],"lTime":"not-a-date"}""")]
    [InlineData("""{"doneCount":1,"patches":[],"lTime":{}}""")]
    public void Malformed_ledgers_are_not_replaced_with_zero_defaults(string json)
    {
        Assert.Null(ReadLedger(json));
    }

    [Theory]
    [InlineData("""{"doneCount":1,"patches":[]}""", null)]
    [InlineData("""{"doneCount":1,"patches":[],"gradeRecord":null}""", null)]
    [InlineData("""{"doneCount":1,"patches":[],"gradeRecord":3}""", null)]
    [InlineData("""{"doneCount":1,"patches":[],"gradeRecord":[0,"bad"]}""", null)]
    [InlineData("""{"doneCount":1,"patches":[],"gradeRecord":[0,-1]}""", null)]
    public void Missing_or_malformed_grade_record_becomes_unknown_not_empty_set(string json, IReadOnlySet<int>? expected)
    {
        var ledger = ReadLedger(json);

        Assert.NotNull(ledger);
        Assert.Equal(expected, ledger.ClaimedGradeIndexes);
    }

    [Fact]
    public void Empty_grade_record_array_is_known_empty_not_unknown()
    {
        var ledger = ReadLedger("""{"doneCount":1,"patches":[],"lTime":0,"gradeRecord":[]}""");

        Assert.NotNull(ledger);
        Assert.NotNull(ledger.ClaimedGradeIndexes);
        Assert.Empty(ledger.ClaimedGradeIndexes);
    }

    [Fact]
    public void Invalid_sync_root_or_missing_ledger_is_null()
    {
        Assert.Null(ReadSync("[]"));
        Assert.Null(ReadSync("""{"$usrTot":{}}"""));
        Assert.Null(ReadSync("""{"$usrTot":{"sign":"not-an-object"}}"""));
    }

    [Fact]
    public void Non_object_first_path_falls_through_to_next_historical_path()
    {
        var ledger = ReadSync("""
            {"$usrTot":{"sign":"not-an-object"},"usrTot":{"sign":{"doneCount":2,"patches":[],"lTime":0}}}
            """);

        Assert.NotNull(ledger);
        Assert.Equal(2, ledger.DoneCount);
    }

    [Fact]
    public void Parsed_ledger_feeds_planner_with_calendar_resolution()
    {
        const string json = """
            {"$usrTot":{"sign":{"doneCount":14,"patches":["p1","p2"],"lTime":"2026-12-26T12:00:00Z","gradeRecord":[0]}}}
            """;
        using var document = JsonDocument.Parse(json);
        var ledger = SignLedgerJsonReader.ReadFromSync(document.RootElement);
        Assert.NotNull(ledger);

        var plan = SignClaimPlanner.Plan(
            ledger,
            new SignConfig([7, 14, 21, 28]),
            new SignClaimSettings(EnableDailySign: true, EnableGradeRewards: true),
            Today,
            milliseconds => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime));

        Assert.Collection(
            plan.Commands,
            command => Assert.Equal(SignActionKind.DailySign, command.Kind),
            command =>
            {
                Assert.Equal(SignActionKind.GradeReward, command.Kind);
                Assert.Equal(1, command.GradeIndex);
            });
    }

    private static SignLedgerSnapshot? ReadLedger(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SignLedgerJsonReader.ReadLedger(document.RootElement);
    }

    private static SignLedgerSnapshot? ReadSync(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SignLedgerJsonReader.ReadFromSync(document.RootElement);
    }
}
