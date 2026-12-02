using System.Text.Json;
using Briareus.Tools.GuidGenerator;
using Xunit;

namespace Briareus.Tests;

/// <summary>Checks the generated identifier fields and export contract.</summary>
public sealed class GuidBatchTests
{
    /// <summary>Verifies unique identifiers with the selected standard version and variant bits.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    public void Generate_UsesRequestedVersionAndVariant(int version)
    {
        var values = GuidBatch.Generate(32, version);

        Assert.Equal(32, values.Distinct().Count());
        foreach (var value in values)
        {
            var identifier = value.ToString("D");
            Assert.Equal((char)('0' + version), identifier[14]);
            Assert.Contains(identifier[19], "89ab");
        }
    }

    /// <summary>Verifies that output modes preserve the same batch and respect representation and case.</summary>
    [Fact]
    public void Render_PreservesValuesAcrossFormattingChanges()
    {
        var first = Guid.Parse("f81d4fae-7dec-41d0-a765-00a0c91e6bf6");
        var second = Guid.Parse("01890a5f-9999-7cc3-98c3-21a012ff9f01");
        var values = new[] { first, second };

        var lines = GuidBatch.Render(values, "D", false, false).Split(Environment.NewLine);
        Assert.Equal(values, lines.Select(Guid.Parse).ToArray());
        var json = GuidBatch.Render(values, "N", true, true);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("F81D4FAE7DEC41D0A76500A0C91E6BF6", document.RootElement[0].GetString());
        Assert.Equal(second, Guid.ParseExact(document.RootElement[1].GetString()!, "N"));
    }

    /// <summary>Verifies that uppercase output keeps the lowercase 0x prefixes of the hex-field representation.</summary>
    [Fact]
    public void Render_UppercaseHexFieldsKeepLowercasePrefixes()
    {
        var value = Guid.Parse("f81d4fae-7dec-41d0-a765-00a0c91e6bf6");

        var rendered = GuidBatch.Render([value], "X", uppercase: true, json: false);

        Assert.Equal("{0xF81D4FAE,0x7DEC,0x41D0,{0xA7,0x65,0x00,0xA0,0xC9,0x1E,0x6B,0xF6}}", rendered);
        Assert.Equal(value, Guid.ParseExact(rendered, "X"));
    }

    /// <summary>Rejects unsupported batch sizes and versions.</summary>
    [Theory]
    [InlineData(0, 4)]
    [InlineData(10_001, 7)]
    [InlineData(1, 5)]
    public void Generate_RejectsUnsupportedOptions(int count, int version) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GuidBatch.Generate(count, version));
}
