namespace Briareus.JsonSchema.Core;

/// <summary>Holds the compiler results for one snapshot of the C# source workspace.</summary>
public sealed class CSharpWorkspaceAnalysis
{
    private readonly CSharpSourceAnalysis analysis;

    /// <summary>Wraps compiler results for reuse by the editor and schema generation.</summary>
    internal CSharpWorkspaceAnalysis(CSharpSourceAnalysis analysis)
    {
        this.analysis = analysis;
        RootTypes = Array.AsReadOnly(analysis.ListTypes());
    }

    /// <summary>Gets the qualified root types in selection order. A workspace with compiler errors has no selectable types.</summary>
    public IReadOnlyList<string> RootTypes { get; }

    /// <summary>Gets the syntax and declaration errors, capped and sorted by source key and position.</summary>
    public IReadOnlyList<CSharpSourceDiagnostic> Diagnostics => analysis.Diagnostics;

    /// <summary>Gets the total number of distinct compiler errors, including those outside the displayed list.</summary>
    public int DiagnosticCount => analysis.DiagnosticCount;

    /// <summary>Generates a schema and sample JSON using the symbols from this snapshot.</summary>
    /// <param name="rootType">A qualified root type name, or null to select the first eligible type.</param>
    /// <returns>The generated schema and sample JSON.</returns>
    /// <exception cref="FormatException">The workspace has compiler errors or no eligible type.</exception>
    public CSharpSchemaResult Generate(string? rootType = null)
    {
        analysis.ThrowIfInvalid();
        return new CSharpSchemaInference().Infer(analysis.FindRoot(rootType));
    }
}
