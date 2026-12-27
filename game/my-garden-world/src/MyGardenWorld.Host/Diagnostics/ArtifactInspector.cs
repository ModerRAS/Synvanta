using MyGardenWorld.Rules.Protocol;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Host.Diagnostics;

/// <summary>Safe read-only summary of parsed sign static configuration for CLI/operator diagnostics.</summary>
public sealed record SignConfigSummary(
    bool Available,
    bool GradeConfigValid,
    bool PlannerConfigValid,
    IReadOnlyList<int> GradeDays,
    int DailyTierCount,
    int GradeTierCount,
    int? CircleDays,
    int? NewEndDay,
    int? CircleEndDay,
    int PatchCostItemId,
    bool PatchEnables);

public sealed record SchemaFieldSummary(string Name, string MiniKey, string? Type);

public sealed record SchemaSummary(string Name, IReadOnlyList<SchemaFieldSummary> Fields);

public sealed record SchemaInspection(
    int SchemaCount,
    IReadOnlyList<SchemaSummary> Requested,
    IReadOnlyList<string> Missing);

/// <summary>Pure artifact inspection over caller-provided official text; no repository access or network.</summary>
public static class ArtifactInspector
{
    public static SignConfigSummary InspectSignConfig(System.Text.Json.Nodes.JsonNode? rawConfig)
    {
        var parsed = SignStaticConfigReader.Read(rawConfig);
        var planner = parsed.ToPlannerConfig();
        return new SignConfigSummary(
            parsed.Available,
            parsed.GradeConfigValid,
            planner?.IsValid == true,
            planner?.GradeDays ?? Array.Empty<int>(),
            parsed.DailyTiers.Count,
            parsed.GradeTiers.Count,
            parsed.CircleDays,
            parsed.NewEndDay,
            parsed.CircleEndDay,
            parsed.PatchCostItemId,
            parsed.PatchEnables);
    }

    public static SchemaInspection InspectSchemas(string gameScriptText, IReadOnlyList<string>? requestedNames = null)
    {
        ArgumentNullException.ThrowIfNull(gameScriptText);
        var schemas = ProtocolSchemaCompiler.Compile(gameScriptText);
        var requested = new List<SchemaSummary>();
        var missing = new List<string>();
        foreach (var name in requestedNames ?? Array.Empty<string>())
        {
            if (schemas.TryGet(name, out var schema))
            {
                requested.Add(new SchemaSummary(
                    name,
                    schema.Fields
                        .Select(field => new SchemaFieldSummary(field.Name, field.MiniKey, field.Type))
                        .ToArray()));
            }
            else
            {
                missing.Add(name);
            }
        }

        return new SchemaInspection(schemas.Count, requested, missing);
    }
}
