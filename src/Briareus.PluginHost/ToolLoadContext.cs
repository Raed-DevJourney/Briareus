using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Briareus.Contracts;

namespace Briareus.PluginHost;

/// <summary>Separates package dependencies while preserving the shared WPF contract identity.</summary>
/// <param name="assemblyPath">The validated path to the plugin entry assembly.</param>
internal sealed class ToolLoadContext(string assemblyPath) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(assemblyPath))
{
    private static readonly Assembly SharedContract = typeof(IDeveloperTool).Assembly;
    private static readonly AssemblyName SharedContractName = SharedContract.GetName();
    private readonly AssemblyDependencyResolver resolver = new(assemblyPath);
    private readonly string packageDirectory = Path.GetDirectoryName(assemblyPath)!;

    /// <summary>Returns the common contract or resolves a managed dependency in this tool package.</summary>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (string.Equals(assemblyName.Name, SharedContractName.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (assemblyName.Version is { } version && version.Major != SharedContractName.Version?.Major)
            {
                throw new FileLoadException($"The tool requires a different major version of {SharedContractName.Name}.");
            }

            return SharedContract;
        }

        var path = resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(PackagePaths.CheckFile(packageDirectory, path));
    }

    /// <summary>Resolves a packaged native dependency or defers to the runtime's standard system lookup.</summary>
    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? nint.Zero : LoadUnmanagedDllFromPath(PackagePaths.CheckFile(packageDirectory, path));
    }
}
