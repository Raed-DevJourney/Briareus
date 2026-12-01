using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.Jwt;

/// <summary>Registers the local JWT workspace with the Briareus host.</summary>
public sealed class JwtViewerTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "jwt-viewer";

    /// <inheritdoc />
    public string Name => "JWT Viewer";

    /// <inheritdoc />
    public string Description => "Inspect the header and claims of a JSON Web Token locally.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new JwtViewerView();
}
