using System.ClientModel;
using System.ClientModel.Primitives;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.Core;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Briareus.DevUi.Host;

/// <summary>Registers the selected agent and optional read-only assistant with the official DevUI host.</summary>
internal static class AgentCatalog
{
    private const string DefaultInstructions = "You are a helpful developer assistant. Make uncertainty explicit.";

    /// <summary>Exposes just the agents configured for this local host instance.</summary>
    internal static void Register(WebApplicationBuilder builder, HostSettings settings)
    {
        var addresses = settings.Addresses;
        if (settings.Provider != "mock")
        {
            builder.Services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = !addresses.Endpoint!.IsLoopback,
                ConnectTimeout = TimeSpan.FromSeconds(15)
            }));
        }

        switch (settings.Provider)
        {
            case "mock":
                builder.AddAIAgent("local-demo", (_, name) => new ChatClientAgent(
                    new LocalChatClient("briareus-local-demo", LocalChatClient.DemoReply), name: name,
                    description: "Deterministic offline chat for trying the workspace."));
                break;
            case "openaiCompatible":
                builder.AddAIAgent("developer-assistant", (services, name) =>
                    CreateCompatibleAgent(settings, addresses.Endpoint!, services.GetRequiredService<HttpClient>(), name));
                break;
            case "foundryModel":
            case "foundryPrompt":
            case "foundryHosted":
                RegisterFoundryAgents(builder, settings, addresses.Endpoint!, addresses.ProjectEndpoint);
                break;
        }

        if (settings.EnableResponseAssistant)
        {
            builder.AddAIAgent("api-response-assistant", (_, name) => new ChatClientAgent(
                new LocalChatClient("briareus-response-assistant", ApiResponseAssistant.Analyze), name: name,
                description: "Infer a schema and draft response checks from local JSON or the built-in sample."));
            builder.AddAIAgent("mcp-trace-assistant", (_, name) => new ChatClientAgent(
                new LocalChatClient("briareus-mcp-trace-assistant", McpTraceAssistant.Analyze), name: name,
                description: "Summarize a redacted Briareus MCP trace locally."));
        }
    }

    /// <summary>Creates an assistant around an explicitly selected OpenAI-compatible Chat Completions endpoint.</summary>
    private static AIAgent CreateCompatibleAgent(HostSettings settings, Uri endpoint, HttpClient httpClient, string name)
    {
        var client = new OpenAIClient(new ApiKeyCredential(string.IsNullOrWhiteSpace(settings.ApiKey) ? "local" : settings.ApiKey),
            new OpenAIClientOptions
            {
                Endpoint = endpoint,
                Transport = new HttpClientPipelineTransport(httpClient)
            });
        return new ChatClientAgent(client.GetChatClient(settings.Model!).AsIChatClient(),
            settings.SystemInstructions ?? DefaultInstructions, name: name);
    }

    /// <summary>Registers project inference or pre-existing Foundry agents without changing the remote project.</summary>
    private static void RegisterFoundryAgents(WebApplicationBuilder builder, HostSettings settings, Uri endpoint, Uri? projectEndpoint)
    {
        builder.Services.AddSingleton(_ => CreateFoundryCredential(settings));
        builder.Services.AddSingleton(services => new AIProjectClient(projectEndpoint ?? endpoint,
            services.GetRequiredService<TokenCredential>(),
            new AIProjectClientOptions
            {
                Transport = new HttpClientPipelineTransport(services.GetRequiredService<HttpClient>())
            }));

        switch (settings.Provider)
        {
            case "foundryModel":
                builder.AddAIAgent("foundry-model", (services, name) => services.GetRequiredService<AIProjectClient>().AsAIAgent(
                    model: settings.Model!, name: name,
                    instructions: settings.SystemInstructions ?? DefaultInstructions));
                break;
            case "foundryPrompt":
                RegisterPromptVersion(builder, settings.AgentName!, settings.AgentVersion);
                if (!string.IsNullOrEmpty(settings.CompareAgentVersion) &&
                    !string.Equals(settings.AgentVersion, settings.CompareAgentVersion, StringComparison.Ordinal))
                {
                    RegisterPromptVersion(builder, settings.AgentName!, settings.CompareAgentVersion);
                }

                break;
            case "foundryHosted":
                builder.AddAIAgent("foundry-hosted", (services, name) => new RegisteredAgent(
                    services.GetRequiredService<AIProjectClient>().AsAIAgent(endpoint), name, "Configured Foundry Hosted Agent."));
                break;
        }
    }

    /// <summary>Adds a selectable reference to a named version of an existing Foundry Prompt Agent.</summary>
    private static void RegisterPromptVersion(WebApplicationBuilder builder, string agentName, string? version)
    {
        var versionLabel = string.IsNullOrEmpty(version) ? "current" : "v-" + version;
        builder.AddAIAgent("foundry-prompt-" + versionLabel, (services, name) => new RegisteredAgent(
            services.GetRequiredService<AIProjectClient>()
                .AsAIAgent(new AgentReference(agentName, string.IsNullOrEmpty(version) ? null : version)),
            name, $"Foundry Prompt Agent {agentName} ({versionLabel})."));
    }

    /// <summary>Creates a narrowly selected Entra credential for this hosted connection.</summary>
    private static TokenCredential CreateFoundryCredential(HostSettings settings)
    {
        if (settings.Authentication == "azureCli")
        {
            var cliOptions = new AzureCliCredentialOptions();
            if (!string.IsNullOrEmpty(settings.TenantId))
            {
                cliOptions.TenantId = settings.TenantId;
            }

            return new AzureCliCredential(cliOptions);
        }

        var options = new InteractiveBrowserCredentialOptions
        {
            RedirectUri = new Uri("http://localhost")
        };
        if (!string.IsNullOrEmpty(settings.TenantId))
        {
            options.TenantId = settings.TenantId;
        }

        if (!string.IsNullOrEmpty(settings.ClientId))
        {
            options.ClientId = settings.ClientId;
        }

        return new InteractiveBrowserCredential(options);
    }

    /// <summary>Provides a local registration alias while preserving the remote agent's session behavior.</summary>
    private sealed class RegisteredAgent(AIAgent inner, string name, string description) : DelegatingAIAgent(inner)
    {
        /// <inheritdoc/>
        public override string Name => name;

        /// <inheritdoc/>
        public override string Description => description;
    }
}
