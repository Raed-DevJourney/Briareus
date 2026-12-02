using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Briareus.Tools.Jwt;

/// <summary>Decodes bounded compact JSON Web Tokens for local inspection.</summary>
public static class JwtDecoder
{
    /// <summary>The maximum number of characters accepted for the complete paste.</summary>
    public const int MaximumInputLength = 128 * 1024;

    internal const string InputLimitError = "The input is too long. Paste a token of at most 131,072 characters.";

    private const string Base64UrlAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    private static readonly SearchValues<char> Base64UrlCharacters = SearchValues.Create(Base64UrlAlphabet);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonDocumentOptions JsonParsing = new() { MaxDepth = 64, AllowDuplicateProperties = false };

    // The relaxed encoder is appropriate because the text is shown in a plain text box and never placed in HTML or script.
    private static readonly JsonSerializerOptions JsonDisplay = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Reads the protected header and any plain-text claims without using a signing or encryption key.</summary>
    /// <param name="input">The original token text or a Bearer value.</param>
    /// <returns>A result suitable for displaying decoded and untrusted content.</returns>
    public static JwtDecodeResult Decode(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Length > MaximumInputLength)
        {
            return Invalid(InputLimitError);
        }

        var token = input.AsSpan().Trim();
        if (token.IsEmpty)
        {
            return new JwtDecodeResult(JwtTokenKind.Empty);
        }

        const string bearerPrefix = "Bearer ";
        if (token.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            token = token[bearerPrefix.Length..].TrimStart();
        }

        var segments = token.ToString().Split('.', 6);
        if (segments.Length is not (3 or 5))
        {
            return Invalid("Paste one complete compact JWT. It must have three segments or five segments separated by periods.");
        }

        try
        {
            using var header = ReadJsonObject(segments[0], "The protected header");
            var algorithm = RequiredHeaderString(header.RootElement, "alg");

            return segments.Length == 3
                ? DecodeJws(segments, header.RootElement, algorithm)
                : DecodeJwe(segments, header.RootElement, algorithm);
        }
        catch (FormatException exception)
        {
            return Invalid(exception.Message);
        }
    }

    /// <summary>Reads a protected header and a JSON claims set from a JWS.</summary>
    private static JwtDecodeResult DecodeJws(string[] segments, JsonElement header, string algorithm)
    {
        if (header.TryGetProperty("b64", out var b64) && b64.ValueKind != JsonValueKind.True)
        {
            throw new FormatException("JWT claims must use base64url encoding. The header’s b64 value must be true when present.");
        }

        var unsigned = string.Equals(algorithm, "none", StringComparison.Ordinal);
        if (unsigned && segments[2].Length > 0)
        {
            throw new FormatException("A token declaring the none algorithm must have an empty signature segment.");
        }

        if (!unsigned)
        {
            CheckSegment(segments[2], "The signature");
        }

        using var payload = ReadJsonObject(segments[1], "The claims");
        return new JwtDecodeResult(
            unsigned ? JwtTokenKind.Unsigned : JwtTokenKind.Signed,
            FormatJson(header),
            FormatJson(payload.RootElement));
    }

    /// <summary>Reads the protected header from a JWE and leaves its encrypted claims undisplayed.</summary>
    private static JwtDecodeResult DecodeJwe(string[] segments, JsonElement header, string algorithm)
    {
        if (string.Equals(algorithm, "none", StringComparison.Ordinal))
        {
            throw new FormatException("An encrypted token must declare a key management algorithm in its header.");
        }

        _ = RequiredHeaderString(header, "enc");
        CheckSegment(segments[1], "The encrypted key", allowEmpty: true);
        CheckSegment(segments[2], "The initialization vector", allowEmpty: true);
        CheckSegment(segments[3], "The encrypted claims");
        CheckSegment(segments[4], "The authentication tag");

        return new JwtDecodeResult(JwtTokenKind.Encrypted, FormatJson(header));
    }

    /// <summary>Reads a required, nonempty string value from a protected header.</summary>
    private static string RequiredHeaderString(JsonElement header, string name)
    {
        if (header.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        throw new FormatException($"The protected header must contain a nonempty {name} string.");
    }

    /// <summary>Reads a strict UTF-8 JSON object from an unpadded base64url segment.</summary>
    private static JsonDocument ReadJsonObject(string segment, string label)
    {
        CheckSegment(segment, label);

        try
        {
            var remainder = segment.Length % 4;
            var base64 = segment.Replace('-', '+').Replace('_', '/');
            if (remainder != 0)
            {
                base64 += new string('=', 4 - remainder);
            }

            var text = StrictUtf8.GetString(Convert.FromBase64String(base64));
            var document = JsonDocument.Parse(text, JsonParsing);
            try
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new FormatException($"{label} must contain a JSON object.");
                }

                CheckJsonStrings(document.RootElement);
                return document;
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }
        catch (DecoderFallbackException)
        {
            throw new FormatException($"{label} must use valid UTF-8 text.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            throw new FormatException($"{label} must contain valid JSON with valid Unicode, unique property names, and at most 64 nesting levels.");
        }
    }

    /// <summary>Forces JSON strings and property names to decode before formatting a parsed object.</summary>
    private static void CheckJsonStrings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    CheckJsonStrings(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CheckJsonStrings(item);
                }
                break;
            case JsonValueKind.String:
                _ = element.GetString();
                break;
        }
    }

    /// <summary>Checks that a compact segment contains only canonical unpadded base64url characters.</summary>
    private static void CheckSegment(string segment, string label, bool allowEmpty = false)
    {
        if (segment.Length == 0 && !allowEmpty)
        {
            throw new FormatException($"{label} segment is missing.");
        }

        var remainder = segment.Length % 4;
        if (remainder == 1 || segment.AsSpan().ContainsAnyExcept(Base64UrlCharacters) ||
            (remainder is 2 or 3 && (Base64UrlAlphabet.IndexOf(segment[^1]) & (remainder == 2 ? 15 : 3)) != 0))
        {
            throw new FormatException($"{label} must use unpadded base64url encoding.");
        }
    }

    /// <summary>Formats a parsed object for read-only display without interpreting its claims.</summary>
    private static string FormatJson(JsonElement document) =>
        EscapeFormatCharacters(JsonSerializer.Serialize(document, JsonDisplay));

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

    /// <summary>Creates an error result without retaining the submitted token.</summary>
    private static JwtDecodeResult Invalid(string error) => new(JwtTokenKind.Invalid, Error: error);
}
