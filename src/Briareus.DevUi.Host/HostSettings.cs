using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Briareus.DevUi.Host;

/// <summary>Reads the private one-message configuration supplied by the desktop launcher.</summary>
internal sealed partial class HostSettings
{
    private const int MaximumConfigurationLength = 32 * 1024;

    /// <summary>Gets the short-lived secret required on every loopback request.</summary>
    public string SessionToken { get; init; } = string.Empty;

    /// <summary>Gets the selected mock, OpenAI-compatible, or Foundry connection mode.</summary>
    public string Provider { get; init; } = "mock";

    /// <summary>Gets the HTTPS service address or local model endpoint.</summary>
    public string? Endpoint { get; init; }

    /// <summary>Gets the model or deployment name for a model-backed assistant.</summary>
    public string? Model { get; init; }

    /// <summary>Gets the name of the existing Foundry Prompt Agent.</summary>
    public string? AgentName { get; init; }

    /// <summary>Gets the optional primary Prompt Agent version.</summary>
    public string? AgentVersion { get; init; }

    /// <summary>Gets a second Prompt Agent version for manual side-by-side tests.</summary>
    public string? CompareAgentVersion { get; init; }

    /// <summary>Gets the user-supplied secret for the configured compatible provider.</summary>
    public string? ApiKey { get; init; }

    /// <summary>Gets the optional tenant for interactive Entra sign-in.</summary>
    public string? TenantId { get; init; }

    /// <summary>Gets the optional application registration for interactive Entra sign-in.</summary>
    public string? ClientId { get; init; }

    /// <summary>Gets the selected Entra sign-in method.</summary>
    public string Authentication { get; init; } = "interactive";

    /// <summary>Gets instructions for application-owned model-backed assistants.</summary>
    public string? SystemInstructions { get; init; }

    /// <summary>Gets whether to expose the deterministic local API Response Assistant.</summary>
    public bool EnableResponseAssistant { get; init; } = true;

    /// <summary>Gets the validated endpoint and, for hosted agents, its derived project address.</summary>
    internal (Uri? Endpoint, Uri? ProjectEndpoint) Addresses => Provider switch
    {
        "mock" => (null, null),
        "openaiCompatible" => (ReadCompatibleEndpoint(), null),
        "foundryModel" or "foundryPrompt" => (ReadFoundryEndpoint(hosted: false), null),
        "foundryHosted" => ReadHostedAddresses(),
        _ => throw new InvalidDataException("Select a supported DevUI provider.")
    };

    /// <summary>Validates an incoming configuration before any network listener is opened.</summary>
    internal static HostSettings Read(string? line)
    {
        if (line is null || line.Length > MaximumConfigurationLength)
        {
            throw new InvalidDataException("The private DevUI configuration is missing or too large.");
        }

        var settings = JsonSerializer.Deserialize<HostSettings>(line, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("The private DevUI configuration is missing.");
        if (settings.SessionToken is null || !SessionTokenPattern().IsMatch(settings.SessionToken))
        {
            throw new InvalidDataException("DevUI requires a valid private session token.");
        }

        settings.ValidateProvider();
        return settings;
    }

    /// <summary>Checks only settings used by the selected provider.</summary>
    private void ValidateProvider()
    {
        _ = Addresses;
        if (Provider is "openaiCompatible" or "foundryModel")
        {
            if (string.IsNullOrWhiteSpace(Model) || Model.Length > 256 || Model.Any(char.IsControl))
            {
                throw new InvalidDataException("Enter a model or deployment name.");
            }

            if (SystemInstructions?.Length > 8192)
            {
                throw new InvalidDataException("Agent instructions can contain up to 8,192 characters.");
            }
        }

        if (Provider == "foundryPrompt")
        {
            if (string.IsNullOrWhiteSpace(AgentName) || !ResourceSegmentPattern().IsMatch(AgentName))
            {
                throw new InvalidDataException("Enter the name of an existing Foundry Prompt Agent.");
            }

            ValidateOptionalResourceSegment(AgentVersion, "Enter a valid Foundry agent version.");
            ValidateOptionalResourceSegment(CompareAgentVersion, "Enter a valid comparison version.");
        }

        if (Provider is "foundryModel" or "foundryPrompt" or "foundryHosted")
        {
            if (Authentication is not ("interactive" or "azureCli"))
            {
                throw new InvalidDataException("Select browser or Azure CLI sign-in.");
            }

            ValidateOptionalResourceSegment(TenantId, "Enter a valid Entra tenant identifier.");
            if (!string.IsNullOrWhiteSpace(ClientId) && !Guid.TryParse(ClientId, out _))
            {
                throw new InvalidDataException("Enter a valid Entra application (client) ID.");
            }
        }
    }

    /// <summary>Allows HTTP only for a model hosted on this computer.</summary>
    private Uri ReadCompatibleEndpoint()
    {
        var endpoint = ReadAbsoluteEndpoint(Endpoint);
        if (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback))
        {
            throw new InvalidDataException("Use HTTPS for a remote model endpoint or HTTP for a loopback model.");
        }

        if (ApiKey is { Length: > 4096 } || ApiKey?.Any(char.IsControl) == true)
        {
            throw new InvalidDataException("Enter a valid model API key.");
        }

        if (!endpoint.IsLoopback && string.IsNullOrWhiteSpace(ApiKey))
        {
            throw new InvalidDataException("Enter the API key for the selected remote model.");
        }

        return new Uri(endpoint.AbsoluteUri.TrimEnd('/'));
    }

