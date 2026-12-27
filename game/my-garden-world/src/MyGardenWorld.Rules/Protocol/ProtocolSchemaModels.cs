namespace MyGardenWorld.Rules.Protocol;

/// <summary>One declared game data field: its readable name, wire key and optional declared type.</summary>
public sealed record ProtocolSchemaField(string Name, string MiniKey, string? Type);

/// <summary>A schema declared by mo.DS.setSingle in the official script text.</summary>
public sealed record ProtocolSchema(string Name, IReadOnlyList<ProtocolSchemaField> Fields);

/// <summary>Immutable result of compiling the schema declarations found in a game package text.</summary>
public sealed class ProtocolSchemaSet
{
    private readonly IReadOnlyDictionary<string, ProtocolSchema> _schemas;

    public ProtocolSchemaSet(IReadOnlyDictionary<string, ProtocolSchema> schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        _schemas = schemas;
    }

    public int Count => _schemas.Count;

    public IEnumerable<string> Names => _schemas.Keys;

    public bool TryGet(string name, out ProtocolSchema schema)
    {
        if (_schemas.TryGetValue(name, out var found))
        {
            schema = found;
            return true;
        }

        schema = null!;
        return false;
    }
}
