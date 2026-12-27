using System.Text;
using System.Text.Json.Nodes;
using MyGardenWorld.Game.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardProjectionTests
{
    private static RawObservationEnvelope Envelope(string json) => new(FlowerUpgradeGuardGameContracts.Source,
        FlowerUpgradeGuardGameContracts.ProtocolVersion, null, null, new RemotePosition("mygarden.sync", "fg1"),
        new RawPayload(FlowerUpgradeGuardGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Canonical_projection_roundtrips_structured_sync_without_granting_validation_of_game_fields()
    {
        Assert.True(FlowerUpgradeGuardStateMapper.TryFromSync(JsonNode.Parse("""{"b":[1,true,null],"a":{"z":"中"}}"""), out var projection));
        Assert.Equal("""{"b":[1,true,null],"a":{"z":"\u4E2D"}}""", projection!.CanonicalSyncJson);
        var state = FlowerUpgradeGuardStateMapper.ToGameState(projection);
        Assert.True(new FlowerUpgradeGuardGameSchema().TryValidateSnapshot(state, out var message)); Assert.Null(message);
        Assert.True(FlowerUpgradeGuardStateMapper.TryToProjection(state, out var restored));
        Assert.Equal(projection, restored);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(projection.CanonicalSyncJson), FlowerUpgradeGuardStateMapper.ToSyncObject(projection)));
        Assert.False(FlowerUpgradeGuardStateMapper.TryFromSync(new JsonArray(1, 2), out _));
        Assert.False(FlowerUpgradeGuardStateMapper.TryFromSync(JsonValue.Create("text"), out _));
        Assert.Null(FlowerUpgradeGuardStateMapper.ToSyncObject(new FlowerUpgradeGuardSyncProjection("{\"a\": 1}")));
    }

    [Fact]
    public void Game_schema_rejects_noncanonical_missing_extra_wrong_typed_or_nonobject_projection_fields()
    {
        var schema = new FlowerUpgradeGuardGameSchema();
        StatePath path = FlowerUpgradeGuardGameContracts.SyncPath;
        static GameState State(string? text, params DomainField[] extra) => new(FlowerUpgradeGuardGameContracts.StateSchema,
            new ObjectValue([new DomainField("sync", text is null ? new NullValue() : new TextValue(text)), .. extra]));
        Assert.False(schema.TryValidateSnapshot(State("{\"a\": 1}"), out _));
        Assert.False(schema.TryValidateSnapshot(State("{\"a\":1}", new DomainField("extra", new IntegerValue(1))), out _));
        Assert.False(schema.TryValidateSnapshot(State(null), out _));
        Assert.False(schema.TryValidateSnapshot(new GameState(FlowerUpgradeGuardGameContracts.StateSchema, new ObjectValue([new DomainField("sync", new IntegerValue(1))])), out _));
        Assert.False(schema.TryValidateSnapshot(State("[1]"), out _));
        Assert.False(schema.TryValidateSnapshot(State("{\"a\":1,\"a\":2}"), out _));
        Assert.False(schema.TryApplyDelta(path, new TextValue("{\"a\":1}"), DeltaOperator.Add, new TextValue("{\"a\":2}"), out var updated, out var deltaMessage));
        Assert.Null(updated); Assert.NotNull(deltaMessage);
        Assert.False(schema.TryValidateValue(path, new TextValue("{\"a\":1}"), out var valueMessage)); Assert.NotNull(valueMessage);
    }

    [Fact]
    public void Normalizer_accepts_whitespace_json_by_canonicalizing_but_rejects_wrong_envelope_duplicates_malformed_and_nonobjects()
    {
        var normalizer = new FlowerUpgradeGuardObservationNormalizer();
        var normalized = normalizer.Normalize(Envelope("{ \"c\" : [ { \"x\": 1} ] }\n"));
        Assert.Equal(FlowerUpgradeGuardGameContracts.StateSchema, normalized.Schema);
        var full = Assert.IsType<FullSnapshot>(Assert.Single(normalized.Updates));
        Assert.Equal("{\"c\":[{\"x\":1}]}", ((TextValue)((ObjectValue)full.State.Root).Fields[0].Value).Value);
        var wrongSource = new RawObservationEnvelope(new SourceId("other"), FlowerUpgradeGuardGameContracts.ProtocolVersion, null, null,
            new RemotePosition("mygarden.sync", "fg1"), new RawPayload(FlowerUpgradeGuardGameContracts.PayloadContentType, Encoding.UTF8.GetBytes("{}")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(wrongSource));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{}") with { ProtocolVersion = "other.v1" }));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{}") with { Payload = new RawPayload("text/plain", Encoding.UTF8.GetBytes("{}")) }));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{\"a\":1,\"a\":2}")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{\"a\":{\"b\":1,\"b\":2}}")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{\"a\":[{\"b\":1,\"b\":2}]}")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("{broken")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("[1,2]")));
        Assert.Throws<NormalizationException>(() => normalizer.Normalize(Envelope("null")));
    }
}
