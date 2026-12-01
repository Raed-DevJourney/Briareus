namespace Briareus.PluginHost;

/// <summary>Describes a package or package directory that the host could not load.</summary>
public sealed record ToolDiagnostic
{
    /// <summary>Creates a discovery or activation diagnostic.</summary>
    public ToolDiagnostic(string packagePath, string message)
    {
        PackagePath = packagePath;
        Message = message;
    }

    /// <summary>Gets the path to the affected package or directory.</summary>
    public string PackagePath { get; }

    /// <summary>Gets the reason the tool could not be loaded or activated.</summary>
    public string Message { get; }
}
