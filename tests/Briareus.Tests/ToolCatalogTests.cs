using System.IO;
using System.Runtime.Loader;
using Briareus.Contracts;
using Briareus.PluginHost;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises plugin discovery with a tool built independently of the host.</summary>
public sealed class ToolCatalogTests
{
    /// <summary>Verifies local discovery, shared contract identity, and isolated plugin load context.</summary>
    [Fact]
    public void Discover_LoadsIndependentPackageAndRejectsTraversalAndDuplicates()
    {
        var workingDirectory = Path.Combine(AppContext.BaseDirectory, "PluginCatalogTestData", Guid.NewGuid().ToString("N"));
        var firstRoot = Path.Combine(workingDirectory, "first");
        var secondRoot = Path.Combine(workingDirectory, "second");
        PrepareValidPackage(firstRoot);
        PrepareValidPackage(secondRoot);
        var invalidPackage = Directory.CreateDirectory(Path.Combine(firstRoot, "invalid"));
        File.WriteAllText(Path.Combine(invalidPackage.FullName, "tool.json"), """
            {"id":"invalid-tool", "assembly":"../Briareus.TestPlugin.dll", "entryType":"Briareus.TestPlugin.FixtureTool"}
            """);

        var discovered = ToolCatalog.Discover(firstRoot, secondRoot);

        var tool = Assert.Single(discovered.Tools);
        Assert.Equal("fixture-tool", tool.Id);
        Assert.Equal("Fixture tool", tool.Name);
        Assert.Equal("Briareus.TestPlugin", tool.Description);
        Assert.Equal(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(typeof(IDeveloperTool).Assembly));
        Assert.Contains(discovered.Diagnostics, entry => entry.PackagePath == invalidPackage.FullName);
        Assert.Contains(discovered.Diagnostics, entry => entry.Message.Contains("fixture-tool", StringComparison.Ordinal));
    }

    /// <summary>Copies the fixture assembly and adds the package manifest to a discovery root.</summary>
    private static void PrepareValidPackage(string root)
    {
        var package = Directory.CreateDirectory(Path.Combine(root, "fixture-tool"));
        foreach (var path in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "PluginFixtures")))
        {
            File.Copy(path, Path.Combine(package.FullName, Path.GetFileName(path)));
        }

        File.WriteAllText(Path.Combine(package.FullName, "tool.json"), """
            {"id":"fixture-tool", "assembly":"Briareus.TestPlugin.dll", "entryType":"Briareus.TestPlugin.FixtureTool"}
            """);
    }
}
