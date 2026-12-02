using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;

namespace Briareus.Tools.ApiClient;

/// <summary>Presents a captured HTTP result as data and evaluates local expectations.</summary>
internal static class ApiResponseInspector
{
    private const int PreviewByteLimit = 128 * 1024;
    private const int HexByteLimit = 4096;

    // The relaxed encoder is appropriate because the text is shown in a plain text box and never placed in HTML or script.
    private static readonly JsonSerializerOptions FormattedJson = new()
    {
        WriteIndented = true,
        MaxDepth = 64,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Builds a bounded text or hexadecimal preview of the captured response.</summary>
    public static string DisplayBody(ApiResponse response, bool format)
    {
        if (response.Body.Length == 0)
        {
            return "The response body is empty.";
        }

        if (!IsText(response))
        {
            return DisplayHex(response.Body);
        }

        var encoding = DetectEncoding(response);
        var decoded = encoding.GetString(response.Body, 0, Math.Min(response.Body.Length, PreviewByteLimit)).TrimStart('\uFEFF');
        if (response.Body.Length > PreviewByteLimit)
        {
            return $"{decoded}{Environment.NewLine}{Environment.NewLine}[Preview limited to the first 128 KiB. Save the response to retain all bytes.]";
        }

        if (!format)
        {
            return decoded;
        }

        try
        {
            var type = response.ContentType ?? string.Empty;
            if (type.Contains("json", StringComparison.OrdinalIgnoreCase) || decoded.TrimStart().StartsWith('{') ||
                decoded.TrimStart().StartsWith('['))
            {
                using var document = JsonDocument.Parse(decoded);
                return EscapeFormatCharacters(JsonSerializer.Serialize(document.RootElement, FormattedJson));
            }

            if (type.Contains("xml", StringComparison.OrdinalIgnoreCase))
            {
                return ApiClientTransport.ReadXml(decoded, preserveWhitespace: false).ToString();
            }
        }
        catch (Exception error) when (error is JsonException or XmlException)
        {
            return decoded;
        }

        return decoded;
    }

    /// <summary>Replaces invisible Unicode format characters with JSON escapes so hidden or reordered text stays visible.</summary>
    /// <remarks>Such characters can only occur inside string values of serialized JSON, where an escape is equivalent.</remarks>
    private static string EscapeFormatCharacters(string json)
    {
        StringBuilder? escaped = null;

        for (var index = 0; index < json.Length; index++)
        {
            var character = json[index];
            if (char.GetUnicodeCategory(character) != UnicodeCategory.Format)
            {
                escaped?.Append(character);
                continue;
            }

            escaped ??= new StringBuilder(json, 0, index, json.Length + 16);
            escaped.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
        }

        return escaped?.ToString() ?? json;
    }

    /// <summary>Determines whether to render bytes as text based on the media type or an undeclared UTF-8 sample.</summary>
    private static bool IsText(ApiResponse response)
    {
        if (response.ContentType is { } type)
        {
            return type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                   type.Contains("json", StringComparison.OrdinalIgnoreCase) ||
                   type.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
                   type.Contains("javascript", StringComparison.OrdinalIgnoreCase) ||
                   type.Contains("yaml", StringComparison.OrdinalIgnoreCase);
        }

        var sample = response.Body.AsSpan(0, Math.Min(256, response.Body.Length));
        return !sample.Contains((byte)0) && string.Create(sample.Length, sample.ToArray(), static (characters, bytes) =>
        {
            for (var index = 0; index < characters.Length; index++)
            {
                characters[index] = (char)bytes[index];
            }
        }).All(character => !char.IsControl(character) || character is '\t' or '\r' or '\n' || character >= 0x80);
    }

    /// <summary>Gets the encoding declared by the response, with BOM detection and UTF-8 fallback.</summary>
    private static Encoding DetectEncoding(ApiResponse response)
    {
        if (!string.IsNullOrWhiteSpace(response.Charset))
        {
            try
            {
                return Encoding.GetEncoding(response.Charset.Trim('"'));
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            {
                // Preserve access to the original bytes even when the server declares an unknown encoding.
            }
        }

        return response.Body.AsSpan() switch
        {
            [0xFF, 0xFE, 0, 0, ..] => Encoding.UTF32,
            [0, 0, 0xFE, 0xFF, ..] => new UTF32Encoding(bigEndian: true, byteOrderMark: false),
            [0xFF, 0xFE, ..] => Encoding.Unicode,
            [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8
        };
    }

    /// <summary>Formats a limited number of bytes with offsets and an ASCII column.</summary>
    private static string DisplayHex(byte[] body)
    {
        var preview = new StringBuilder();
        var count = Math.Min(body.Length, HexByteLimit);
        for (var offset = 0; offset < count; offset += 16)
        {
            var length = Math.Min(16, count - offset);
            preview.Append(CultureInfo.InvariantCulture, $"{offset:X8}  ");
            for (var index = 0; index < 16; index++)
            {
                preview.Append(index < length ? $"{body[offset + index]:X2} " : "   ");
            }
            preview.Append(' ');
            for (var index = 0; index < length; index++)
            {
                var value = body[offset + index];
                preview.Append(value is >= 32 and <= 126 ? (char)value : '.');
            }
            preview.AppendLine();
        }

        if (body.Length > HexByteLimit)
        {
            preview.Append("[Hex preview limited to the first 4 KiB. Save the response to retain all bytes.]");
        }
        return preview.ToString();
    }

    /// <summary>Validates and evaluates opt-in status, timing, and JSON Pointer equality assertions.</summary>
    public static string Evaluate(ApiRequestDraft draft, ApiResponse response)
    {
        var messages = new List<string>();
        if (draft.ExpectedStatus.Length > 0)
        {
            if (int.TryParse(draft.ExpectedStatus, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedStatus) &&
                expectedStatus is >= 100 and <= 599)
            {
                var status = (int)response.Status;
                messages.Add(ResultText(status == expectedStatus, $"Status expected {expectedStatus}, received {status}."));
            }
            else
            {
                messages.Add("Check error  •  Enter an expected HTTP status from 100 to 599.");
            }
        }

        if (draft.MaximumMilliseconds.Length > 0)
        {
            if (int.TryParse(draft.MaximumMilliseconds, NumberStyles.None, CultureInfo.InvariantCulture, out var maximum) && maximum > 0)
            {
                messages.Add(ResultText(response.Elapsed.TotalMilliseconds <= maximum,
                    $"Time limit {maximum:N0} ms, received {response.Elapsed.TotalMilliseconds:N0} ms."));
            }
            else
            {
                messages.Add("Check error  •  Enter a positive duration in milliseconds.");
            }
        }

        if (draft.JsonPointer.Length > 0 || draft.ExpectedJson.Length > 0)
        {
            messages.Add(EvaluatePointer(draft, response));
        }

        return messages.Count == 0 ? "Enter a status, duration, or JSON Pointer check, then send a request or evaluate the current response." :
            string.Join(Environment.NewLine, messages);
    }

    /// <summary>Checks a JSON response path against an expected JSON literal.</summary>
    private static string EvaluatePointer(ApiRequestDraft draft, ApiResponse response)
    {
        if (response.Body.Length > 1024 * 1024)
        {
            return "Check error  •  JSON equality is available for responses up to 1 MiB.";
        }

        try
        {
            using var expected = JsonDocument.Parse(draft.ExpectedJson);
            var source = DetectEncoding(response).GetString(response.Body).TrimStart('\uFEFF');
            using var actual = JsonDocument.Parse(source);
            var found = TryReadPointer(actual.RootElement, draft.JsonPointer, out var value);
            var pointerName = draft.JsonPointer.Length == 0 ? "(root)" : draft.JsonPointer;
            return ResultText(found && JsonElement.DeepEquals(expected.RootElement, value), $"JSON value at {pointerName}.");
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return "Check error  •  The response, expected value, or JSON Pointer is invalid.";
        }
    }

    /// <summary>Follows an RFC 6901 JSON Pointer through objects and arrays.</summary>
    internal static bool TryReadPointer(JsonElement root, string pointer, out JsonElement found)
    {
        found = root;
        if (pointer.Length == 0)
        {
            return true;
        }

        if (!pointer.StartsWith('/'))
        {
            throw new ArgumentException("A JSON Pointer starts with /.", nameof(pointer));
        }

        foreach (var segment in pointer[1..].Split('/'))
        {
            var key = DecodeSegment(segment);
            if (found.ValueKind == JsonValueKind.Object && found.TryGetProperty(key, out var property))
            {
                found = property;
            }
            else if (found.ValueKind == JsonValueKind.Array &&
                (key.Length == 1 || !key.StartsWith('0')) &&
                int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) &&
                index < found.GetArrayLength())
            {
                found = found[index];
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Decodes the two defined JSON Pointer escape sequences.</summary>
    private static string DecodeSegment(string segment)
    {
        for (var index = 0; index < segment.Length; index++)
        {
            if (segment[index] == '~' && (++index == segment.Length || segment[index] is not ('0' or '1')))
            {
                throw new ArgumentException("A JSON Pointer escape must be ~0 or ~1.", nameof(segment));
            }
        }

        return segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
    }

    /// <summary>Labels a result in words for all display and assistive contexts.</summary>
    private static string ResultText(bool passed, string message) => $"{(passed ? "Pass" : "Fail")}  •  {message}";
}
