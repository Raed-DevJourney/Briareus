using System.IO;

namespace Briareus.PluginHost;

/// <summary>Checks that assemblies and manifests resolve to ordinary files within a local package.</summary>
internal static class PackagePaths
{
    /// <summary>Rejects a path on a mapped network drive or a UNC share.</summary>
    internal static void CheckLocalRoot(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network)
        {
            throw new InvalidDataException("Tool packages must be installed on a local drive.");
        }
    }

    /// <summary>Rejects a shortcut, junction or symbolic link as a source of tool content.</summary>
    internal static void CheckPath(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException("The tool package contains a linked file or directory.");
        }
    }

    /// <summary>Validates each path component below the package directory and returns the canonical filename.</summary>
    internal static string CheckFile(string directory, string path)
    {
        var fullPath = Path.GetFullPath(path);
        var relativePath = Path.GetRelativePath(directory, fullPath);
        if (Path.IsPathRooted(relativePath) || relativePath is "." or ".." ||
            relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new InvalidDataException("A tool attempted to resolve a file outside its package directory.");
        }

        var currentPath = directory;
        foreach (var component in relativePath.Split(Path.DirectorySeparatorChar))
        {
            currentPath = Path.Combine(currentPath, component);
            CheckPath(currentPath);
        }

        return fullPath;
    }
}
