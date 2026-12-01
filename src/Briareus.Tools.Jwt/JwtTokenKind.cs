namespace Briareus.Tools.Jwt;

/// <summary>Describes what the viewer decoded from a compact JOSE token.</summary>
public enum JwtTokenKind
{
    /// <summary>The input is blank.</summary>
    Empty,

    /// <summary>The token has a signature segment whose authenticity remains unverified.</summary>
    Signed,

    /// <summary>The token declares the unsecured algorithm and has an empty signature segment.</summary>
    Unsigned,

    /// <summary>The protected header is readable and the claims are encrypted.</summary>
    Encrypted,

    /// <summary>The input cannot be displayed as a compact JWT.</summary>
    Invalid
}
