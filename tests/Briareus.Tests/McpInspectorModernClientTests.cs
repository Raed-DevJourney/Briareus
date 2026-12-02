using System.Text.Json;
using Briareus.Tools.McpInspector;
using Xunit;

namespace Briareus.Tests;

/// <summary>Checks OAuth origin and callback binding and validation of operator-reviewed input.</summary>
public sealed class McpInspectorModernClientTests
{
    /// <summary>Requires the exact loopback callback route and one matching state.</summary>
    [Theory]
    [InlineData("/briareus/mcp/oauth?code=local%2Bvalue&state=sample-state&iss=https%3A%2F%2Flogin.example", true)]
    [InlineData("/briareus/mcp/oauth?code=value&state=wrong", false)]
    [InlineData("/briareus/mcp/oauth?code=value&state=sample-state&state=sample-state", false)]
    [InlineData("//example.test/briareus/mcp/oauth?code=value&state=sample-state", false)]
    public void OAuthCallback_RequiresBoundRouteAndState(string target, bool accepted)
    {
        var response = McpInspectorOAuthLoopback.ParseCallback(target, "sample-state");
        Assert.Equal(accepted, response is not null);
        if (response is not null)
        {
            Assert.Equal("local+value", response.Code);
            Assert.Equal("sample-state", response.State);
            Assert.Equal("https://login.example", response.Iss);
        }
    }

    /// <summary>Keeps sign-in and OAuth exchange traffic confined to the configured origin.</summary>
    [Theory]
    [InlineData("https://issuer.example/authorize", "https://issuer.example/tenant", true)]
    [InlineData("https://issuer.example:444/authorize", "https://issuer.example/tenant", false)]
    [InlineData("https://issuer.example.attacker.test/authorize", "https://issuer.example/tenant", false)]
    [InlineData("http://issuer.example/authorize", "http://issuer.example/tenant", false)]
    [InlineData("http://127.0.0.1:12345/authorize", "http://127.0.0.1:12345/tenant", true)]
    public void OAuthOrigin_RequiresApprovedHttpsOriginOrExactLoopback(string location, string issuer, bool expected) =>
        Assert.Equal(expected, McpInspectorHttpTransport.HasTrustedOrigin(new Uri(location), new Uri(issuer)));

    /// <summary>Checks that reviewed forms submit only distinct declared values with valid types.</summary>
    [Fact]
    public void Elicitation_ValidatesSchemaAndRejectsUnexpectedFields()
    {
        using var schema = JsonDocument.Parse(
            """{"type":"object","properties":{"enabled":{"type":"boolean"}},"required":["enabled"]}""");
        Assert.True(McpInspectorElicitationDialog.ValidateResponse(schema.RootElement, """{"enabled":true}""")["enabled"].GetBoolean());
        Assert.Throws<ArgumentException>(() =>
            McpInspectorElicitationDialog.ValidateResponse(schema.RootElement, """{"enabled":"yes"}"""));
        Assert.Throws<ArgumentException>(() =>
            McpInspectorElicitationDialog.ValidateResponse(schema.RootElement, """{"enabled":true,"other":"extra"}"""));
        Assert.Throws<JsonException>(() =>
            McpInspectorElicitationDialog.ValidateResponse(schema.RootElement, """{"enabled":true,"enabled":false}"""));
    }
}
