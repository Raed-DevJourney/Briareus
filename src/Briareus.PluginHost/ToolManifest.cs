using System.IO;
using System.Text.Json;

namespace Briareus.PluginHost;

/// <summary>Declares where the entry point of an explicitly installed tool can be found.</summary>
/// <param name="Id">The stable package identifier.</param>
/// <param name="AssemblyName">The filename of the managed tool assembly.</param>
/// <param name="EntryType">The qualified name of the public tool class.</param>
internal sealed record ToolManifest(string Id, string AssemblyName, string EntryType)
{
    /// <summary>Reads and validates the local package manifest.</summary>
    internal static ToolManifest Read(string directory)
    {
        const int maximumManifestSize = 32 * 1024;
        var manifestPath = PackagePaths.CheckFile(directory, Path.Combine(directory, "tool.json"));
        using var stream = File.OpenRead(manifestPath);
        if (stream.Length > maximumManifestSize)
        {
            throw new InvalidDataException("The tool manifest exceeds the 32 KB limit.");
        }

        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The tool manifest must be a JSON object.");
        }

        var id = GetString(root, "id");
        var assemblyName = GetString(root, "assembly");
        var entryType = GetString(root, "entryType");

        if (id.Length > 64 || !char.IsAsciiLetterLower(id[0]) ||
            id.Any(character => !char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '-'))
        {
            throw new InvalidDataException("The tool ID must start with a lowercase letter and use only lowercase ASCII letters, digits and hyphens.");
        }

        if (assemblyName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !string.Equals(Path.GetExtension(assemblyName), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The tool assembly must be a DLL filename within the package directory.");
        }

        return new ToolManifest(id, assemblyName, entryType);
    }

    /// <summary>Reads one required string without accepting duplicate manifest fields.</summary>
    private static string GetString(JsonElement root, string name)
    {
        string? value = null;
        var found = false;
        foreach (var property in root.EnumerateObject())
        {
            if (!property.NameEquals(name))
            {
                continue;
            }

            if (found || property.Value.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException($"The tool manifest must contain one string property named '{name}'.");
            }

            found = true;
            value = property.Value.GetString();
        }

        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidDataException($"The tool manifest requires a non-empty '{name}' property.")
            : value;
    }
}
