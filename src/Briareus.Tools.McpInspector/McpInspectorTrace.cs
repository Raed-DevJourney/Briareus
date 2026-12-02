using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Briareus.Tools.McpInspector;

/// <summary>Collects and correlates bounded, secret-redacted MCP traffic for local inspection.</summary>
internal sealed class McpInspectorTrace
{
    private const int Capacity = 400;
    private const int MaximumPayload = 24_000;
    private const int MaximumAnalyzedPayload = 256_000;
    private const int MaximumMetadata = 1024;
    private const int MaximumImportChars = 32 * 1024 * 1024;
    private const int FormatVersion = 1;
    private static readonly JsonSerializerOptions TraceJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private readonly object sync = new();
    private readonly McpInspectorRedactor redactor;
    private readonly Queue<McpInspectorTraceEntry> items = new(Capacity);
    private readonly Dictionary<(string Direction, string Id), PendingRequest> pending = new();

    /// <summary>Creates an empty trace and registers its ephemeral credential values.</summary>
    internal McpInspectorTrace(IEnumerable<string>? secrets = null) => redactor = new McpInspectorRedactor(secrets);

    /// <summary>Returns the current chronological trace as an independent snapshot.</summary>
    internal IReadOnlyList<McpInspectorTraceEntry> Items
    {
        get
        {
            lock (sync)
            {
                return items.ToArray();
            }
        }
    }

    /// <summary>Clears the displayed frames and any unresolved correlations.</summary>
    internal void Clear()
    {
        lock (sync)
        {
            items.Clear();
            pending.Clear();
        }
    }

    /// <summary>Records one transport event without publishing unredacted payloads.</summary>
    internal void Record(McpInspectorWireEvent message)
    {
        var bytes = Encoding.UTF8.GetByteCount(message.Payload);
        var direction = BoundedText(message.Direction, 32);
        var details = NullableText(message.TransportDetails, MaximumMetadata);
        if (message.Payload.Length > MaximumAnalyzedPayload ||
            message.TransportDetails?.Contains("Capture truncated", StringComparison.Ordinal) == true)
        {
            Append(new McpInspectorTraceEntry(message.Timestamp, direction, "Omitted", string.Empty, null, null, bytes,
                "The frame exceeded the trace analysis limit.", details, "The payload is omitted from the saved trace."));
            return;
        }

        if (direction is not ("Sent" or "Received"))
        {
            var kind = direction == "stderr" ? "Console" : "Transport";
            Append(new McpInspectorTraceEntry(message.Timestamp, direction, kind, string.Empty, null, null, bytes,
                BoundedText(message.Payload, MaximumPayload), details, null));
            return;
        }

        try
        {
            using var json = JsonDocument.Parse(message.Payload);
            var envelope = McpInspectorEnvelope.Inspect(json.RootElement);
            var safePayload = Limit(redactor.Json(json.RootElement), MaximumPayload);
            lock (sync)
            {
                var (method, duration, issue) = Correlate(message.Timestamp, direction, envelope);
                AppendLocked(new McpInspectorTraceEntry(message.Timestamp, direction, envelope.Kind,
                    BoundedText(method, MaximumMetadata), NullableText(envelope.Id, MaximumMetadata), duration,
                    bytes, safePayload, details, issue));
            }
        }
        catch (JsonException)
        {
            Append(new McpInspectorTraceEntry(message.Timestamp, direction, "Invalid", string.Empty, null, null, bytes,
                BoundedText(message.Payload, MaximumPayload), details, "The transport frame is not valid JSON."));
        }
    }

    /// <summary>Serializes the already-redacted trace into a portable review file.</summary>
    internal string ExportJson() => JsonSerializer.Serialize(
        new TraceDocument(FormatVersion, DateTimeOffset.UtcNow, Items), TraceJson);

    /// <summary>Replaces the displayed trace with a bounded, sanitized offline snapshot.</summary>
    internal void Import(string json)
    {
        if (json.Length > MaximumImportChars)
        {
            throw new InvalidDataException("Select an Inspector trace smaller than 32 million characters.");
        }

        TraceDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<TraceDocument>(json, TraceJson);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The file is not a valid MCP Inspector trace.", exception);
        }

        if (document is not { Version: FormatVersion, Entries.Count: <= Capacity } ||
            document.Entries.Any(entry => entry is null))
        {
            throw new InvalidDataException("The trace format or entry count is unsupported.");
        }

