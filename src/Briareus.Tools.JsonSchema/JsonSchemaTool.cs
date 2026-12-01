using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.JsonSchema;

/// <summary>Registers the JSON Schema workspace with the Briareus host.</summary>
public sealed class JsonSchemaTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "json-schema";

    /// <inheritdoc />
    public string Name => "JSON Schema";

    /// <inheritdoc />
    public string Description => "Infer schemas from JSON and convert between JSON Schema and C#.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new JsonSchemaView();
}
