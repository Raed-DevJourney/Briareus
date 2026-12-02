using System.IO;
using System.Reflection;
using Briareus.Contracts;

namespace Briareus.PluginHost;

/// <summary>Contains the tools and diagnostics found while scanning the host's configured package directories.</summary>
public sealed class ToolCatalog
{
    /// <summary>Stores immutable snapshots of the discovery results.</summary>
    private ToolCatalog(List<IDeveloperTool> tools, List<ToolDiagnostic> diagnostics, Dictionary<string, string> guides)
    {
        Tools = tools.AsReadOnly();
        Diagnostics = diagnostics.AsReadOnly();
        Guides = guides.AsReadOnly();
    }

    /// <summary>Gets the successfully loaded tools ordered by name.</summary>
    public IReadOnlyList<IDeveloperTool> Tools { get; }

    /// <summary>Gets discovery failures that the host can show without disabling other packages.</summary>
    public IReadOnlyList<ToolDiagnostic> Diagnostics { get; }

    /// <summary>Gets the usage guide each tool package supplied, as Markdown keyed by tool identifier.</summary>
    /// <remarks>A tool without a guide has no entry. The text is untrusted data for display only.</remarks>
    public IReadOnlyDictionary<string, string> Guides { get; }

    /// <summary>Discovers explicitly installed local tool packages. Preceding roots take priority for duplicate IDs.</summary>
    /// <param name="packageRoots">Trusted plugin installation directories in priority order.</param>
    /// <returns>The tools and discovery diagnostics.</returns>
    /// <remarks>Tool declarations activate trusted code in the host process.</remarks>
    public static ToolCatalog Discover(params string[] packageRoots)
    {
        ArgumentNullException.ThrowIfNull(packageRoots);

        var tools = new List<IDeveloperTool>();
        var diagnostics = new List<ToolDiagnostic>();
        var guides = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var root in packageRoots)
        {
            try
            {
                DiscoverRoot(root, tools, diagnostics, guides);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Add(new ToolDiagnostic(root, exception.GetBaseException().Message));
            }
        }

        tools.Sort((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name));
        return new ToolCatalog(tools, diagnostics, guides);
    }

    /// <summary>Processes package directories independently so a failure remains local to its package.</summary>
    private static void DiscoverRoot(
        string path,
        List<IDeveloperTool> tools,
        List<ToolDiagnostic> diagnostics,
        Dictionary<string, string> guides)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = Path.GetFullPath(path);
        PackagePaths.CheckLocalRoot(root);
        if (!Directory.Exists(root))
        {
            return;
        }

        PackagePaths.CheckPath(root);
        foreach (var directory in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                PackagePaths.CheckPath(directory);
                var manifest = ToolManifest.Read(directory);
                if (tools.Any(loaded => loaded.Id == manifest.Id))
                {
                    throw new InvalidDataException($"Another installed tool already uses the ID '{manifest.Id}'.");
                }

                tools.Add(LoadTool(directory, manifest));
                ReadGuide(directory, manifest.Id, guides, diagnostics);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Add(new ToolDiagnostic(directory, exception.GetBaseException().Message));
            }
        }
    }

    /// <summary>Reads a loaded tool's optional guide. A guide that cannot be read is reported and the tool stays available.</summary>
    private static void ReadGuide(
        string directory,
        string toolId,
        Dictionary<string, string> guides,
        List<ToolDiagnostic> diagnostics)
    {
        try
        {
            if (ToolGuide.Read(directory) is { } guide)
            {
                guides.Add(toolId, guide);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            diagnostics.Add(new ToolDiagnostic(directory, exception.Message));
        }
    }

    /// <summary>Creates the declared tool, verifies its contract and snapshots its metadata.</summary>
    private static IDeveloperTool LoadTool(string directory, ToolManifest manifest)
    {
        var assemblyPath = PackagePaths.CheckFile(directory, Path.Combine(directory, manifest.AssemblyName));
        var dependenciesPath = Path.ChangeExtension(assemblyPath, ".deps.json");
        if (File.Exists(dependenciesPath))
        {
            PackagePaths.CheckFile(directory, dependenciesPath);
        }

        var context = new ToolLoadContext(assemblyPath);
        var assembly = context.LoadFromAssemblyPath(assemblyPath);
        var type = assembly.GetType(manifest.EntryType, throwOnError: true)!;
        if (type.Assembly != assembly || !type.IsClass || !type.IsVisible || type.IsAbstract || type.ContainsGenericParameters ||
            !typeof(IDeveloperTool).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new InvalidDataException("The declared tool class must be public, implement IDeveloperTool and have a public parameterless constructor.");
        }

        var tool = (IDeveloperTool)Activator.CreateInstance(type)!;
        if (!string.Equals(tool.Id, manifest.Id, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The tool ID differs from the ID declared in its manifest.");
        }

        var name = tool.Name;
        var description = tool.Description;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(description))
        {
            throw new InvalidDataException("The tool must supply a display name and description.");
        }

        return new LoadedTool(manifest.Id, name, description, tool);
    }

    /// <summary>Captures the validated metadata and invokes the tool when the host requests a workspace.</summary>
    /// <param name="Id">The stable tool identifier.</param>
    /// <param name="Name">The tool's display name.</param>
    /// <param name="Description">The tool's description.</param>
    /// <param name="Tool">The underlying tool instance.</param>
    private sealed record LoadedTool(string Id, string Name, string Description, IDeveloperTool Tool) : IDeveloperTool
    {
        /// <summary>Creates the tool's workspace on the UI dispatcher.</summary>
        public System.Windows.FrameworkElement CreateView() => Tool.CreateView();
    }
}
