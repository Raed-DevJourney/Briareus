using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.GuidGenerator;

/// <summary>Registers the local GUID generation workspace.</summary>
public sealed class GuidGeneratorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "guid-generator";

    /// <inheritdoc />
    public string Name => "GUID Generator";

    /// <inheritdoc />
    public string Description => "Generate random or timestamp-based GUIDs and copy or save a formatted batch.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new GuidGeneratorView();
}
