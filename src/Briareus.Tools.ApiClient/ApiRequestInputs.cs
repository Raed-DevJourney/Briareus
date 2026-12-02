using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Briareus.Tools.ApiClient;

/// <summary>Parses editor settings and resolves variables only for the current request.</summary>
internal static partial class ApiRequestInputs
{
    private const int MaximumVariableExpansion = 1_048_576;

    /// <summary>Reads local KEY=VALUE entries using the same literal rules as a .env file.</summary>
    public static IReadOnlyDictionary<string, string> ReadVariables(string text)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in ParseFields(text, "Variables"))
        {
            if (!VariableName().IsMatch(field.Name) || !variables.TryAdd(field.Name, Unquote(field.Value)))
            {
                throw new ArgumentException($"The variable name {field.Name} is invalid or appears more than once.");
            }
        }

        return variables;
    }

    /// <summary>Reads optional key-value lines, reporting missing separators with their line number.</summary>
    public static IReadOnlyList<ApiField> ParseFields(string text, string fieldName)
    {
        var fields = new List<ApiField>();
        using var reader = new StringReader(text);
        var number = 0;
        while (reader.ReadLine() is { } next)
        {
            number++;
            var line = next.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var index = line.IndexOf('=');
            if (index < 1)
            {
                throw new ArgumentException($"{fieldName}, line {number}: enter a name=value pair.");
            }

            fields.Add(new ApiField(line[..index].Trim(), line[(index + 1)..]));
            if (fields.Count > 256)
            {
                throw new ArgumentException($"{fieldName} supports up to 256 entries.");
            }
        }

        return fields;
    }

    /// <summary>Updates references in a draft snapshot and reuses each generated value within one request.</summary>
    public static ApiRequestDraft Resolve(ApiRequestDraft draft, IReadOnlyDictionary<string, string> variables)
    {
        var dynamicVariables = new Dictionary<string, string>(StringComparer.Ordinal);
        string Expand(string value) => ExpandVariables(value, variables, dynamicVariables);
        ApiField ResolveField(ApiField field) => field.Enabled
            ? new ApiField(Expand(field.Name), Expand(field.Value))
            : field.Snapshot();

        return draft with
        {
            Url = Expand(draft.Url),
            Query = draft.Query.Select(ResolveField).ToArray(),
            Headers = draft.Headers.Select(ResolveField).ToArray(),
            Body = draft.BodyFormat == ApiBodyFormat.None ? draft.Body : Expand(draft.Body),
            GraphQlVariables = draft.BodyFormat == ApiBodyFormat.GraphQl ? Expand(draft.GraphQlVariables) : draft.GraphQlVariables
        };
    }

    /// <summary>Resolves a single editable field against user and generated variables.</summary>
    private static string ExpandVariables(string text, IReadOnlyDictionary<string, string> values,
        Dictionary<string, string> dynamicValues)
    {
        var expandedLength = text.Length;
        var expanded = VariableReference().Replace(text, match =>
        {
            var name = match.Groups[1].Value;
            if (!values.TryGetValue(name, out var resolved) && !dynamicValues.TryGetValue(name, out resolved))
            {
                resolved = name switch
                {
                    "$guid" => Guid.NewGuid().ToString("D"),
                    "$timestamp" => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                    "$randomInt" => Random.Shared.Next(1_000).ToString(CultureInfo.InvariantCulture),
                    "$randomEmail" => $"sample-{Guid.NewGuid():N}@example.invalid",
                    _ => throw new ArgumentException($"Add the variable {{{{{name}}}}} in the Session tab.")
                };
                dynamicValues.Add(name, resolved);
            }

            expandedLength += resolved.Length - match.Length;
            if (expandedLength > MaximumVariableExpansion)
            {
                throw new ArgumentException("An expanded request field exceeds 1 Mi characters.");
            }

            return resolved;
        });

        if (expanded.Length > MaximumVariableExpansion)
        {
            throw new ArgumentException("An expanded request field exceeds 1 Mi characters.");
        }

        return expanded;
    }

    /// <summary>Reads URL query entries without collapsing duplicates or empty values.</summary>
    public static ApiField[] ReadUrlQuery(string query) => query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair =>
        {
            var separator = pair.IndexOf('=');
            return separator < 0
                ? new ApiField(WebUtility.UrlDecode(pair), string.Empty)
                : new ApiField(WebUtility.UrlDecode(pair[..separator]), WebUtility.UrlDecode(pair[(separator + 1)..]));
        })
        .ToArray();

    /// <summary>Recognizes credentials in conventional header names and query keys.</summary>
    public static bool IsSensitiveField(string name)
    {
        var normalized = string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
        return normalized is "authorization" or "proxyauthorization" or "cookie" or "setcookie" or "credential" or
            "password" or "secret" or "token" or "accesstoken" or "refreshtoken" or "clientsecret" or "idtoken" or
            "apikey" or "xapikey" or "xauthtoken" or "xaccesstoken" or "bearertoken" or "signature";
    }

    /// <summary>Reports whether a field contains any user variable placeholders.</summary>
    public static bool HasVariable(string value) => VariableReference().IsMatch(value);

    /// <summary>Checks whether the entire value is one placeholder suitable for resolving a secret.</summary>
    internal static bool IsVariableReference(string value)
    {
        var match = VariableReference().Match(value);
        return match.Success && match.Length == value.Length;
    }

    /// <summary>Removes one matching pair of quotes from a .env value.</summary>
    private static string Unquote(string value) => value.Length >= 2 && value[0] is '\'' or '"' && value[0] == value[^1]
        ? value[1..^1] : value;

    [GeneratedRegex(@"\{\{([A-Za-z_$][A-Za-z0-9_.-]{0,95})\}\}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex VariableReference();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]{0,95}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex VariableName();
}

/// <summary>Reads and atomically saves portable request drafts with credential checks.</summary>
internal static class ApiDraftFile
{
    private const int MaximumDraftFileBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    /// <summary>Opens a bounded versioned draft without making a network request.</summary>
    public static async Task<ApiRequestDraft> OpenAsync(string path, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (file.Length > MaximumDraftFileBytes)
        {
            throw new InvalidDataException("Request draft files can be up to 2 MiB.");
        }

        var draft = await JsonSerializer.DeserializeAsync<ApiRequestDraft>(file, JsonOptions, token);
        if (draft is null)
        {
            throw new InvalidDataException("The file contains no API Client request draft.");
        }

        Validate(draft);
        return draft;
    }

    /// <summary>Saves a portable request description without storing session values or attachment paths.</summary>
    public static async Task SaveAsync(string path, ApiRequestDraft draft, CancellationToken token)
    {
        Validate(draft);
        EnsureNoLiteralCredentialFields(draft);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(draft, JsonOptions);
        if (bytes.Length > MaximumDraftFileBytes)
        {
            throw new InvalidDataException("The JSON request draft is larger than 2 MiB.");
        }

        await ApiLocalOutput.WriteAsync(path, bytes, token);
    }

    /// <summary>Rejects common credential fields unless they are empty or contain only a session reference.</summary>
    private static void EnsureNoLiteralCredentialFields(ApiRequestDraft draft)
    {
        var separator = draft.Url.IndexOf('?');
        var query = separator >= 0 ? ApiRequestInputs.ReadUrlQuery(draft.Url[(separator + 1)..]) : [];
        var hasLiteralSecret = draft.Headers.Concat(draft.Query).Concat(query).Any(field =>
            ApiRequestInputs.IsSensitiveField(field.Name) && !string.IsNullOrEmpty(field.Value) &&
            !ApiRequestInputs.IsVariableReference(field.Value));
        if (hasLiteralSecret)
        {
            throw new InvalidDataException("Move literal credentials into the Session tab or use a {{variable}} reference before saving.");
        }

        if (Uri.TryCreate(draft.Url, UriKind.Absolute, out var url) && !string.IsNullOrEmpty(url.UserInfo))
        {
            throw new InvalidDataException("Remove credentials from the URL before saving.");
        }
    }

    /// <summary>Checks the schema version, editor bounds, and required fields of the draft.</summary>
    internal static void Validate(ApiRequestDraft draft)
    {
        if (draft.Version != ApiRequestDraft.CurrentVersion || !Enum.IsDefined(draft.BodyFormat) || !Enum.IsDefined(draft.Protocol) ||
            draft.TimeoutSeconds is < 1 or > 300 || draft.Method is null or { Length: > 32 } ||
            draft.Url is null or { Length: > 8192 } || draft.Body is null or { Length: > 262144 } ||
            draft.GraphQlVariables is null or { Length: > 131072 } || draft.ExpectedStatus is null or { Length: > 8 } ||
            draft.MaximumMilliseconds is null or { Length: > 12 } || draft.JsonPointer is null or { Length: > 8192 } ||
            draft.ExpectedJson is null or { Length: > 8192 } || InvalidFields(draft.Query) || InvalidFields(draft.Headers))
        {
            throw new InvalidDataException("The draft version or one of its request fields is unsupported.");
        }
    }

    /// <summary>Validates the table's row count and each cell's bounds.</summary>
    private static bool InvalidFields(ApiField[]? fields) => fields is null or { Length: > 256 } || fields.Any(field =>
        field is null || field.Name is null or { Length: > 8192 } || field.Value is null or { Length: > 32768 });
}

/// <summary>Writes a selected local output without replacing its destination on cancellation or a failed write.</summary>
internal static class ApiLocalOutput
{
    /// <summary>Writes bytes beside the target and replaces the target only after a completed write.</summary>
    public static async Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken token)
    {
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath) ?? throw new ArgumentException("Select a file destination.", nameof(path));
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        var created = false;
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await file.WriteAsync(bytes, token);
                await file.FlushAsync(token);
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, overwrite: true);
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
