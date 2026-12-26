using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;

namespace Synvanta.Automation.Core.Actions;

internal static class ActionRequestHash
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static string Compute(ActionId actionId, ActionType actionType, DomainObject parameters)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { actionId = actionId.ToString(), actionType = actionType.Value, parameters }, Options);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
