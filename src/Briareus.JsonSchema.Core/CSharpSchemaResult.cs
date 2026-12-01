namespace Briareus.JsonSchema.Core;

/// <summary>The documents generated from a statically inspected C# type.</summary>
/// <param name="Schema">The generated Draft 2020-12 JSON Schema.</param>
/// <param name="Json">An editable example JSON document for that schema.</param>
public sealed record CSharpSchemaResult(string Schema, string Json);
