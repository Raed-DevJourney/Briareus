using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using Briareus.JsonSchema.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Briareus.Tests;

/// <summary>Compiles generated models and checks their System.Text.Json integration.</summary>
public sealed class GeneratedCodeTests
{
    /// <summary>Verifies recursive references, sanitized symbols, and preservation of wire property names.</summary>
    [Fact]
    public void ToCSharp_CompilesAndRoundTripsRecursiveModel()
    {
        const string schema = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "title": "Tree node",
              "type": "object",
              "properties": {
                "node-id": {"type": "integer"},
                "class": {"type": "string"},
                "children": {"type": "array", "items": {"$ref": "#"}}
              },
              "required": ["node-id", "class", "children"]
            }
            """;
        const string sample = """
            {"node-id": 1, "class": "root", "children": [{"node-id": 2, "class": "leaf", "children": []}]}
            """;

        var serialized = RoundTripThroughGeneratedModel(schema, sample, "node-id");

        Assert.Equal(1, serialized.GetProperty("node-id").GetInt64());
        Assert.Equal("root", serialized.GetProperty("class").GetString());
        Assert.Equal(2, serialized.GetProperty("children")[0].GetProperty("node-id").GetInt64());
        Assert.Equal("leaf", serialized.GetProperty("children")[0].GetProperty("class").GetString());
    }

    /// <summary>Accepts null for every property that shares one nullable enum definition, not only the first.</summary>
    [Fact]
    public void ToCSharp_KeepsSharedEnumNullableForEveryReference()
    {
        const string schema = """
            {
              "type": "object",
              "required": ["first", "second"],
              "properties": {
                "first": {"$ref": "#/$defs/State"},
                "second": {"$ref": "#/$defs/State"}
              },
              "$defs": {"State": {"type": ["string", "null"], "enum": ["on", "off", null]}}
            }
            """;

        var absent = RoundTripThroughGeneratedModel(schema, """{"first": null, "second": null}""", "first");
        var present = RoundTripThroughGeneratedModel(schema, """{"first": "on", "second": "off"}""", "first");

        Assert.Equal(JsonValueKind.Null, absent.GetProperty("first").ValueKind);
        Assert.Equal(JsonValueKind.Null, absent.GetProperty("second").ValueKind);
        Assert.Equal("on", present.GetProperty("first").GetString());
        Assert.Equal("off", present.GetProperty("second").GetString());
    }

    /// <summary>Declares a nullable object as nullable wherever it is referenced, including from itself.</summary>
    [Fact]
    public void ToCSharp_KeepsSharedObjectNullableForEveryReference()
    {
        const string schema = """
            {
              "type": "object",
              "required": ["first", "second"],
              "properties": {
                "first": {"$ref": "#/$defs/Node"},
                "second": {"$ref": "#/$defs/Node"}
              },
              "$defs": {
                "Node": {
                  "type": ["object", "null"],
                  "required": ["next"],
                  "properties": {"next": {"$ref": "#/$defs/Node"}}
                }
              }
            }
            """;

        var code = JsonSchemaOperations.ToCSharp(schema);

        Assert.Contains("public required Node? First { get; set; }", code, StringComparison.Ordinal);
        Assert.Contains("public required Node? Second { get; set; }", code, StringComparison.Ordinal);
        Assert.Contains("public required Node? Next { get; set; }", code, StringComparison.Ordinal);
    }

    /// <summary>Checks that code generation declines a reference outside the selected schema.</summary>
    [Fact]
    public void ToCSharp_RejectsRemoteReference()
    {
        var error = Record.Exception(() => JsonSchemaOperations.ToCSharp(
            """{"$ref":"https://invalid.example/schema.json"}"""));

        Assert.NotNull(error);
        Assert.Contains("reference", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Compiles the generated model, reads the sample into it, and returns what it writes back.</summary>
    /// <param name="schema">The JSON Schema to generate code from.</param>
    /// <param name="sample">A JSON document that the schema accepts.</param>
    /// <param name="rootPropertyName">A JSON property name found only on the generated root class.</param>
    private static JsonElement RoundTripThroughGeneratedModel(string schema, string sample, string rootPropertyName)
    {
        var code = JsonSchemaOperations.ToCSharp(schema);
        using var assemblyStream = new MemoryStream();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "Briareus.GeneratedCode.Sample",
            [CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.CSharp15))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var result = compilation.Emit(assemblyStream);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        assemblyStream.Position = 0;
        var loadContext = new AssemblyLoadContext("Generated model test", isCollectible: true);
        try
        {
            var model = Assert.Single(loadContext.LoadFromStream(assemblyStream).GetExportedTypes(), type =>
                type.GetProperties().Any(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == rootPropertyName));
            var instance = JsonSerializer.Deserialize(sample, model);

            return JsonSerializer.SerializeToElement(instance, model).Clone();
        }
        finally
        {
            loadContext.Unload();
        }
    }
}
