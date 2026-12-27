using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameWebSocketProtocolTests
{
    private const string Split = GameWebSocketProtocol.MessageSplit;

    [Fact]
    public void Extracts_response_payloads_by_string_key_and_decodes_the_embedded_game_response()
    {
        var first = new JsonObject
        {
            ["e"] = "response",
            ["d"] = new JsonObject
            {
                ["k"] = "7",
                ["v"] = new JsonObject { ["0"] = 10, ["1"] = "ok" },
                ["d"] = GameTextCodec.Encode("G.IReply"),
                ["r"] = 123L,
                ["t"] = 124L,
            },
        };
        var second = new JsonObject
        {
            ["e"] = "response",
            ["d"] = new JsonObject { ["k"] = "8", ["v"] = new JsonObject() },
        };
        var text = Split + first.ToJsonString() + Split + second.ToJsonString();

        var responses = GameWebSocketProtocol.ExtractResponses(text);

        Assert.Equal(["7", "8"], responses.Select(response => response.Key));
        Assert.Equal("7", responses[0].Payload["k"]!.GetValue<string>());

        var schemas = ProtocolSchemaCompiler.Compile("""mo.DS.setSingle("G.IReply",{code:0,text:1});""");
        var decoded = new ProtocolResponseDecoder(schemas).DecodeFrame(responses[0].Payload);
        Assert.Equal("G.IReply", decoded.SchemaName);
        Assert.Equal("""{"code":10,"text":"ok"}""", decoded.Value!.ToJsonString());
        Assert.Equal(123L, decoded.ReceivedUnixMs);
        Assert.Equal(124L, decoded.ResponseUnixMs);
    }

    [Fact]
    public void Splits_with_or_without_leading_delimiter_and_ignores_malformed_empty_and_non_object_chunks()
    {
        const string first = """{"e":"notice","d":{"k":"note"}}""";
        const string valid = """{"e":"response","d":{"k":"1","v":1}}""";
        var text = first + Split + "{broken" + Split + Split + "[]" + Split + "123" + Split + valid + Split;

        var messages = GameWebSocketProtocol.ParseIncomingMessages(text);
        var responses = GameWebSocketProtocol.ExtractResponses(text);

        Assert.Equal(2, messages.Count);
        Assert.Equal(["notice", "response"], messages.Select(message => message["e"]!.GetValue<string>()));
        var single = Assert.Single(responses);
        Assert.Equal("1", single.Key);
        Assert.Equal(1, single.Payload["v"]!.GetValue<int>());
    }

    [Fact]
    public void Ignores_non_response_events_and_responses_without_a_usable_string_key()
    {
        const string valid = """{"e":"response","d":{"k":"9","v":null}}""";
        var text = Split
            + """{"e":"push","d":{"k":"1","v":{}}}"""
            + Split + """{"e":"response","d":null}"""
            + Split + """{"e":"response","d":{"v":{}}}"""
            + Split + """{"e":"response","d":{"k":42,"v":{}}}"""
            + Split + valid;

        var responses = GameWebSocketProtocol.ExtractResponses(text);

        var single = Assert.Single(responses);
        Assert.Equal("9", single.Key);
        Assert.Null(single.Payload["v"]);
        Assert.Throws<ArgumentNullException>(() => GameWebSocketProtocol.ExtractResponses(null!));
    }

    [Fact]
    public void Outbound_request_frame_is_a_valid_split_prefixed_request_event_not_a_response()
    {
        var frame = GameRequestSigner.CreateWebSocketRequest("1", "gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null);

        var messages = GameWebSocketProtocol.ParseIncomingMessages(frame);

        var message = Assert.Single(messages);
        Assert.Equal("request", message["e"]!.GetValue<string>());
        Assert.Equal("1", message["d"]!["k"]!.GetValue<string>());
        Assert.Empty(GameWebSocketProtocol.ExtractResponses(frame));
    }

    [Fact]
    public void AnalyzeIncoming_reports_malformed_and_non_object_chunk_counts()
    {
        var text = Split + "{broken" + Split + "[]" + Split + "123" + Split + """{"e":"notice"}""" + Split;

        var batch = GameWebSocketProtocol.AnalyzeIncoming(text);

        var message = Assert.Single(batch.Messages);
        Assert.Equal("notice", message["e"]!.GetValue<string>());
        Assert.Equal(1, batch.MalformedChunks);
        Assert.Equal(2, batch.NonObjectChunks);
    }
}
