namespace Briareus.Tools.Jwt;

/// <summary>Holds the display-ready JSON and decoder status for one token.</summary>
/// <param name="Kind">The outcome of decoding the compact representation.</param>
/// <param name="HeaderJson">Formatted JOSE header JSON when available.</param>
/// <param name="PayloadJson">Formatted claims JSON when available.</param>
/// <param name="Error">A user-facing reason why the input could not be decoded.</param>
public sealed record JwtDecodeResult(
    JwtTokenKind Kind,
    string HeaderJson = "",
    string PayloadJson = "",
    string? Error = null);
