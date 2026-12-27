using System.Text;
using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Tests;

public sealed class SignPayloadAndCatalogTests
{
    private const string ValidSync = """
        {"$usrTot":{"sign":{"doneCount":14,"patches":["p1","p2"],"lTime":"2026-12-26T12:00:00Z","gradeRecord":[0]}}}
        """;

    [Fact]
    public void Normalizer_maps_whitelisted_sync_payload_to_one_full_sign_snapshot()
    {
        var result = new SignObservationNormalizer().Normalize(Envelope(ValidSync));

        Assert.Equal(SignGameContracts.StateSchema, result.Schema);
        Assert.Equal(SignGameContracts.Normalizer, result.Normalizer);
        var update = Assert.IsType<FullSnapshot>(Assert.Single(result.Updates));
        Assert.True(SignGameStateMapper.TryToLedger(update.State, out var ledger));
        Assert.Equal(14, ledger.DoneCount);
        Assert.Equal(2, ledger.PatchesCount);
        Assert.Equal([0], ledger.ClaimedGradeIndexes!.Order());
        Assert.Equal(new SignLastSignTime.SignedAt(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()), ledger.LastSign);
    }

    [Fact]
    public void Normalizer_rejects_wrong_source_version_content_and_bad_payload()
    {
        var normalizer = new SignObservationNormalizer();

        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ValidSync, source: new SourceId("fake-game"))));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ValidSync, protocol: "other.v9")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope(ValidSync, contentType: "text/plain")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("not json")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{"$usrTot":{"sign":{"doneCount":-1,"patches":[]}}}""")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("""{}""")));
    }

    [Fact]
    public void Snapshot_schema_roundtrips_valid_sign_state_and_rejects_malformed_shapes()
    {
        var state = SignGameStateMapper.ToGameState(new SignLedgerSnapshot(
            14,
            2,
            new SignLastSignTime.SignedAt(1_700_000_000_000),
            new HashSet<int> { 0, 2 }));
        var schema = new SignGameSchema();

        Assert.True(schema.TryValidateSnapshot(state, out var message), message);
        Assert.Null(message);
        Assert.True(SignGameStateMapper.TryToLedger(state, out var ledger));
        Assert.Equal(14, ledger.DoneCount);
        Assert.Equal(2, ledger.PatchesCount);
        Assert.Equal([0, 2], ledger.ClaimedGradeIndexes!.Order());

        var wrongSchema = state with { Schema = new StateSchemaRef(new StateSchemaId("other"), 1) };
        Assert.False(schema.TryValidateSnapshot(wrongSchema, out _));

        var missingField = state with
        {
            Root = new ObjectValue(state.Root.Fields.Take(3).ToArray()),
        };
        Assert.False(schema.TryValidateSnapshot(missingField, out _));

        var negativeCount = state with
        {
            Root = ReplaceField(state.Root, SignStateFields.DoneCount, new IntegerValue(-1)),
        };
        Assert.False(schema.TryValidateSnapshot(negativeCount, out _));

        var nullGrade = SignGameStateMapper.ToGameState(new SignLedgerSnapshot(
            1,
            0,
            new SignLastSignTime.SignedAt(0),
            null));
        Assert.True(schema.TryValidateSnapshot(nullGrade, out var nullGradeMessage), nullGradeMessage);
        Assert.True(SignGameStateMapper.TryToLedger(nullGrade, out var unknownGrades));
        Assert.Null(unknownGrades.ClaimedGradeIndexes);

        var badGradeItem = state with
        {
            Root = ReplaceField(state.Root, SignStateFields.GradeRecord, new ListValue([new TextValue("x")])),
        };
        Assert.False(schema.TryValidateSnapshot(badGradeItem, out _));
        Assert.False(schema.TryApplyDelta(SignGameContracts.LastSignUnixMsPath, new NullValue(), DeltaOperator.Add, new IntegerValue(1), out _, out _));
    }

    [Fact]
    public void Catalog_accepts_only_the_two_sign_command_shapes()
    {
        var catalog = new SignActionCatalog();

        Assert.True(catalog.TryGet(SignGameContracts.DailySignAction, out var dailyDefinition));
        Assert.Equal(SignGameContracts.DailySignAction, dailyDefinition.ActionType);
        Assert.True(catalog.TryGet(SignGameContracts.GradeRewardAction, out _));
        Assert.False(catalog.TryGet(new ActionType("mygarden.sign.other"), out _));

        Assert.True(catalog.TryValidateParameters(SignGameContracts.DailySignAction, SignGameValues.CreateArguments(SignCommand.FreeDailySign()), out var reason));
        Assert.Null(reason);
        Assert.True(catalog.TryValidateParameters(SignGameContracts.GradeRewardAction, SignGameValues.CreateArguments(SignCommand.GradeReward(2)), out _));

        Assert.False(catalog.TryValidateParameters(SignGameContracts.DailySignAction, Args(new DomainField(SignStateFields.PatchDay, new IntegerValue(1))), out _));
        Assert.False(catalog.TryValidateParameters(SignGameContracts.DailySignAction, Args(new DomainField(SignStateFields.PatchDay, new NullValue()), new DomainField("extra", new IntegerValue(1))), out _));
        Assert.False(catalog.TryValidateParameters(SignGameContracts.GradeRewardAction, Args(new DomainField(SignStateFields.GradeIdx, new IntegerValue(-1))), out _));
        Assert.False(catalog.TryValidateParameters(SignGameContracts.GradeRewardAction, Args(new DomainField(SignStateFields.GradeIdx, new TextValue("0"))), out _));
        Assert.False(catalog.TryValidateParameters(SignGameContracts.GradeRewardAction, SignGameValues.CreateArguments(SignCommand.FreeDailySign()), out _));
    }

    [Fact]
    public void Catalog_validates_action_specific_expected_effects()
    {
        var catalog = new SignActionCatalog();
        var daily = SignGameValues.CreateExpectedEffects(SignCommand.FreeDailySign());
        var grade = SignGameValues.CreateExpectedEffects(SignCommand.GradeReward(0));

        Assert.True(catalog.TryValidateExpectedEffects(SignGameContracts.DailySignAction, daily, out _));
        Assert.True(catalog.TryValidateExpectedEffects(SignGameContracts.GradeRewardAction, grade, out _));
        Assert.False(catalog.TryValidateExpectedEffects(SignGameContracts.GradeRewardAction, daily, out _));
        Assert.False(catalog.TryValidateExpectedEffects(SignGameContracts.DailySignAction, new ExpectedEffects(SignGameContracts.EffectContract, []), out _));
        Assert.False(catalog.TryValidateExpectedEffects(new ActionType("mygarden.sign.other"), daily, out _));
    }

    private static DomainObject Args(params DomainField[] fields) =>
        new(SignGameContracts.ArgumentContract, new ObjectValue(fields));

    private static ObjectValue ReplaceField(ObjectValue root, string name, DomainValue replacement) =>
        new(root.Fields.Select(field => field.Name == name ? new DomainField(field.Name, replacement) : field).ToArray());

    private static RawObservationEnvelope Envelope(
        string json,
        SourceId? source = null,
        string? protocol = SignGameContracts.ProtocolVersion,
        string contentType = SignGameContracts.PayloadContentType) =>
        new(
            source ?? SignGameContracts.Source,
            protocol,
            null,
            null,
            null,
            new RawPayload(contentType, Encoding.UTF8.GetBytes(json)));
}
