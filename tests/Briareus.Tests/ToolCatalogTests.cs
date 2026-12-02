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

    /// <summary>Offers the guide a package ships beside its manifest, keyed by the tool's identifier.</summary>
    [Fact]
    public void Discover_ReadsTheGuideShippedWithAPackage()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "PluginCatalogTestData", Guid.NewGuid().ToString("N"));
        PrepareValidPackage(root);
        File.WriteAllText(Path.Combine(root, "fixture-tool", "help.md"), "# Fixture tool\n\nHow to use the fixture, in Français.\n");

        var discovered = ToolCatalog.Discover(root);

        Assert.Single(discovered.Tools);
        Assert.Empty(discovered.Diagnostics);
        Assert.Equal("# Fixture tool\n\nHow to use the fixture, in Français.\n", discovered.Guides["fixture-tool"]);
    }

    /// <summary>Loads a tool that has no guide, and one whose guide is unreadable, and reports only the unreadable guide.</summary>
    [Fact]
    public void Discover_KeepsAToolWhoseGuideIsMissingOrUnreadable()
    {
        var workingDirectory = Path.Combine(AppContext.BaseDirectory, "PluginCatalogTestData", Guid.NewGuid().ToString("N"));
        var withoutGuide = Path.Combine(workingDirectory, "none");
        var oversized = Path.Combine(workingDirectory, "oversized");
        var malformed = Path.Combine(workingDirectory, "malformed");
        PrepareValidPackage(withoutGuide);
        PrepareValidPackage(oversized);
        PrepareValidPackage(malformed);
        File.WriteAllText(Path.Combine(oversized, "fixture-tool", "help.md"), new string('a', 600 * 1024));
        File.WriteAllBytes(Path.Combine(malformed, "fixture-tool", "help.md"), [0x23, 0x20, 0xFF, 0xFE]);

        var missing = ToolCatalog.Discover(withoutGuide);
        var tooLarge = ToolCatalog.Discover(oversized);
        var notText = ToolCatalog.Discover(malformed);

        Assert.Single(missing.Tools);
        Assert.Empty(missing.Guides);
        Assert.Empty(missing.Diagnostics);
        Assert.Single(tooLarge.Tools);
        Assert.Empty(tooLarge.Guides);
        Assert.Contains("help.md", Assert.Single(tooLarge.Diagnostics).Message, StringComparison.Ordinal);
        Assert.Single(notText.Tools);
        Assert.Empty(notText.Guides);
        Assert.Contains("UTF-8", Assert.Single(notText.Diagnostics).Message, StringComparison.Ordinal);
    }

    /// <summary>Enforces the actual read-byte limit without asking a forward-only stream for its length.</summary>
    [Fact]
    public void GuideReader_BoundsNonSeekableStreams()
    {
        using var permitted = new ForwardOnlyStream(new byte[512 * 1024]);
        using var oversized = new ForwardOnlyStream(new byte[512 * 1024 + 1]);

        Assert.Equal(512 * 1024, ToolGuide.ReadBounded(permitted).Length);
        Assert.Throws<InvalidDataException>(() => ToolGuide.ReadBounded(oversized));
    }

    /// <summary>Strips a single UTF-8 BOM without silently removing additional characters from a guide.</summary>
    [Fact]
    public void GuideReader_StripsOnlyOneBom()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "PluginCatalogTestData", Guid.NewGuid().ToString("N"));
        PrepareValidPackage(root);
        File.WriteAllBytes(Path.Combine(root, "fixture-tool", "help.md"),
            System.Text.Encoding.UTF8.GetBytes("\uFEFF\uFEFF# Fixture tool"));

        Assert.Equal("\uFEFF# Fixture tool", ToolGuide.Read(Path.Combine(root, "fixture-tool")));
    }

    /// <summary>A read-only test stream whose size and position cannot be queried.</summary>
    private sealed class ForwardOnlyStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);
        /// <inheritdoc />
        public override bool CanRead => true;
        /// <inheritdoc />
        public override bool CanSeek => false;
        /// <inheritdoc />
        public override bool CanWrite => false;
        /// <inheritdoc />
        public override long Length => throw new NotSupportedException();
        /// <inheritdoc />
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        /// <inheritdoc />
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        /// <inheritdoc />
        public override void Flush() => throw new NotSupportedException();
        /// <inheritdoc />
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <inheritdoc />
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <inheritdoc />
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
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
