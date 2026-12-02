using System.IO;
using System.Text.Json;
using Briareus.Tools.DevUi;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies the credential-free settings format and private startup message.</summary>
public sealed class DevUiProfileTests
{
    /// <summary>Checks that the local demo needs no endpoint or cloud credentials.</summary>
    [Fact]
    public void MockProfileStartsWithoutCloudConfiguration()
    {
        var profile = new DevUiProfile();
        profile.Validate();
        using var document = JsonDocument.Parse(profile.CreateStartupMessage("session-sentinel", "unused-secret"));
        var root = document.RootElement;
        Assert.Equal("mock", root.GetProperty("provider").GetString());
        Assert.Equal("session-sentinel", root.GetProperty("sessionToken").GetString());
        Assert.False(root.TryGetProperty("endpoint", out _));
        Assert.False(root.TryGetProperty("apiKey", out _));
        Assert.True(root.GetProperty("enableResponseAssistant").GetBoolean());
    }

    /// <summary>Verifies that saved profiles exclude the runtime token and any API key.</summary>
    [Fact]
    public async Task ExportExcludesTheStartupCredential()
    {
        var profile = new DevUiProfile("openaiCompatible", "https://provider.example.test/v1", "example-model");
        using var wire = JsonDocument.Parse(profile.CreateStartupMessage("ephemeral-token", "model-credential"));
        Assert.Equal("model-credential", wire.RootElement.GetProperty("apiKey").GetString());
        var file = Path.GetTempFileName();
        try
        {
            await profile.SaveAsync(file, CancellationToken.None);
            var saved = await File.ReadAllTextAsync(file, CancellationToken.None);
            Assert.DoesNotContain("sessionToken", saved, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("apiKey", saved, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(profile, await DevUiProfile.OpenAsync(file, CancellationToken.None));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Rejects plaintext remote endpoints and URI-embedded credentials.</summary>
    [Theory]
    [InlineData("openaiCompatible", "http://provider.example.test/v1")]
    [InlineData("openaiCompatible", "https://user:password@provider.example.test/v1")]
    [InlineData("foundryModel", "http://127.0.0.1:8800/v1")]
    [InlineData("foundryModel", "https://services.ai.azure.com.example.test/api/projects/project")]
    public void ValidateRejectsUnsafeEndpoints(string provider, string endpoint) =>
        Assert.Throws<InvalidDataException>(() => new DevUiProfile(provider, endpoint, "model").Validate());

    /// <summary>Accepts an intentionally local compatible model endpoint.</summary>
    [Fact]
    public void ValidateAcceptsLocalCompatibleModel() =>
        new DevUiProfile("openaiCompatible", "http://127.0.0.1:8800/v1", "local-model").Validate();

}
