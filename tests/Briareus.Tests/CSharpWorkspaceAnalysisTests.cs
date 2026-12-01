using System.Globalization;
using System.Text.Json;
using Briareus.JsonSchema.Core;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises the shared Roslyn workspace used by source editing and schema generation.</summary>
public sealed class CSharpWorkspaceAnalysisTests
{
    /// <summary>Reports a syntax error without throwing and lets a corrected snapshot generate output.</summary>
    [Fact]
    public void AnalyzeCSharp_ReportsSyntaxErrorAndRegeneratesFromCorrection()
    {
        const string invalidSource = "public sealed class Model { public int Count { get; init; } = ; }";
        var sources = new Dictionary<string, string> { ["Model.cs"] = invalidSource };
        var invalid = JsonSchemaOperations.AnalyzeCSharp(sources);

        var error = Assert.Single(invalid.Diagnostics, item => item.Code == "CS1525");
        Assert.Equal("Model.cs", error.SourcePath);
        Assert.Equal(invalidSource.LastIndexOf(';'), error.Offset);
        Assert.Equal(";", invalidSource.Substring(error.Offset, error.Length));
        Assert.Equal(1, error.Line);
        Assert.Equal(error.Offset + 1, error.Column);
        Assert.Empty(invalid.RootTypes);
        Assert.Throws<FormatException>(() => invalid.Generate());
        var legacyError = Assert.Throws<FormatException>(() => JsonSchemaOperations.ListCSharpTypes(sources));
        Assert.StartsWith("C# source could not be analyzed.", legacyError.Message, StringComparison.Ordinal);

        sources["Model.cs"] = invalidSource.Replace("= ;", "= 3;", StringComparison.Ordinal);
        var valid = JsonSchemaOperations.AnalyzeCSharp(sources);

        Assert.Equal(new[] { "Model" }, valid.RootTypes);
        Assert.Empty(valid.Diagnostics);
        Assert.Equal(0, valid.DiagnosticCount);
        Assert.Equal(JsonSchemaOperations.FromCSharp(sources), valid.Generate());
    }

    /// <summary>Keeps an EOF insertion diagnostic at the end of the editor buffer.</summary>
    [Fact]
    public void AnalyzeCSharp_ReportsMissingTokenAtEndOfFile()
    {
        const string source = "public sealed class Model {";
        var analysis = JsonSchemaOperations.AnalyzeCSharp(new Dictionary<string, string> { ["Model.cs"] = source });

        var error = Assert.Single(analysis.Diagnostics, item => item.Code == "CS1513");
        Assert.Equal(source.Length, error.Offset);
        Assert.Equal(0, error.Length);
        Assert.Equal(1, error.Line);
        Assert.Equal(source.Length + 1, error.Column);
    }

