using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Briareus.DevUi.Host.Tests;

/// <summary>Exercises the actual DevUI package and the Briareus loopback boundary.</summary>
public sealed class HostTests
{
    private const string Token = "mock_TestSessionToken_1234567890000";

    /// <summary>Checks the official web page, unauthenticated routes, origin policy, and both offline agents.</summary>
    [Fact]
    public async Task DevUiServesItsUiAndRespondsOnlyToAuthorizedLoopbackRequests()
    {
        var settings = HostSettings.Read(JsonSerializer.Serialize(new { sessionToken = Token }));
        await using var application = Program.Build(settings);
        await application.StartAsync();

        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = GetAddress(application)
        };
        Assert.Equal(IPAddress.Loopback.ToString(), client.BaseAddress.Host);

        await AssertStatus(client.GetAsync("/devui"), HttpStatusCode.Unauthorized);
        await AssertStatus(client.GetAsync("/meta"), HttpStatusCode.Unauthorized);
        await AssertStatus(client.PostAsJsonAsync("/v1/conversations", new { }), HttpStatusCode.Unauthorized);
        await AssertStatus(client.PostAsJsonAsync("/v1/responses", new { }), HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Add("X-Briareus-Session", Token);
        using var crossOrigin = new HttpRequestMessage(HttpMethod.Get, "/devui");
        crossOrigin.Headers.Add("Origin", "https://example.invalid");
        await AssertStatus(client.SendAsync(crossOrigin), HttpStatusCode.Forbidden);

        using var wrongHost = new HttpRequestMessage(HttpMethod.Get, "/devui");
        wrongHost.Headers.Host = "unrelated.invalid";
        await AssertStatus(client.SendAsync(wrongHost), HttpStatusCode.Forbidden);

        using var devUiResponse = await client.GetAsync("/devui/");
        Assert.Equal(HttpStatusCode.OK, devUiResponse.StatusCode);
        Assert.True(devUiResponse.Headers.CacheControl?.NoStore);
        Assert.Contains("<html", await devUiResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        using var mockResponse = await client.PostAsJsonAsync("/v1/responses",
            new { metadata = new { entity_id = "local-demo" }, input = "hello", stream = true });
        var mockBody = await mockResponse.Content.ReadAsStringAsync();
        Assert.True(mockResponse.IsSuccessStatusCode, mockBody);
        Assert.Equal("text/event-stream", mockResponse.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Local mock reply. I received 5 characters", mockBody);

        using var sampleResponse = await client.PostAsJsonAsync("/v1/responses",
            new { metadata = new { entity_id = "api-response-assistant" }, input = "sample" });
        Assert.Equal(HttpStatusCode.OK, sampleResponse.StatusCode);
        Assert.Contains("Inferred JSON Schema", await sampleResponse.Content.ReadAsStringAsync());

        using var traceResponse = await client.PostAsJsonAsync("/v1/responses",
            new { metadata = new { entity_id = "mcp-trace-assistant" }, input = "sample" });
        Assert.Equal(HttpStatusCode.OK, traceResponse.StatusCode);
        Assert.Contains("MCP trace summary", await traceResponse.Content.ReadAsStringAsync());
    }

    /// <summary>Rejects untrusted token destinations and plaintext remote model endpoints.</summary>
    [Theory]
    [InlineData("openaiCompatible", "http://example.invalid/v1")]
    [InlineData("openaiCompatible", "https://user:secret@example.invalid/v1")]
    [InlineData("foundryPrompt", "https://fake.services.ai.azure.com.example.invalid/api/projects/test")]
    [InlineData("foundryPrompt", "https://fake.services.ai.azure.com/api/projects/test?credential=secret")]
    [InlineData("foundryHosted", "https://fake.services.ai.azure.com/api/projects/test")]
    public void ConfigurationRejectsUnauthenticatedOrUntrustedProviderEndpoints(string provider, string endpoint)
    {
        var json = JsonSerializer.Serialize(new { sessionToken = Token, provider, endpoint, model = "test", agentName = "test" });

        Assert.Throws<InvalidDataException>(() => HostSettings.Read(json));
    }

    /// <summary>Normalizes a documented hosted Responses endpoint without a network request.</summary>
    [Fact]
    public void HostedResponseEndpointRetainsTheCorrectAzureProject()
    {
        const string project = "https://contoso.services.ai.azure.com/api/projects/test";
        var json = JsonSerializer.Serialize(new
        {
            sessionToken = Token,
            provider = "foundryHosted",
            endpoint = $"{project}/agents/runner/endpoint/protocols/openai/responses"
        });

        var settings = HostSettings.Read(json);
        Assert.Equal(new Uri(project), settings.Addresses.ProjectEndpoint);
        Assert.Equal(new Uri($"{project}/agents/runner/endpoint/protocols/openai"), settings.Addresses.Endpoint);
    }

    /// <summary>Builds selectable references to two versions without making a Foundry request.</summary>
    [Fact]
    public async Task PromptModeRegistersIndependentVersionAliases()
    {
        var settings = HostSettings.Read(JsonSerializer.Serialize(new
        {
            sessionToken = Token,
            provider = "foundryPrompt",
            endpoint = "https://unit-test.services.ai.azure.com/api/projects/test",
            agentName = "assistant",
            agentVersion = "2",
            compareAgentVersion = "3",
            authentication = "azureCli"
        }));

        await using var application = Program.Build(settings);
        var first = application.Services.GetRequiredKeyedService<AIAgent>("foundry-prompt-v-2");
        var second = application.Services.GetRequiredKeyedService<AIAgent>("foundry-prompt-v-3");

        Assert.Equal("foundry-prompt-v-2", first.Name);
        Assert.Equal("foundry-prompt-v-3", second.Name);
    }

    /// <summary>Checks the OpenAI-compatible adapter against a synthetic model on an ephemeral loopback port.</summary>
    [Fact]
    public async Task CompatibleProviderInvokesTheConfiguredModel()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Production" });
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var fixture = builder.Build();
        var receivedRequest = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.MapPost("/v1/chat/completions", (JsonElement request) =>
        {
            receivedRequest.TrySetResult(request.Clone());
            if (request.TryGetProperty("stream", out var stream) && stream.GetBoolean())
            {
                return Results.Text(
                    """
                    data: {"id":"chatcmpl-synthetic","object":"chat.completion.chunk","created":1,"model":"synthetic-model","choices":[{"index":0,"delta":{"role":"assistant","content":"Synthetic model received the test input."},"finish_reason":null}]}

                    data: {"id":"chatcmpl-synthetic","object":"chat.completion.chunk","created":1,"model":"synthetic-model","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

                    data: [DONE]


                    """,
                    "text/event-stream");
            }

            return Results.Json(new
            {
                id = "chatcmpl-synthetic",
                @object = "chat.completion",
                created = 1,
                model = "synthetic-model",
                choices = new[]
                {
                    new { index = 0, message = new { role = "assistant", content = "Synthetic model received the test input." },
                        finish_reason = "stop" }
                }
            });
        });
        await fixture.StartAsync();

        var settings = HostSettings.Read(JsonSerializer.Serialize(new
        {
            sessionToken = Token,
            provider = "openaiCompatible",
            model = "synthetic-model",
            endpoint = new Uri(GetAddress(fixture), "/v1").AbsoluteUri
        }));
        await using var application = Program.Build(settings);
        await application.StartAsync();

        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            BaseAddress = GetAddress(application)
        };
        client.DefaultRequestHeaders.Add("X-Briareus-Session", Token);
        using var response = await client.PostAsJsonAsync("/v1/responses",
            new { metadata = new { entity_id = "developer-assistant" }, input = "Hello model" });
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, body);
        Assert.True(receivedRequest.Task.IsCompletedSuccessfully, $"The synthetic provider received no request. {body}");
        var providerRequest = await receivedRequest.Task;
        Assert.Equal("synthetic-model", providerRequest.GetProperty("model").GetString());
        Assert.Contains("Hello model", providerRequest.GetProperty("messages").ToString());
        Assert.True(body.Contains("Synthetic model received the test input.", StringComparison.Ordinal), body);
    }

    /// <summary>Checks local API Response Assistant output and error handling.</summary>
    [Fact]
    public void ResponseAssistantUsesTheSampleAndHandlesInvalidJson()
    {
        var sample = ApiResponseAssistant.Analyze("sample");

        Assert.Contains("Inferred JSON Schema", sample);
        Assert.Contains("\"expectedStatus\": 200", sample);
        Assert.Contains("\"jsonPointer\": \"/status\"", sample);
        Assert.Contains("could not read", ApiResponseAssistant.Analyze("not-json"));
    }

    /// <summary>Checks the response status while releasing the response.</summary>
    private static async Task AssertStatus(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }

    /// <summary>Reads the actual loopback address of a running test service.</summary>
    private static Uri GetAddress(WebApplication application) => new(Assert.Single(application.Services
        .GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses));
}
