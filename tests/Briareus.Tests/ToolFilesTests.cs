using System.IO;
using System.Text;
using Briareus.Tools.JsonSchema;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises the file operations used by all three JSON Schema workflows.</summary>
public sealed class ToolFilesTests
{
    /// <summary>Verifies UTF-8 output, replacement of a previously saved file, and temporary file cleanup.</summary>
    [Fact]
    public async Task SaveTextAsync_ReplacesAnExistingExport()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusFiles-");
        try
        {
            var path = Path.Combine(directory.FullName, "data.json");
            await ToolFiles.SaveTextAsync(path, """{"id":1}""");
            const string edited = """{"name":"café"}""";
            await ToolFiles.SaveTextAsync(path, edited);

            Assert.Equal(Encoding.UTF8.GetBytes(edited), await File.ReadAllBytesAsync(path));
            Assert.Equal(edited, await ToolFiles.ReadTextAsync(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Verifies that selecting multiple source files preserves each source and its Unicode text.</summary>
    [Fact]
    public async Task ReadSourcesAsync_LoadsNewAndPreviouslySelectedSources()
    {
        var directory = Directory.CreateTempSubdirectory("BriareusFiles-");
        try
        {
            var first = Path.Combine(directory.FullName, "First.cs");
            var second = Path.Combine(directory.FullName, "Second.cs");
            const string firstText = "public class First { }";
            const string secondText = "public class Deuxième { }";
            await File.WriteAllTextAsync(first, firstText);
            await File.WriteAllTextAsync(second, secondText, Encoding.Unicode);

            var existing = await ToolFiles.ReadSourcesAsync([first], new Dictionary<string, string>());
            var combined = await ToolFiles.ReadSourcesAsync([second, first], existing);

            Assert.Equal(2, combined.Count);
            Assert.Equal(firstText, combined[first]);
            Assert.Equal(secondText, combined[second]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
