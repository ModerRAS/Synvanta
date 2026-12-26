using System.Security.Cryptography;
using System.Text.Json;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Core.State;

/// <summary>Deterministic content hash for a checkpointed projection.</summary>
public static class StateCheckpointHasher
{
    public static string Compute(StateProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(projection);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}