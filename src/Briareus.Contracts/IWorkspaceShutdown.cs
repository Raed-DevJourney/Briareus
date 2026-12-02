namespace Briareus.Contracts;

/// <summary>Lets a workspace release resources before the main window completes an accepted close.</summary>
public interface IWorkspaceShutdown
{
    /// <summary>Gets whether the workspace currently owns work or resources that require shutdown.</summary>
    bool RequiresShutdown { get; }

    /// <summary>Stops active work and releases resources before the host closes.</summary>
    Task ShutdownAsync();
}
