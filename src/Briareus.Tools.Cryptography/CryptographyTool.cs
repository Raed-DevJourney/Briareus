using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.Cryptography;

/// <summary>Registers the offline cryptography workspace with the Briareus host.</summary>
public sealed class CryptographyTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "cryptography";

    /// <inheritdoc />
    public string Name => "Hashing & Encryption";

    /// <inheritdoc />
    public string Description => "Compute and verify digests or encrypt and decrypt text and files locally.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new CryptographyView();
}