    /// <summary>Confines Azure identity tokens to documented Foundry public-cloud endpoints.</summary>
    private Uri ReadFoundryEndpoint(bool hosted)
    {
        var endpoint = ReadAbsoluteEndpoint(Endpoint);
        var host = endpoint.IdnHost;
        if (endpoint.Scheme != Uri.UriSchemeHttps || !endpoint.IsDefaultPort ||
            !host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) ||
            !(hosted ? HostedPathPattern() : ProjectPathPattern()).IsMatch(endpoint.AbsolutePath))
        {
            throw new InvalidDataException(hosted
                ? "Enter the HTTPS Responses endpoint of a deployed Foundry Hosted Agent."
                : "Enter the HTTPS Foundry project URL ending in /api/projects/<project>.");
        }

        return endpoint;
    }

    /// <summary>Derives the project endpoint and normalizes a hosted Responses operation to its base URL.</summary>
    private (Uri Endpoint, Uri ProjectEndpoint) ReadHostedAddresses()
    {
        var supplied = ReadFoundryEndpoint(hosted: true);
        var match = HostedPathPattern().Match(supplied.AbsolutePath);
        var origin = supplied.GetLeftPart(UriPartial.Authority);
        return (new Uri(origin + match.Groups["endpoint"].Value), new Uri(origin + match.Groups["project"].Value));
    }

    /// <summary>Rejects credentials, fragments, and query parameters inside configured endpoint URLs.</summary>
    private static Uri ReadAbsoluteEndpoint(string? value)
    {
        if (value is null || value.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out var endpoint) ||
            endpoint.Host.Length == 0 || endpoint.UserInfo.Length > 0 || endpoint.Fragment.Length > 0 || endpoint.Query.Length > 0)
        {
            throw new InvalidDataException("Enter a complete endpoint URL without embedded credentials, a query, or a fragment.");
        }

        return endpoint;
    }

    /// <summary>Validates an optional identifier used in an Azure API call.</summary>
    private static void ValidateOptionalResourceSegment(string? value, string error)
    {
        if (!string.IsNullOrEmpty(value) && !ResourceSegmentPattern().IsMatch(value))
        {
            throw new InvalidDataException(error);
        }
    }

    /// <summary>Matches launcher tokens generated from cryptographically random bytes.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9_-]{32,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SessionTokenPattern();

    /// <summary>Matches bounded Azure resource identifiers without path delimiters.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ResourceSegmentPattern();

    /// <summary>Matches a Foundry project path without a deployment or operation suffix.</summary>
    [GeneratedRegex(@"\A/api/projects/[A-Za-z0-9][A-Za-z0-9_.-]{0,127}/?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectPathPattern();

    /// <summary>Matches deployed Foundry Responses endpoints and identifies their project and protocol root.</summary>
    [GeneratedRegex(@"\A(?<endpoint>(?<project>/api/projects/[A-Za-z0-9][A-Za-z0-9_.-]{0,127})/agents/[A-Za-z0-9][A-Za-z0-9_.-]{0,127}/endpoint/protocols/openai)(?:/responses)?/?\z", RegexOptions.CultureInvariant)]
    private static partial Regex HostedPathPattern();
}
