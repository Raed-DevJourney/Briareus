using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Briareus.Tools.DevUi;

/// <summary>Records user-selectable agent and connection settings without credentials.</summary>
/// <param name="Provider">The configured agent or model type.</param>
/// <param name="Endpoint">The selected model, project, or agent endpoint.</param>
/// <param name="Model">The model or deployment name for a direct model connection.</param>
/// <param name="AgentName">The registered Foundry Prompt Agent name.</param>
/// <param name="AgentVersion">The optional pinned version of the Prompt Agent.</param>
/// <param name="CompareAgentVersion">An optional second pinned version registered for comparison.</param>
/// <param name="Authentication">The Foundry credential type.</param>
/// <param name="TenantId">An optional tenant identifier for interactive sign-in.</param>
/// <param name="ClientId">An optional app registration identifier for interactive sign-in.</param>
/// <param name="SystemInstructions">Instructions for an application-owned model-backed agent.</param>
/// <param name="EnableResponseAssistant">Whether to expose the local API response example.</param>
internal sealed record DevUiProfile(
    string Provider = "mock",
    string? Endpoint = null,
    string? Model = null,
    string? AgentName = null,
    string? AgentVersion = null,
    string? CompareAgentVersion = null,
    string Authentication = "interactive",
    string? TenantId = null,
    string? ClientId = null,
    string? SystemInstructions = null,
    bool EnableResponseAssistant = true)
{
    private const int MaximumProfileBytes = 48 * 1024;
    private static readonly JsonSerializerOptions Compact = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly JsonSerializerOptions Indented = new(Compact) { WriteIndented = true };

    /// <summary>Checks boundaries before allowing a profile to be used or saved.</summary>
    internal void Validate()
    {
        if (Provider is not ("mock" or "openaiCompatible" or "foundryModel" or "foundryPrompt" or "foundryHosted") ||
            Authentication is not ("interactive" or "azureCli"))
        {
            throw new InvalidDataException("Choose a supported provider and sign-in method.");
        }

        if (SystemInstructions is { Length: > 4000 } || Model is { Length: > 200 } ||
            AgentName is { Length: > 200 } || AgentVersion is { Length: > 80 } || CompareAgentVersion is { Length: > 80 })
        {
            throw new InvalidDataException("A model, agent, version, or instructions exceed the workspace limits.");
        }

        if (Provider == "mock")
        {
            return;
        }

        if (Endpoint is null || Endpoint.Length > 2048 || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && !(Provider == "openaiCompatible" && uri.Scheme == "http" && uri.IsLoopback)) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidDataException("Enter an absolute HTTPS endpoint without credentials, a query, or a fragment. A local compatible model can use loopback HTTP.");
        }

        if (Provider is "openaiCompatible" or "foundryModel" && string.IsNullOrWhiteSpace(Model))
        {
            throw new InvalidDataException("Enter the model or deployment name.");
        }

        if (Provider == "foundryPrompt" && string.IsNullOrWhiteSpace(AgentName))
        {
            throw new InvalidDataException("Enter the name of the existing Foundry Prompt Agent.");
        }

        if (Provider.StartsWith("foundry", StringComparison.Ordinal) &&
            !uri.IdnHost.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Use the Azure public-cloud Foundry endpoint under services.ai.azure.com.");
        }

        if (!string.IsNullOrWhiteSpace(CompareAgentVersion) && string.Equals(AgentVersion, CompareAgentVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Choose two different agent versions to compare.");
        }

        if ((!string.IsNullOrWhiteSpace(TenantId) && !Guid.TryParse(TenantId, out _)) ||
            (!string.IsNullOrWhiteSpace(ClientId) && !Guid.TryParse(ClientId, out _)))
        {
            throw new InvalidDataException("The optional tenant and application client IDs must be GUIDs.");
        }
    }

    /// <summary>Builds the one-time startup message for the private process pipe.</summary>
    internal string CreateStartupMessage(string sessionToken, string? apiKey) => JsonSerializer.Serialize(new
    {
        sessionToken,
        Provider,
        Endpoint,
        Model,
        AgentName,
        AgentVersion,
        CompareAgentVersion,
        apiKey = Provider == "openaiCompatible" ? apiKey : null,
        Authentication,
        TenantId,
        ClientId,
        SystemInstructions,
        EnableResponseAssistant
    }, Compact);

    /// <summary>Reads a bounded profile without activating its connection.</summary>
    internal static async Task<DevUiProfile> OpenAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumProfileBytes)
        {
            throw new InvalidDataException("Choose an Agent Diagnostics profile under 48 KiB.");
        }

        var profile = await JsonSerializer.DeserializeAsync<DevUiProfile>(stream, Compact, cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("The profile is empty.");
        profile.Validate();
        return profile;
    }

    /// <summary>Exports only noncredential settings using a same-directory atomic replacement.</summary>
    internal Task SaveAsync(string path, CancellationToken cancellationToken)
    {
        Validate();
        return DevUiLocalFile.SaveAsync(path, JsonSerializer.Serialize(this, Indented), cancellationToken);
    }
}

/// <summary>Writes text using a temporary file created alongside the chosen destination.</summary>
internal static class DevUiLocalFile
{
    /// <summary>Publishes complete UTF-8 text and removes an uncommitted temporary file.</summary>
    internal static async Task SaveAsync(string destination, string text, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(destination);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".briareus-{Path.GetRandomFileName()}.tmp");
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                8192, FileOptions.Asynchronous))
            {
                created = true;
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }
}
