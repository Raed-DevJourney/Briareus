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
                type.GetProperties().Any(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == "node-id"));
            var instance = JsonSerializer.Deserialize(sample, model);
            JsonElement serialized = JsonSerializer.SerializeToElement(instance, model);

            Assert.Equal(1, serialized.GetProperty("node-id").GetInt64());
            Assert.Equal("root", serialized.GetProperty("class").GetString());
            Assert.Equal(2, serialized.GetProperty("children")[0].GetProperty("node-id").GetInt64());
            Assert.Equal("leaf", serialized.GetProperty("children")[0].GetProperty("class").GetString());
        }
        finally
        {
            loadContext.Unload();
        }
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
}
