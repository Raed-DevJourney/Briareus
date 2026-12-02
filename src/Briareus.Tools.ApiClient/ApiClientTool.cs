using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.ApiClient;

/// <summary>Registers the local HTTP workspace with Briareus.</summary>
public sealed class ApiClientTool : IDeveloperTool
{
    /// <summary>Gets the stable API Client package identifier.</summary>
    public string Id => "api-client";

    /// <summary>Gets the tool name used in navigation.</summary>
    public string Name => "API Client";

    /// <summary>Gets the short summary used by the plugin catalog.</summary>
    public string Description => "Compose HTTP and GraphQL requests and inspect responses using local drafts.";

    /// <summary>Creates a standalone workspace for the host.</summary>
    public FrameworkElement CreateView() => new ApiClientView();
}
