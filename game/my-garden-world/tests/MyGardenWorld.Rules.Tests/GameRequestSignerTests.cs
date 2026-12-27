using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameRequestSignerTests
{
    [Theory]
    [InlineData("gs.sign.sign", """{"patchDay":null}""", "tok", "b65ecfd2001eed47464e014f4a03748d", "[44,85,4,30,16,25,89,4,30,16,25,85,91,12,85,7,22,3,20,31,51,22,14,85,77,25,2,27,27,10,91,85,3,24,28,85,42]")]
    [InlineData("gs.sign.sign", """{"patchDay":null}""", null, "8817c636eec1fa49ef28abbe35d48634", "[44,85,4,30,16,25,89,4,30,16,25,85,91,12,85,7,22,3,20,31,51,22,14,85,77,25,2,27,27,10,91,25,2,27,27,42]")]
    [InlineData("gs.sign.recvGradeRwd", """{"gradeIdx":0}""", null, "f27ca0e52c346d0910073820fcc2b8ac", "[44,85,4,30,16,25,89,5,18,20,1,48,5,22,19,18,37,0,19,85,91,12,85,16,5,22,19,18,62,19,15,85,77,71,10,91,25,2,27,27,42]")]
    [InlineData("gs.sign.recvGradeRwd", """{"gradeIdx":3}""", "t-1", "51dc18718ecc9b18939b393ef4c3e54f", "[44,85,4,30,16,25,89,5,18,20,1,48,5,22,19,18,37,0,19,85,91,12,85,16,5,22,19,18,62,19,15,85,77,68,10,91,85,3,90,70,85,42]")]
    [InlineData("x", null, null, "1a99d9a32841142d484bd89cb64b9760", "[44,85,15,85,91,12,10,91,25,2,27,27,42]")]
    [InlineData("x", """{}""", "", "7f6d30432314a4487e8c75550525ca20", "[44,85,15,85,91,12,10,91,85,85,42]")]
    [InlineData("x", "\"\"", "", "7f6d30432314a4487e8c75550525ca20", "[44,85,15,85,91,12,10,91,85,85,42]")]
    [InlineData("gs.test.echo", """{"b":1,"2":"two","1":"one"}""", null, "85380c432debec422d20d4c1e4324f9c", "[44,85,3,18,4,3,89,18,20,31,24,85,91,12,85,70,85,77,85,24,25,18,85,91,85,69,85,77,85,3,0,24,85,91,85,21,85,77,70,10,91,25,2,27,27,42]")]
    [InlineData("gs.test.echo", """{"text":"a😀b","quote":"x\\y","nl":"line\nnext","cn":"花园"}""", null, "14f8b51e3d411d1e1d28f97200ce2c80", "[44,85,3,18,4,3,89,18,20,31,24,85,91,12,85,3,18,15,3,85,77,85,22,55370,21,85,91,85,6,2,24,3,18,85,77,85,15,43,43,14,85,91,85,25,27,85,77,85,27,30,25,18,43,25,25,18,15,3,85,91,85,20,25,85,77,85,33478,22170,85,10,91,25,2,27,27,42]")]
    public void CreateParam_matches_legacy_javascript_vectors(
        string iface,
        string? argJson,
        string? token,
        string expectedSign,
        string expectedA)
    {
        var arg = argJson is null ? null : JsonNode.Parse(argJson);

        var parameter = GameRequestSigner.CreateParam(iface, arg, token);

        Assert.Equal(expectedSign, parameter.Sign);
        Assert.Equal(expectedA, parameter.A);
    }

    [Fact]
    public void CreateWebSocketRequest_matches_legacy_split_prefixed_frame_byte_for_byte()
    {
        var frame = GameRequestSigner.CreateWebSocketRequest("1", "gs.sign.sign", JsonNode.Parse("""{"patchDay":null}"""), null);

        const string expected = "$#|#${\"e\":\"request\",\"d\":{\"r\":\"gs\",\"p\":{\"sign\":\"8817c636eec1fa49ef28abbe35d48634\",\"a\":\"[44,85,4,30,16,25,89,4,30,16,25,85,91,12,85,7,22,3,20,31,51,22,14,85,77,25,2,27,27,10,91,25,2,27,27,42]\"},\"k\":\"1\"}}";
        Assert.Equal(expected, frame);
        Assert.StartsWith(GameRequestSigner.MessageSplit + "{", frame);
    }

    [Fact]
    public void Codec_encodes_non_bmp_text_as_legacy_array_from_lead_code_unit()
    {
        Assert.Equal("[55370]", GameTextCodec.Encode("😀"));
        Assert.Equal("[22,55370,21]", GameTextCodec.Encode("a😀b"));
    }
}
