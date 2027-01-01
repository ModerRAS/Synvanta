using System.Text.Json.Nodes;

namespace MyGardenWorld.Host;

/// <summary>Thrown when a real protocol step has no verified field/shape evidence. The runner
/// must stop and report the gap instead of guessing request fields or response shapes.</summary>
public sealed class ProtocolGapException : Exception
{
    public IReadOnlyList<string> MissingEvidence { get; }

    public ProtocolGapException(string step, IReadOnlyList<string> missingEvidence)
        : base($"Protocol gap at '{step}': " + string.Join("; ", missingEvidence))
    {
        MissingEvidence = missingEvidence;
    }
}

public sealed record GatewayLoginResult(string Token, int? LastGsIdx, IReadOnlyList<int> KnownServerIndices, Uri WebSocketEndpoint);

public interface IGatewayLoginClient
{
    ValueTask<GatewayLoginResult> LoginAsync(AccountCredential credential, RunnerConfig config, CancellationToken cancellationToken);
}

/// <summary>Production gateway client. The real gateway login (gw.index.login /
/// gw.index.getGsInfoList) request fields, response fields and token shape are not verified
/// against a live server, so this fails closed with the exact missing evidence.</summary>
public sealed class UnverifiedGatewayLoginClient : IGatewayLoginClient
{
    private static readonly string[] MissingGatewayEvidence =
    {
        "gw.index.login request fields (channel/account identifiers and request body shape)",
        "gw.index.getGsInfoList request fields and gsInfoList entry shape",
        "gateway response token field name and expiry semantics",
        "WebSocket endpoint selection from the gateway response (host/port by server index)",
    };

    public ValueTask<GatewayLoginResult> LoginAsync(AccountCredential credential, RunnerConfig config, CancellationToken cancellationToken)
        => throw new ProtocolGapException("gateway-login", MissingGatewayEvidence);
}

public interface ILoginArgumentFactory
{
    JsonNode BuildLoginArgument(string profileId, int serverIndex, GatewayLoginResult gateway);
}

/// <summary>Production gs.index.login argument factory. The real argument (gsInfo, aid/gsIdx,
/// device info, locally generated session1, pack/init uuid) is not verified, so this fails closed.</summary>
public sealed class UnverifiedLoginArgumentFactory : ILoginArgumentFactory
{
    private static readonly string[] MissingLoginEvidence =
    {
        "gs.index.login argument fields: gsInfo shape, aid, device info",
        "session1 generation rules",
        "pack/init uuid issuance and lifetime",
    };

    public JsonNode BuildLoginArgument(string profileId, int serverIndex, GatewayLoginResult gateway)
        => throw new ProtocolGapException("gs.index.login", MissingLoginEvidence);
}
