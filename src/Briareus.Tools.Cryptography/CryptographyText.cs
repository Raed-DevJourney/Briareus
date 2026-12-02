using System.Security.Cryptography;
using System.Text;

namespace Briareus.Tools.Cryptography;

/// <summary>Specifies how to decode user-entered data into bytes.</summary>
internal enum CryptoInputEncoding
{
    /// <summary>UTF-8 without a byte-order mark.</summary>
    Utf8,
    /// <summary>Little-endian UTF-16 without a byte-order mark.</summary>
    Utf16LittleEndian,
    /// <summary>Big-endian UTF-16 without a byte-order mark.</summary>
    Utf16BigEndian,
    /// <summary>Strict ASCII.</summary>
    Ascii,
    /// <summary>Hexadecimal text representing bytes.</summary>
    Hex,
    /// <summary>Base64 text representing bytes.</summary>
    Base64
}

/// <summary>Specifies how to display a byte sequence.</summary>
internal enum CryptoOutputEncoding
{
    /// <summary>Hexadecimal using lowercase digits.</summary>
    HexLower,
    /// <summary>Hexadecimal using uppercase digits.</summary>
    HexUpper,
    /// <summary>Standard padded Base64.</summary>
    Base64,
    /// <summary>Unpadded URL-safe Base64.</summary>
    Base64Url
}

/// <summary>Specifies how text input line endings are treated.</summary>
internal enum CryptoLineEndings
{
    /// <summary>Preserves the input.</summary>
    Preserve,
    /// <summary>Converts all line endings to LF.</summary>
    Lf,
    /// <summary>Converts all line endings to CRLF.</summary>
    Crlf
}

/// <summary>Converts strings to exact byte sequences and formats digests or envelopes.</summary>
internal static class CryptographyText
{
    /// <summary>Gets strict, BOM-free UTF-8 for local data.</summary>
    internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    private static readonly Encoding Ascii = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback,
        DecoderFallback.ExceptionFallback);
    private static readonly Encoding Utf16Le = new UnicodeEncoding(false, false, true);
    private static readonly Encoding Utf16Be = new UnicodeEncoding(true, false, true);

    /// <summary>Reads exact bytes after applying the optional text line-ending transformation.</summary>
    internal static byte[] ReadInput(string input, CryptoInputEncoding encoding, CryptoLineEndings lineEndings)
    {
        if (encoding is not (CryptoInputEncoding.Hex or CryptoInputEncoding.Base64))
        {
            input = lineEndings switch
            {
                CryptoLineEndings.Lf => input.ReplaceLineEndings("\n"),
                CryptoLineEndings.Crlf => input.ReplaceLineEndings("\r\n"),
                _ => input
            };
        }

        return encoding switch
        {
            CryptoInputEncoding.Utf8 => Utf8.GetBytes(input),
            CryptoInputEncoding.Utf16LittleEndian => Utf16Le.GetBytes(input),
            CryptoInputEncoding.Utf16BigEndian => Utf16Be.GetBytes(input),
            CryptoInputEncoding.Ascii => Ascii.GetBytes(input),
            CryptoInputEncoding.Hex => ReadHex(input),
            CryptoInputEncoding.Base64 => Convert.FromBase64String(input),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };
    }

    /// <summary>Reads a UTF-8, hexadecimal, or Base64 secret from a clearable character span.</summary>
    internal static byte[] ReadSecret(ReadOnlySpan<char> value, CryptoInputEncoding encoding)
    {
        if (encoding == CryptoInputEncoding.Utf8)
        {
            var bytes = new byte[Utf8.GetByteCount(value)];
            Utf8.GetBytes(value, bytes);
            return bytes;
        }

        var decoded = new byte[value.Length];
        try
        {
            if (encoding == CryptoInputEncoding.Base64)
            {
                if (!Convert.TryFromBase64Chars(value, decoded, out var written))
                {
                    throw new FormatException("The key must be valid Base64.");
                }

                return decoded.AsSpan(0, written).ToArray();
            }

            if (encoding != CryptoInputEncoding.Hex)
            {
                throw new ArgumentOutOfRangeException(nameof(encoding));
            }

            var status = Convert.FromHexString(value.Trim(), decoded, out var consumed, out var count);
            if (status != System.Buffers.OperationStatus.Done || consumed != value.Trim().Length)
            {
                throw new FormatException("The key must contain whole hexadecimal bytes.");
            }

            return decoded.AsSpan(0, count).ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decoded);
        }
    }

    /// <summary>Displays bytes using the selected representation.</summary>
    internal static string Format(ReadOnlySpan<byte> bytes, CryptoOutputEncoding encoding) => encoding switch
    {
        CryptoOutputEncoding.HexLower => Convert.ToHexStringLower(bytes),
        CryptoOutputEncoding.HexUpper => Convert.ToHexString(bytes),
        CryptoOutputEncoding.Base64 => Convert.ToBase64String(bytes),
        CryptoOutputEncoding.Base64Url => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding))
    };

    /// <summary>Decodes displayed bytes using the selected representation.</summary>
    internal static byte[] Decode(string input, CryptoOutputEncoding encoding)
    {
        return encoding switch
        {
            CryptoOutputEncoding.HexLower or CryptoOutputEncoding.HexUpper => ReadHex(input),
            CryptoOutputEncoding.Base64 => Convert.FromBase64String(input),
            CryptoOutputEncoding.Base64Url => ReadBase64Url(input),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding))
        };
    }

    /// <summary>Reads hex and accepts whitespace between bytes.</summary>
    private static byte[] ReadHex(string input) =>
        Convert.FromHexString(string.Concat(input.Where(character => !char.IsWhiteSpace(character))));

    /// <summary>Decodes an unpadded Base64 URL sequence.</summary>
    private static byte[] ReadBase64Url(string input)
    {
        var text = string.Concat(input.Where(character => !char.IsWhiteSpace(character)));
        if (text.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')) ||
            text.Length % 4 == 1)
        {
            throw new FormatException("Enter valid unpadded Base64URL.");
        }

        return Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));
    }
}
