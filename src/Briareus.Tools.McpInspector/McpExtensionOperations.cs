using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Executes the extension operations that the current MCP C# SDK exposes.</summary>
internal static class McpExtensionOperations
{
    private const int MaximumInputCharacters = 65_536;
    private const int MaximumInspectionBytes = 262_144;
    private const int MaximumPages = 16;
    private const int MaximumEntries = 500;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Identifies whether the session can offer a particular SDK-backed workflow.</summary>
    internal static McpExtensionAvailability GetAvailability(McpClient? client)
    {
        if (client is null)
        {
            return default;
        }

#pragma warning disable MCPEXP003, MCPEXP005 // The official Apps and Skills package APIs are marked experimental.
        return new McpExtensionAvailability(
            string.CompareOrdinal(client.NegotiatedProtocolVersion, "2026-07-28") >= 0 &&
                client.ServerCapabilities?.Extensions?.ContainsKey("io.modelcontextprotocol/tasks") == true,
            client.ServerCapabilities is { } capabilities && capabilities.SupportsSkills(),
            client.ServerCapabilities?.Extensions?.ContainsKey(McpApps.ExtensionId) == true);
#pragma warning restore MCPEXP003, MCPEXP005
    }

    /// <summary>Creates a bounded typed tool request with an explicit independent progress token.</summary>
    internal static CallToolRequestParams CreateTaskToolRequest(string name, string arguments)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || name.Any(char.IsControl))
        {
            throw new ArgumentException("Enter a tool name between 1 and 256 characters.", nameof(name));
        }

        var suppliedArguments = ReadObject(arguments);
        return new CallToolRequestParams
        {
            Name = name.Trim(),
            Arguments = suppliedArguments.Deserialize<Dictionary<string, JsonElement>>(McpJsonUtilities.DefaultOptions),
            Meta = new JsonObject { ["progressToken"] = $"briareus-task-{Guid.NewGuid():N}" }
        };
    }

    /// <summary>Creates typed task input responses for the selected task ID.</summary>
    internal static UpdateTaskRequestParams CreateTaskUpdate(string id, string responses)
    {
        var parameters = new JsonObject
        {
            ["taskId"] = ValidateTaskId(id),
            ["inputResponses"] = ReadObject(responses)
        };
        return JsonSerializer.Deserialize(parameters, McpTasksJsonContext.Default.UpdateTaskRequestParams)
            ?? throw new InvalidDataException("Enter the input responses as a JSON object.");
    }

    /// <summary>Trims and validates the opaque identifier entered by the operator.</summary>
    internal static string ValidateTaskId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 1024)
        {
            throw new ArgumentException("Enter a task ID between 1 and 1,024 characters.", nameof(id));
        }

        return id.Trim();
    }

    /// <summary>Reads the advertised skill catalog using typed and bounded cursor requests.</summary>
    internal static async Task<IReadOnlyList<McpSkillEntry>> ListSkillsAsync(McpClient client, CancellationToken cancellationToken)
    {
#pragma warning disable MCPEXP005 // The official Skills package is intentionally used for inspect-only operations.
        var skills = await ReadPagesAsync<Skill>(async (cursor, token) =>
        {
            var page = await client.ListSkillsAsync(new ListSkillsRequestParams { Cursor = cursor }, token).ConfigureAwait(false);
            return (page.Skills.ToArray(), page.NextCursor);
        }, cancellationToken).ConfigureAwait(false);

        return skills.Select(ToSkillEntry).ToArray();
#pragma warning restore MCPEXP005
    }

    /// <summary>Gets a structurally validated skill manifest by its explicit URI.</summary>
    internal static async Task<McpSkillEntry> GetSkillAsync(McpClient client, string uri, CancellationToken cancellationToken)
    {
#pragma warning disable MCPEXP005
        var skill = await client.GetSkillAsync(ValidateUri(uri, "skill").AbsoluteUri, cancellationToken: cancellationToken).ConfigureAwait(false);
        return ToSkillEntry(skill);
#pragma warning restore MCPEXP005
    }

    /// <summary>Reads and digest-verifies a single selected file from an exact retained manifest.</summary>
    internal static async Task<string> ReadSkillFileAsync(McpClient client, McpSkillEntry skill, McpSkillFile file,
        CancellationToken cancellationToken)
    {
        if (file.Size > MaximumInspectionBytes)
        {
            throw new InvalidDataException("The inspection limit is 256 KiB per file.");
        }

#pragma warning disable MCPEXP005
        var result = await client.ReadSkillResourceAsync(skill.Manifest, file.Uri, cancellationToken: cancellationToken).ConfigureAwait(false);
#pragma warning restore MCPEXP005
        var exact = result.Contents.Single(content => UriEquals(content.Uri, file.Uri));
        return exact is TextResourceContents text
            ? text.Text
            : $"Verified binary resource ({file.Size:N0} bytes).{Environment.NewLine}{file.Digest}";
    }

    /// <summary>Lists tool-linked UI resources using the SDK's case-sensitive Apps metadata types.</summary>
    internal static async Task<IReadOnlyList<McpAppEntry>> ListAppsAsync(McpClient client, CancellationToken cancellationToken)
    {
        var tools = await ReadPagesAsync<Tool>(async (cursor, token) =>
        {
            var page = await client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, token).ConfigureAwait(false);
            return (page.Tools.ToArray(), page.NextCursor);
        }, cancellationToken).ConfigureAwait(false);

