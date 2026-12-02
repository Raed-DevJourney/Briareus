using System.IO;
using System.Text;
using Briareus.Tools.YamlEditor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the native YAML editor's local file round trips and save failure behavior.</summary>
public sealed class YamlEditorFileTests
{
    /// <summary>Preserves comments, mixed line endings, Unicode, and the original UTF-8 marker choice.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAndWrite_PreserveSourceBytes(bool includeMark)
    {
        var directory = Directory.CreateTempSubdirectory("Briareus-YamlTest-");
        try
        {
            const string source = "# café\r\nsettings:\n  active: true\r\n";
            var encoding = new UTF8Encoding(includeMark);
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(source)).ToArray();
            var input = Path.Combine(directory.FullName, "input.yaml");
            var output = Path.Combine(directory.FullName, "output.yml");
            await File.WriteAllBytesAsync(input, bytes);

            var loaded = await YamlEditorFiles.ReadAsync(input);
            Assert.Equal(source, loaded.Text);
            Assert.Equal(includeMark, loaded.HasUtf8Bom);
            await YamlEditorFiles.WriteAsync(output, loaded.Text, loaded.HasUtf8Bom);

            Assert.Equal(bytes, await File.ReadAllBytesAsync(output));
            Assert.Empty(directory.EnumerateFiles("*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Retains the last saved file if new text cannot be encoded.</summary>
    [Fact]
    public async Task Write_InvalidUnicodeRetainsExistingFile()
    {
        var directory = Directory.CreateTempSubdirectory("Briareus-YamlTest-");
        try
        {
            const string original = "enabled: true\n";
            var path = Path.Combine(directory.FullName, "existing.yaml");
            await File.WriteAllTextAsync(path, original);

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                YamlEditorFiles.WriteAsync(path, "invalid: \uD800", hasUtf8Bom: false));

            Assert.Equal(original, await File.ReadAllTextAsync(path));
            Assert.Empty(directory.EnumerateFiles("*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
