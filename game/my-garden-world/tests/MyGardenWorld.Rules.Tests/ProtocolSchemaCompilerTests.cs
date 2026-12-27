using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class ProtocolSchemaCompilerTests
{
    private const string Source = """
        var first = 1;
        mo.DS.setSingle("G.IFoo", {id:0,name:1,when:"2:Date",nested:"3:{[key:string]:number}",label:"4:number | '*'"});
        mo.DS.setSingle("G.Empty", {});
        mo.DS.setSingle("G.IAfterMalformed", {ok:"9:boolean"});
        """;

    [Fact]
    public void Compiles_schema_names_fields_wire_keys_and_declared_types_in_source_order()
    {
        var schemas = ProtocolSchemaCompiler.Compile(Source);

        Assert.Equal(3, schemas.Count);
        Assert.True(schemas.TryGet("G.IFoo", out var foo));
        Assert.Equal(["id", "name", "when", "nested", "label"], foo.Fields.Select(field => field.Name));
        Assert.Equal(["0", "1", "2", "3", "4"], foo.Fields.Select(field => field.MiniKey));
        Assert.Null(foo.Fields[0].Type);
        Assert.Null(foo.Fields[1].Type);
        Assert.Equal("Date", foo.Fields[2].Type);
        Assert.Equal("{[key:string]:number}", foo.Fields[3].Type);
        Assert.Equal("number | '*'", foo.Fields[4].Type);

        Assert.True(schemas.TryGet("G.Empty", out var empty));
        Assert.Empty(empty.Fields);
    }

    [Fact]
    public void Malformed_declaration_is_skipped_without_abandoning_later_valid_schemas()
    {
        const string source = """
            mo.DS.setSingle("G.Broken", {id: missingIdentifier});
            mo.DS.setSingle("G.Good", {ok:true});
            """;

        var schemas = ProtocolSchemaCompiler.Compile(source);

        Assert.Equal(1, schemas.Count);
        Assert.False(schemas.TryGet("G.Broken", out _));
        Assert.True(schemas.TryGet("G.Good", out var good));
        Assert.Equal("ok", Assert.Single(good.Fields).Name);
    }

    [Fact]
    public void Braces_and_quotes_inside_string_values_do_not_end_the_literal()
    {
        const string source = "mo.DS.setSingle(\"G.IQuoted\", {a:\"0:{[k:string]:number}|'{}'\",b:1}); trailing";

        var schemas = ProtocolSchemaCompiler.Compile(source);

        Assert.True(schemas.TryGet("G.IQuoted", out var schema));
        Assert.Equal(2, schema.Fields.Count);
        Assert.Equal("{[k:string]:number}|'{}'", schema.Fields[0].Type);
        Assert.Equal("1", schema.Fields[1].MiniKey);
    }

    [Fact]
    public void Schema_set_reports_missing_names_and_exposes_count()
    {
        var schemas = ProtocolSchemaCompiler.Compile(Source);

        Assert.Equal(3, schemas.Count);
        Assert.Equal(["G.IFoo", "G.Empty", "G.IAfterMalformed"], schemas.Names);
        Assert.False(schemas.TryGet("missing", out _));
        Assert.Throws<ArgumentNullException>(() => ProtocolSchemaCompiler.Compile(null!));
    }
}