    /// <summary>Takes physical positions in UTF-16 even when a source directive changes displayed compiler coordinates.</summary>
    [Fact]
    public void AnalyzeCSharp_UsesPhysicalFileLineAndUtf16Column()
    {
        const string source = """
            #line 400 "virtual.cs"
            public sealed class Model { public string Text { get; init; } = "📚"; public int Count { get; init; } = ; }
            """;
        var analysis = JsonSchemaOperations.AnalyzeCSharp(new Dictionary<string, string> { ["Editing.cs"] = source });
        var error = Assert.Single(analysis.Diagnostics, item => item.Code == "CS1525");

        Assert.Equal("Editing.cs", error.SourcePath);
        Assert.Equal(2, error.Line);
        Assert.Equal(source.LastIndexOf(';') - source.IndexOf('\n'), error.Column);
        Assert.Equal(source.LastIndexOf(';'), error.Offset);
        Assert.DoesNotContain("virtual.cs", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Reports declaration errors against their original files in stable order.</summary>
    [Fact]
    public void AnalyzeCSharp_ReportsDeclarationErrorsInSourceOrder()
    {
        const string source = "public sealed class Model { public UnknownType Value { get; init; } }";
        var analysis = JsonSchemaOperations.AnalyzeCSharp(new Dictionary<string, string>
        {
            ["Zebra.cs"] = source.Replace("Model", "Zebra", StringComparison.Ordinal),
            ["Alpha.cs"] = source.Replace("Model", "Alpha", StringComparison.Ordinal)
        });

        Assert.Equal(2, analysis.DiagnosticCount);
        Assert.Equal(new[] { "Alpha.cs", "Zebra.cs" }, analysis.Diagnostics.Select(error => error.SourcePath));
        Assert.All(analysis.Diagnostics, error =>
        {
            Assert.Equal("CS0246", error.Code);
            Assert.Equal("UnknownType", source.Substring(error.Offset, error.Length));
        });
    }

    /// <summary>Uses one independent snapshot to discover related files and generate compatible schema output.</summary>
    [Fact]
    public void AnalyzeCSharp_ReusesCrossFileDeclarationsFromSnapshot()
    {
        var sources = new Dictionary<string, string>
        {
            ["Order.cs"] = "namespace Sample; public sealed class Order { public required Item Value { get; init; } }",
            ["Item.cs"] = "namespace Sample; public sealed class Item { public int Count { get; init; } }"
        };
        var analysis = JsonSchemaOperations.AnalyzeCSharp(sources);
        var expected = JsonSchemaOperations.FromCSharp(sources, "Sample.Order");
        sources.Clear();

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(new[] { "Sample.Order", "Sample.Item" }, analysis.RootTypes);
        Assert.Equal(expected, analysis.Generate());
        Assert.Equal(expected, analysis.Generate("global::Sample.Order"));
        using var document = JsonDocument.Parse(analysis.Generate("Sample.Item").Schema);
        Assert.Equal("Item", document.RootElement.GetProperty("title").GetString());
    }

    /// <summary>Keeps schema analysis focused on declarations while still parsing the complete source.</summary>
    [Fact]
    public void AnalyzeCSharp_DoesNotBindMethodBodies()
    {
        var sources = new Dictionary<string, string>
        {
            ["Model.cs"] = "public sealed class Model { public int Count { get; init; } public int GetCount() => UnknownMethod(); }"
        };

        var analysis = JsonSchemaOperations.AnalyzeCSharp(sources);

        Assert.Empty(analysis.Diagnostics);
        Assert.Equal(new[] { "Model" }, analysis.RootTypes);
        Assert.Equal(JsonSchemaOperations.FromCSharp(sources), analysis.Generate());
    }

    /// <summary>Allows the editor to start empty without changing the original empty-import contract.</summary>
    [Fact]
    public void AnalyzeCSharp_AllowsEmptyWorkspace()
    {
        var sources = new Dictionary<string, string>();
        var analysis = JsonSchemaOperations.AnalyzeCSharp(sources);

        Assert.Empty(analysis.Diagnostics);
        Assert.Empty(analysis.RootTypes);
        Assert.Throws<FormatException>(() => analysis.Generate());
        Assert.Throws<ArgumentException>("sources", () => JsonSchemaOperations.ListCSharpTypes(sources));
        Assert.Throws<ArgumentException>("sources", () => JsonSchemaOperations.FromCSharp(sources));
    }

    /// <summary>Caps reported adornments without losing the total count of compiler diagnostics.</summary>
    [Fact]
    public void AnalyzeCSharp_BoundsLargeDiagnosticLists()
    {
        var sources = Enumerable.Range(1, 105).ToDictionary(
            index => "Source" + index.ToString("D3", CultureInfo.InvariantCulture) + ".cs",
            index => $"public sealed class Model{index} {{ public int Count {{ get; init; }} = ; }}");
        var analysis = JsonSchemaOperations.AnalyzeCSharp(sources);

        Assert.Equal(105, analysis.DiagnosticCount);
        Assert.Equal(100, analysis.Diagnostics.Count);
        Assert.Equal("Source001.cs", analysis.Diagnostics[0].SourcePath);
        Assert.Equal("Source100.cs", analysis.Diagnostics[^1].SourcePath);
    }

    /// <summary>Honors cancellation before parsing the next workspace snapshot.</summary>
    [Fact]
    public void AnalyzeCSharp_ThrowsForCancellation()
    {
        var sources = new Dictionary<string, string> { ["Model.cs"] = "public sealed class Model { }" };
        var cancelled = new CancellationToken(canceled: true);

        Assert.Throws<OperationCanceledException>(() => JsonSchemaOperations.AnalyzeCSharp(sources, cancelled));
    }
}
