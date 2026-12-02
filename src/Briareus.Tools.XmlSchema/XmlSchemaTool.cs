using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.XmlSchema;

/// <summary>Registers the XML Schema workspace with Briareus.</summary>
public sealed class XmlSchemaTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "xml-schema";

    /// <inheritdoc />
    public string Name => "XML Schema";

    /// <inheritdoc />
    public string Description => "Edit XML, generate XSD, and validate against local schemas.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new XmlSchemaWorkbenchView();
}