#pragma warning disable MCPEXP003 // Metadata inspection uses the official experimental Apps types, without a script host.
        var apps = new List<McpAppEntry>();
        foreach (var tool in tools)
        {
            if (tool.Meta?["ui"] is not JsonObject ui)
            {
                continue;
            }

            var metadata = ui.Deserialize<McpUiToolMeta>(McpApps.SerializerOptions);
            if (metadata?.ResourceUri is { } resourceUri && Uri.TryCreate(resourceUri, UriKind.Absolute, out var uri) &&
                uri.Scheme == "ui" && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment))
            {
                var visibility = metadata.Visibility is { Count: > 0 } values ? string.Join(", ", values) : "model, app";
                apps.Add(new McpAppEntry(tool.Name, uri.AbsoluteUri, visibility));
            }
        }

        return apps;
#pragma warning restore MCPEXP003
    }

    /// <summary>Reads one exact UI resource and restricts preview to declared MCP Apps HTML.</summary>
    internal static async Task<McpAppResource> ReadAppAsync(McpClient client, string enteredUri, CancellationToken cancellationToken)
    {
        var uri = ValidateUri(enteredUri, "ui");
        var response = await client.ReadResourceAsync(uri, cancellationToken: cancellationToken).ConfigureAwait(false);
        var matching = response.Contents.Where(content => UriEquals(content.Uri, uri.AbsoluteUri)).Take(2).ToArray();
        if (matching.Length != 1)
        {
            throw new InvalidDataException("The server must return exactly one matching UI resource.");
        }

        var resource = matching[0];
#pragma warning disable MCPEXP003
        if (!string.Equals(resource.MimeType, McpApps.HtmlMimeType, StringComparison.OrdinalIgnoreCase))
#pragma warning restore MCPEXP003
        {
            throw new InvalidDataException("The requested resource does not declare the MCP Apps HTML MIME type.");
        }

        var html = resource switch
        {
            TextResourceContents text when Encoding.UTF8.GetByteCount(text.Text) <= MaximumInspectionBytes => text.Text,
            BlobResourceContents blob when blob.Blob.Length <= MaximumInspectionBytes => StrictUtf8.GetString(blob.Blob.Span),
            _ => throw new InvalidDataException("The UI resource must be valid UTF-8 and within the 256 KiB inspection limit.")
        };

        return new McpAppResource(html, resource.Meta?.ToJsonString() ?? "{}");
    }

    /// <summary>Processes paged responses within the Inspector limits and rejects a repeated cursor.</summary>
    internal static async Task<IReadOnlyList<T>> ReadPagesAsync<T>(
        Func<string?, CancellationToken, Task<(IReadOnlyList<T> Entries, string? Cursor)>> readPage,
        CancellationToken cancellationToken)
    {
        var results = new List<T>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        for (var pageNumber = 0; pageNumber < MaximumPages; pageNumber++)
        {
            var (entries, next) = await readPage(cursor, cancellationToken).ConfigureAwait(false);
            if (entries.Count > MaximumEntries - results.Count)
            {
                throw new InvalidDataException($"The server returned more than {MaximumEntries} entries.");
            }

            results.AddRange(entries);
            if (next is null)
            {
                return results;
            }

            if (!visited.Add(next))
            {
                throw new InvalidDataException("The server repeated a pagination cursor.");
            }

            cursor = next;
        }

        throw new InvalidDataException($"The server returned more than {MaximumPages} pages.");
    }

    /// <summary>Creates a displayable snapshot around the SDK's exact validated manifest.</summary>
