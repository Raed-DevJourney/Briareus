using System.Windows;

namespace Briareus.Contracts;

/// <summary>Supplies a tool and its WPF workspace to the Briareus host.</summary>
/// <remarks>A tool can use the host's theme resources and owns the behavior of its workspace.</remarks>
public interface IDeveloperTool
{
    /// <summary>Gets the stable package identifier declared in the manifest.</summary>
    string Id { get; }

    /// <summary>Gets the human-readable name displayed in the tool list.</summary>
    string Name { get; }

    /// <summary>Gets the short description displayed when browsing tools.</summary>
    string Description { get; }

    /// <summary>Creates the workspace on the host's UI dispatcher.</summary>
    /// <returns>The independent WPF element displayed in the workspace.</returns>
    FrameworkElement CreateView();
}
