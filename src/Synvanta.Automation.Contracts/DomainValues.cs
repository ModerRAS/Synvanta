using System.Text.Json.Serialization;

namespace Synvanta.Automation.Contracts;

public sealed record StateSchemaRef(StateSchemaId Id, int Version);

public sealed record DomainContractRef(string Id, int Version);

public sealed record DomainField(string Name, DomainValue Value);

public sealed record DomainObject(DomainContractRef Contract, ObjectValue Values);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(NullValue), "null")]
[JsonDerivedType(typeof(BoolValue), "boolean")]
[JsonDerivedType(typeof(IntegerValue), "integer")]
[JsonDerivedType(typeof(DecimalValue), "decimal")]
[JsonDerivedType(typeof(TextValue), "text")]
[JsonDerivedType(typeof(ListValue), "list")]
[JsonDerivedType(typeof(ObjectValue), "object")]
public abstract record DomainValue
{
    public abstract bool ValueEquals(DomainValue? other);

    public abstract int GetValueHashCode();
}

public sealed record NullValue : DomainValue
{
    public override bool ValueEquals(DomainValue? other) => other is NullValue;

    public override int GetValueHashCode() => 0;
}

public sealed record BoolValue(bool Value) : DomainValue
{
    public override bool ValueEquals(DomainValue? other) => other is BoolValue typed && Value == typed.Value;

    public override int GetValueHashCode() => HashCode.Combine(1, Value);
}

public sealed record IntegerValue(long Value) : DomainValue
{
    public override bool ValueEquals(DomainValue? other) => other is IntegerValue typed && Value == typed.Value;

    public override int GetValueHashCode() => HashCode.Combine(2, Value);
}

public sealed record DecimalValue(decimal Value) : DomainValue
{
    public override bool ValueEquals(DomainValue? other) => other is DecimalValue typed && Value == typed.Value;

    public override int GetValueHashCode() => HashCode.Combine(3, Value);
}

public sealed record TextValue(string Value) : DomainValue
{
    public override bool ValueEquals(DomainValue? other) => other is TextValue typed && string.Equals(Value, typed.Value, StringComparison.Ordinal);

    public override int GetValueHashCode() => HashCode.Combine(4, StringComparer.Ordinal.GetHashCode(Value));
}

public sealed record ListValue(IReadOnlyList<DomainValue> Items) : DomainValue
{
    public override bool ValueEquals(DomainValue? other)
    {
        if (other is not ListValue typed || Items.Count != typed.Items.Count)
        {
            return false;
        }

        for (var index = 0; index < Items.Count; index++)
        {
            if (!Items[index].ValueEquals(typed.Items[index]))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetValueHashCode()
    {
        var hash = new HashCode();
        hash.Add(5);
        hash.Add(Items.Count);
        foreach (var item in Items)
        {
            hash.Add(item.GetValueHashCode());
        }

        return hash.ToHashCode();
    }
}

public sealed record ObjectValue(IReadOnlyList<DomainField> Fields) : DomainValue
{
    public override bool ValueEquals(DomainValue? other)
    {
        if (other is not ObjectValue typed || Fields.Count != typed.Fields.Count)
        {
            return false;
        }

        var otherFields = new Dictionary<string, DomainValue>(StringComparer.Ordinal);
        foreach (var field in typed.Fields)
        {
            if (!otherFields.TryAdd(field.Name, field.Value))
            {
                return false;
            }
        }

        foreach (var field in Fields)
        {
            if (!otherFields.TryGetValue(field.Name, out var otherValue) || !field.Value.ValueEquals(otherValue))
            {
                return false;
            }
        }

        return true;
    }

    public override int GetValueHashCode()
    {
        var entries = new List<(string Name, int Hash)>(Fields.Count);
        foreach (var field in Fields)
        {
            entries.Add((field.Name, HashCode.Combine(field.Name, field.Value.GetValueHashCode())));
        }

        entries.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));

        var hash = new HashCode();
        hash.Add(6);
        hash.Add(entries.Count);
        foreach (var entry in entries)
        {
            hash.Add(entry.Name, StringComparer.Ordinal);
            hash.Add(entry.Hash);
        }

        return hash.ToHashCode();
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FieldSegment), "field")]
[JsonDerivedType(typeof(IndexSegment), "index")]
public abstract record StatePathSegment;

public sealed record FieldSegment(string Name) : StatePathSegment;

public sealed record IndexSegment(int Position) : StatePathSegment;

public sealed class StatePath : IEquatable<StatePath>
{
    [JsonConstructor]
    public StatePath(IReadOnlyList<StatePathSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0)
        {
            throw new ArgumentException("A state path must contain at least one segment.", nameof(segments));
        }

        Segments = Array.AsReadOnly(segments.ToArray());
    }

    public IReadOnlyList<StatePathSegment> Segments { get; }

    public static StatePath ForField(string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        return new StatePath([new FieldSegment(fieldName)]);
    }

    public bool Equals(StatePath? other)
    {
        if (other is null || Segments.Count != other.Segments.Count)
        {
            return false;
        }

        for (var index = 0; index < Segments.Count; index++)
        {
            if (Segments[index] != other.Segments[index])
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as StatePath);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var segment in Segments)
        {
            hash.Add(segment);
        }

        return hash.ToHashCode();
    }

    public override string ToString()
    {
        var builder = new System.Text.StringBuilder("$");
        foreach (var segment in Segments)
        {
            switch (segment)
            {
                case FieldSegment field:
                    builder.Append('.').Append(field.Name);
                    break;
                case IndexSegment index:
                    builder.Append('[').Append(index.Position).Append(']');
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported state path segment '{segment.GetType().Name}'.");
            }
        }

        return builder.ToString();
    }
}

public sealed record GameState(StateSchemaRef Schema, ObjectValue Root);

public sealed record DerivedState(string ProjectorId, int ProjectorVersion,
    StateSchemaRef BasedOnSchema, DomainValue Root);
