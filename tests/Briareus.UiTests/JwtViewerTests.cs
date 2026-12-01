using System.Text;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Verifies that the packaged JWT Viewer decodes pasted tokens in the desktop shell.</summary>
[Collection("Briareus desktop")]
public sealed class JwtViewerTests
{
    /// <summary>Checks tool navigation, read-only decoded data, and recovery from malformed input.</summary>
    [DesktopFact]
    public void JwtViewer_DecodesTokenAndClearsStaleOutput()
    {
        WithApp((window, _) =>
        {
            Assert.Equal("App help", Find(window, "AppHelpButton").Name);
            var list = Find(window, "InstalledTools").AsListBox();
            Assert.Single(list.Items, item => item.Name == "JWT Viewer").Select();

            var input = Find(window, "JwtTokenInput").Patterns.Value.Pattern;
            var header = Find(window, "JwtHeaderOutput").Patterns.Value.Pattern;
            var payload = Find(window, "JwtPayloadOutput").Patterns.Value.Pattern;
            var status = Find(window, "JwtStatus");
            Assert.False(input.IsReadOnly.Value);
            Assert.True(header.IsReadOnly.Value);
            Assert.True(payload.IsReadOnly.Value);

            const string exampleHeader = """{"alg":"HS256","typ":"JWT"}""";
            const string exampleClaims = """{"sub":"sample-user","roles":["reader","publisher"]}""";
            var token = $"{Encode(exampleHeader)}.{Encode(exampleClaims)}.AA";
            input.SetValue(token);
            WaitFor(() => payload.Value.Value.Contains("sample-user", StringComparison.Ordinal), "JWT claims decoded");

            using var headerJson = JsonDocument.Parse(header.Value.Value);
            using var payloadJson = JsonDocument.Parse(payload.Value.Value);
            Assert.Equal("HS256", headerJson.RootElement.GetProperty("alg").GetString());
            Assert.Equal("publisher", payloadJson.RootElement.GetProperty("roles")[1].GetString());
            Assert.Contains("Signature unverified", status.Name, StringComparison.Ordinal);

            input.SetValue("not-a-token");
            WaitFor(() => string.IsNullOrEmpty(header.Value.Value) && string.IsNullOrEmpty(payload.Value.Value) &&
                status.Name.StartsWith("Paste one complete compact JWT.", StringComparison.Ordinal), "JWT outputs cleared for an invalid token");
            input.SetValue(token);
            WaitFor(() => payload.Value.Value.Contains("sample-user", StringComparison.Ordinal), "JWT decoded after correcting the token");

            Find(window, "JwtClearButton").AsButton().Invoke();
            WaitFor(() => string.IsNullOrEmpty(input.Value.Value) && string.IsNullOrEmpty(header.Value.Value) &&
                string.IsNullOrEmpty(payload.Value.Value), "Clear removed the token and its decoded content");
        });
    }

    /// <summary>Produces a Base64url segment for a synthetic JWT used only by the test.</summary>
    private static string Encode(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
