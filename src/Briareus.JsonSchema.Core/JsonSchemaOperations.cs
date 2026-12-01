using System.Text.Json;
using System.Text.Json.Nodes;

namespace Briareus.JsonSchema.Core;

/// <summary>Builds and reads JSON Schemas for source files and example data.</summary>
public static class JsonSchemaOperations
{
    /// <summary>The dialect written by the inference and source analysis workflows.</summary>
    internal const string Draft = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>Limits nesting in the user inputs and serializer.</summary>
    internal const int MaximumDepth = 128;

    private static readonly JsonSerializerOptions WriterOptions = new(JsonSerializerOptions.Default)
    {
        WriteIndented = true,
        MaxDepth = MaximumDepth * 3
    };

    /// <summary>Infers a Draft 2020-12 JSON Schema from one example JSON document.</summary>
    /// <param name="json">The example JSON document.</param>
    /// <returns>The inferred schema as formatted JSON.</returns>
    public static string Infer(string json)
    {
        using var document = Parse(json);
        return Infer(document.RootElement);
    }

    /// <summary>Infers a schema from an already validated JSON example.</summary>
    internal static string Infer(JsonElement example)
    {
        var root = new JsonObject { ["$schema"] = Draft };
        foreach (var keyword in JsonExampleInference.Infer([example]))
        {
            root.Add(keyword.Key, keyword.Value?.DeepClone());
        }

        return Format(root);
    }

    /// <summary>Finds eligible root types declared by the supplied C# files.</summary>
    /// <param name="sources">Source texts indexed by their file paths.</param>
    /// <returns>Qualified root type names in default selection order.</returns>
    public static IReadOnlyList<string> ListCSharpTypes(IReadOnlyDictionary<string, string> sources) =>
        CSharpSourceAnalysis.Create(sources).ListTypes();

    /// <summary>Inspects the current C# workspace and reports syntax and declaration errors, with reusable symbols for generation.</summary>
    /// <param name="sources">Source texts indexed by their editor keys or file paths.</param>
    /// <param name="cancellationToken">The cancellation request for the editor analysis.</param>
    /// <returns>The candidate root types and errors for the current snapshot.</returns>
    public static CSharpWorkspaceAnalysis AnalyzeCSharp(
        IReadOnlyDictionary<string, string> sources,
        CancellationToken cancellationToken = default) => new(CSharpSourceAnalysis.Inspect(sources, cancellationToken));

    /// <summary>Reads C# DTOs statically and generates a schema and an editable example.</summary>
    /// <param name="sources">Source texts indexed by their file paths.</param>
    /// <param name="rootType">An optional qualified root type name from <see cref="ListCSharpTypes"/>.</param>
    /// <returns>The schema and the example JSON document.</returns>
    public static CSharpSchemaResult FromCSharp(IReadOnlyDictionary<string, string> sources, string? rootType = null) =>
        new CSharpSchemaInference().Infer(CSharpSourceAnalysis.Create(sources).FindRoot(rootType));

    /// <summary>Generates a C# model from the structural keywords of a JSON Schema.</summary>
    /// <param name="schema">The JSON Schema document.</param>
    /// <returns>The generated C# source.</returns>
    public static string ToCSharp(string schema)
    {
        using var document = Parse(schema);
        return new CSharpModelGenerator(document.RootElement).Generate();
    }

    /// <summary>Parses strict JSON with the shared input nesting limit.</summary>
    internal static JsonDocument Parse(string json) =>
        JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth, AllowDuplicateProperties = false });

    /// <summary>Writes generated JSON with uniform indentation.</summary>
    internal static string Format(JsonNode? node) => node?.ToJsonString(WriterOptions) ?? "null";
}
