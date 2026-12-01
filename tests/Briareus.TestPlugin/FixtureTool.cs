using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using Briareus.Contracts;

namespace Briareus.TestPlugin;

/// <summary>Represents a tool shipped independently of the desktop host.</summary>
public sealed class FixtureTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "fixture-tool";

    /// <inheritdoc />
    public string Name => "Fixture tool";

    /// <inheritdoc />
    public string Description => AssemblyLoadContext.GetLoadContext(typeof(FixtureTool).Assembly)!.Name ?? "Unnamed load context";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new TextBlock { Text = Name };
}
