using System.Text;
using System.Text.Json;
using Briareus.Tools.Jwt;
using Xunit;

namespace Briareus.Tests;

/// <summary>Tests bounded JWT decoding with synthetic token content.</summary>
public sealed class JwtDecoderTests
{
    private const string SignedHeader = """{"alg":"HS256","typ":"JWT"}""";
    private const string EmptyClaims = "{}";
    private const string SignatureSegment = "c2ln";

    /// <summary>Preserves Unicode and the precision of large JSON numbers while displaying the claims.</summary>
    [Fact]
    public void DecodesUnicodeClaimsAndExactIntegers()
    {
        var token = BuildJws(SignedHeader, """{"sub":"東京","counter":9007199254740993,"aud":["api","web"]}""");

        var result = JwtDecoder.Decode(token);

        Assert.Equal(JwtTokenKind.Signed, result.Kind);
        Assert.Null(result.Error);
        using var header = JsonDocument.Parse(result.HeaderJson);
        using var claims = JsonDocument.Parse(result.PayloadJson);
        Assert.Equal("HS256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal("東京", claims.RootElement.GetProperty("sub").GetString());
        Assert.Equal(9007199254740993, claims.RootElement.GetProperty("counter").GetInt64());
        Assert.Equal(2, claims.RootElement.GetProperty("aud").GetArrayLength());
        Assert.Contains("\n  \"sub\"", result.PayloadJson);
    }

    /// <summary>Shows ordinary punctuation and scripts as written, and invisible format characters as visible escapes.</summary>
    [Fact]
    public void DisplaysReadableTextAndEscapesInvisibleFormatCharacters()
    {
        const string name = "O'Brien <admin> a+b & café 東京";
        const string spoofed = "user\u202Enimda\u200B\u00AD";
        var token = BuildJws(SignedHeader, JsonSerializer.Serialize(new { name, spoofed }));

        var result = JwtDecoder.Decode(token);

        Assert.Equal(JwtTokenKind.Signed, result.Kind);
        Assert.Contains(name, result.PayloadJson, StringComparison.Ordinal);
        Assert.Contains("""user\u202Enimda\u200B\u00AD""", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\u200B", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\u00AD", result.PayloadJson, StringComparison.Ordinal);
        using var claims = JsonDocument.Parse(result.PayloadJson);
        Assert.Equal(spoofed, claims.RootElement.GetProperty("spoofed").GetString());
    }

    /// <summary>Accepts a compact token inside a Bearer authorization value.</summary>
    [Fact]
    public void AcceptsBearerPrefixAndSurroundingWhitespace()
    {
        var token = " \t bEaReR   " + BuildJws(SignedHeader, EmptyClaims) + "\r\n";

        Assert.Equal(JwtTokenKind.Signed, JwtDecoder.Decode(token).Kind);
    }

    /// <summary>Recognizes the unsecured JWT representation.</summary>
    [Fact]
    public void DecodesUnsignedTokenWithAnEmptySignature()
    {
        var result = JwtDecoder.Decode(BuildJws("""{"alg":"none"}""", EmptyClaims, ""));

        Assert.Equal(JwtTokenKind.Unsigned, result.Kind);
        Assert.Equal("{}", result.PayloadJson);
    }

    /// <summary>Displays only the protected header of an encrypted compact token.</summary>
    [Fact]
    public void DecodesOnlyTheHeaderOfAnEncryptedToken()
    {
        var token = Encode("""{"alg":"dir","enc":"A256GCM"}""") + "..AQ.Ag.Aw";

        var result = JwtDecoder.Decode(token);

        Assert.Equal(JwtTokenKind.Encrypted, result.Kind);
        Assert.Contains("A256GCM", result.HeaderJson);
        Assert.Empty(result.PayloadJson);
        Assert.Null(result.Error);
    }

    /// <summary>Distinguishes an empty input from a malformed token.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\t \r\n")]
    public void TreatsBlankInputAsEmpty(string input)
    {
        var result = JwtDecoder.Decode(input);

        Assert.Equal(JwtTokenKind.Empty, result.Kind);
        Assert.Null(result.Error);
    }

    /// <summary>Requires three or five segments and keeps malformed input out of the error message.</summary>
    [Theory]
    [InlineData("private-paste")]
    [InlineData("private-paste.two")]
    [InlineData("private-paste.two.three.four")]
    [InlineData("private-paste.two.three.four.five.six")]
    public void RejectsInvalidSegmentCountsWithoutEchoingInput(string input)
    {
        var result = JwtDecoder.Decode(input);

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("three segments or five segments", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("private-paste", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.HeaderJson);
        Assert.Empty(result.PayloadJson);
    }

    /// <summary>Rejects noncanonical encodings and separators in compact segments.</summary>
    [Theory]
    [InlineData("A")]
    [InlineData("AQ==")]
    [InlineData("A+")]
    [InlineData("A/")]
    [InlineData("A Q")]
    [InlineData("A\r\nQ")]
    [InlineData("AR")]
    public void RejectsInvalidBase64Url(string signature)
    {
        var result = JwtDecoder.Decode(BuildJws(SignedHeader, EmptyClaims, signature));

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("signature", result.Error, StringComparison.Ordinal);
        Assert.Contains("base64url", result.Error, StringComparison.Ordinal);
    }

    /// <summary>Checks the unsecured signature convention and deliberately rejects unencoded JWT claims.</summary>
    [Theory]
    [InlineData("{\"alg\":\"none\"}", SignatureSegment, "empty signature segment")]
    [InlineData(SignedHeader, "", "signature segment is missing")]
    [InlineData("{\"alg\":\"HS256\",\"b64\":false}", SignatureSegment, "b64 value must be true")]
    [InlineData("{\"alg\":false}", SignatureSegment, "nonempty alg string")]
    [InlineData("{}", SignatureSegment, "nonempty alg string")]
    public void RejectsInconsistentHeaderAndSignature(string header, string signature, string errorFragment)
    {
        var result = JwtDecoder.Decode(BuildJws(header, EmptyClaims, signature));

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains(errorFragment, result.Error, StringComparison.Ordinal);
    }

    /// <summary>Requires an object with valid JSON, Unicode, and unique property names.</summary>
    [Theory]
    [InlineData("[1,2]", "JSON object")]
    [InlineData("{\"sub\":1,\"sub\":2}", "unique property names")]
    [InlineData("{\"sub\":\"\\ud800\"}", "valid Unicode")]
    [InlineData("{\"sub\":}", "valid JSON")]
    public void RejectsNonObjectAndMalformedClaims(string payload, string errorFragment)
    {
        var result = JwtDecoder.Decode(BuildJws(SignedHeader, payload));

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("claims", result.Error, StringComparison.Ordinal);
        Assert.Contains(errorFragment, result.Error, StringComparison.Ordinal);
    }

    /// <summary>Rejects malformed UTF-8 bytes inside otherwise plausible claims.</summary>
    [Fact]
    public void RejectsInvalidUtf8()
    {
        var token = $"{Encode(SignedHeader)}.{Encode([123, 34, 110, 34, 58, 34, 255, 34, 125])}.{SignatureSegment}";

        var result = JwtDecoder.Decode(token);

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("valid UTF-8", result.Error, StringComparison.Ordinal);
    }

    /// <summary>Rejects excessive JSON nesting before attempting to display it.</summary>
    [Fact]
    public void RejectsExcessiveNesting()
    {
        var payload = "{\"nested\":" + new string('[', 65) + "1" + new string(']', 65) + "}";

        var result = JwtDecoder.Decode(BuildJws(SignedHeader, payload));

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("64 nesting levels", result.Error, StringComparison.Ordinal);
    }

    /// <summary>Applies the input limit before token allocation or decoding.</summary>
    [Fact]
    public void RejectsAnOversizedPaste()
    {
        var result = JwtDecoder.Decode(new string('x', JwtDecoder.MaximumInputLength + 1));

        Assert.Equal(JwtTokenKind.Invalid, result.Kind);
        Assert.Contains("131,072", result.Error, StringComparison.Ordinal);
    }

    /// <summary>Builds a synthetic compact JWS from JSON and an optional signature segment.</summary>
    private static string BuildJws(string header, string payload, string signature = SignatureSegment) =>
        $"{Encode(header)}.{Encode(payload)}.{signature}";

    /// <summary>Encodes fixture text as unpadded base64url.</summary>
    private static string Encode(string text) => Encode(Encoding.UTF8.GetBytes(text));

    /// <summary>Encodes fixture bytes as unpadded base64url.</summary>
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