#pragma warning disable MCPEXP005
    private static McpSkillEntry ToSkillEntry(Skill skill)
    {
        var files = skill.Resources.Entries?.Select(file => new McpSkillFile(file.Uri, file.Digest, file.Size)).ToArray();
        return new McpSkillEntry(skill.Uri, skill.Frontmatter.ToJsonString(), files, skill);
    }
#pragma warning restore MCPEXP005

    /// <summary>Restricts inspection to the extension protocol's URI scheme.</summary>
    private static Uri ValidateUri(string value, string scheme)
    {
        if (value.Length > 4096 || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != scheme || string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException($"Enter a valid {scheme}:// URI.", nameof(value));
        }

        return uri;
    }

    /// <summary>Performs exact normalized URI comparison around returned resource contents.</summary>
    private static bool UriEquals(string left, string right) =>
        Uri.TryCreate(left, UriKind.Absolute, out var first) &&
        Uri.TryCreate(right, UriKind.Absolute, out var second) &&
        first.Equals(second);

    /// <summary>Parses bounded operator-supplied JSON object arguments.</summary>
    private static JsonObject ReadObject(string input)
    {
        if (input.Length > MaximumInputCharacters)
        {
            throw new ArgumentException("Enter JSON within 65,536 characters.", nameof(input));
        }

        return JsonNode.Parse(input, documentOptions: new JsonDocumentOptions { MaxDepth = 32 }) as JsonObject
            ?? throw new ArgumentException("Enter a JSON object.", nameof(input));
    }
}

/// <summary>Represents the extension IDs reported by an inspector connection.</summary>
/// <param name="Tasks">Whether the server supports modern Tasks.</param>
/// <param name="Skills">Whether the server reports Skills support.</param>
/// <param name="Apps">Whether the server reports Apps support.</param>
internal readonly record struct McpExtensionAvailability(bool Tasks, bool Skills, bool Apps);

/// <summary>Represents one file listed in a skill manifest.</summary>
/// <param name="Uri">The exact advertised URI.</param>
/// <param name="Digest">The advertised content hash.</param>
/// <param name="Size">The advertised byte size.</param>
internal sealed record McpSkillFile(string Uri, string Digest, long Size);

/// <summary>Represents a loaded skill manifest and data shown by the Inspector.</summary>
/// <param name="Uri">The skill root URI.</param>
/// <param name="Frontmatter">Server-advertised frontmatter as JSON.</param>
/// <param name="Files">The enumerated files, or null for a dynamic manifest.</param>
/// <param name="Manifest">The exact SDK manifest used for verification.</param>
#pragma warning disable MCPEXP005
internal sealed record McpSkillEntry(string Uri, string Frontmatter, IReadOnlyList<McpSkillFile>? Files, Skill Manifest);
#pragma warning restore MCPEXP005

/// <summary>Represents a tool's associated MCP Apps metadata.</summary>
/// <param name="Tool">The tool name.</param>
/// <param name="Uri">The associated UI resource URI.</param>
/// <param name="Visibility">The tool's allowed audiences.</param>
internal sealed record McpAppEntry(string Tool, string Uri, string Visibility);

/// <summary>Represents a bounded HTML document and its resource metadata.</summary>
/// <param name="Html">The decoded HTML source.</param>
/// <param name="Metadata">The raw resource metadata as JSON.</param>
internal sealed record McpAppResource(string Html, string Metadata);
