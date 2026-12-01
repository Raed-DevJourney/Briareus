using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.Base64;

/// <summary>Registers the offline Base64 workspace with the Briareus host.</summary>
public sealed class Base64ConverterTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "base64-converter";

    /// <inheritdoc />
    public string Name => "Base64 Converter";

    /// <inheritdoc />
    public string Description => "Encode text, images, and files, or decode Base64 to text and images.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new Base64ConverterView();
}