        var imported = document.Entries.Select(SanitizeImported).ToArray();
        lock (sync)
        {
            items.Clear();
            pending.Clear();
            foreach (var entry in imported)
            {
                AppendLocked(entry);
            }
        }
    }

    /// <summary>Matches a reply to the request from the opposite direction.</summary>
    private (string Method, double? Duration, string? Issue) Correlate(DateTimeOffset timestamp, string direction,
        McpInspectorEnvelope envelope)
    {
        if (envelope.IdKey is not { } id)
        {
            return (envelope.Method, null, envelope.Issue);
        }

        if (envelope.Kind == "Request")
        {
            var key = (direction, id);
            if (!pending.TryAdd(key, new PendingRequest(timestamp, envelope.Method)))
            {
                return (envelope.Method, null, CombineIssue(envelope.Issue, "A pending request already uses this ID."));
            }

            if (pending.Count > Capacity)
            {
                pending.Remove(pending.MinBy(entry => entry.Value.Timestamp).Key);
            }
        }
        else if (envelope.Kind is "Response" or "Error")
        {
            var originalDirection = direction == "Received" ? "Sent" : "Received";
            if (pending.Remove((originalDirection, id), out var request))
            {
                return (request.Method, Math.Max(0, (timestamp - request.Timestamp).TotalMilliseconds), envelope.Issue);
            }
        }

        return (envelope.Method, null, envelope.Issue);
    }

    /// <summary>Redacts an imported entry and restricts it to expected presentation bounds.</summary>
    private McpInspectorTraceEntry SanitizeImported(McpInspectorTraceEntry item) => item with
    {
        Direction = BoundedText(item.Direction ?? string.Empty, 32),
        Kind = BoundedText(item.Kind ?? string.Empty, 32),
        Method = BoundedText(item.Method ?? string.Empty, MaximumMetadata),
        Id = NullableText(item.Id, MaximumMetadata),
        Payload = RedactImportedPayload(item.Payload ?? string.Empty),
        Details = NullableText(item.Details, MaximumMetadata),
        Issue = NullableText(item.Issue, MaximumMetadata),
        ByteCount = Math.Max(0, item.ByteCount),
        LatencyMilliseconds = item.LatencyMilliseconds is >= 0 and < double.PositiveInfinity ? item.LatencyMilliseconds : null
    };

    /// <summary>Handles both structural JSON and free text in an imported event.</summary>
    private string RedactImportedPayload(string payload)
    {
        if (payload.Length <= MaximumAnalyzedPayload)
        {
            try
            {
                using var root = JsonDocument.Parse(payload);
                return Limit(redactor.Json(root.RootElement), MaximumPayload);
            }
            catch (JsonException)
            {
                // Console frames and truncated previews are stored as plain text.
            }
        }

        return BoundedText(payload, MaximumPayload);
    }

    /// <summary>Enqueues one item when the transport callback may be on a worker thread.</summary>
    private void Append(McpInspectorTraceEntry entry)
    {
        lock (sync)
        {
            AppendLocked(entry);
        }
    }

    /// <summary>Enqueues one item while the caller holds the trace lock.</summary>
    private void AppendLocked(McpInspectorTraceEntry entry)
    {
        if (items.Count == Capacity)
        {
            items.Dequeue();
        }
        items.Enqueue(entry);
    }

    /// <summary>Applies the trace's text redaction and presentation limits.</summary>
    private string BoundedText(string value, int limit) =>
        value.Length > MaximumAnalyzedPayload ? "Text exceeded the trace limit." : Limit(redactor.Text(value), limit);

    /// <summary>Redacts an optional field without inventing a value for an absent field.</summary>
    private string? NullableText(string? value, int limit) => value is null ? null : BoundedText(value, limit);

    /// <summary>Limits a preview and labels a shortened value.</summary>
    private static string Limit(string text, int maximum) => text.Length <= maximum ? text :
        text[..(char.IsHighSurrogate(text[maximum - 1]) ? maximum - 1 : maximum)] + "\n[Trace preview shortened]";

    /// <summary>Preserves an earlier structural warning while adding a correlation issue.</summary>
    private static string CombineIssue(string? earlier, string next) => earlier is null ? next : $"{earlier} {next}";

    /// <summary>Remembers the metadata needed to time the matching response.</summary>
    private sealed record PendingRequest(DateTimeOffset Timestamp, string Method);

    /// <summary>Contains the portable transcript and its file format version.</summary>
    private sealed record TraceDocument(int Version, DateTimeOffset ExportedAt, IReadOnlyList<McpInspectorTraceEntry> Entries);
}
