namespace Briareus.JsonSchema.Core;

/// <summary>Contains formatted JSON, the inferred schema, or a problem to show in the editor.</summary>
/// <param name="FormattedJson">The readable JSON, or null if the source is blank or invalid or the formatted text would exceed the document limit.</param>
/// <param name="Schema">The inferred schema, or null if the source is blank or invalid.</param>
/// <param name="Diagnostic">The first detected problem, or null for a valid or blank document.</param>
public sealed record JsonEditorAnalysis(string? FormattedJson, string? Schema, JsonEditorDiagnostic? Diagnostic);
