using System.IO;
using System.Text;
using Briareus.Tools.XmlSchema;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises XML inference, local XSD validation, and validation safety boundaries.</summary>
public sealed class XmlSchemaOperationsTests
{
    private const string InventorySchema = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="inventory">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="count" type="xs:positiveInteger" />
              </xs:sequence>
              <xs:attribute name="site" type="xs:string" use="required" />
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    /// <summary>Confirms inferred schemas validate the sample and retain a sensible primitive type.</summary>
    [Fact]
    public void InfersAndValidatesTheSample()
    {
        const string sample = """
            <inventory site="beirut">
              <count>5</count>
            </inventory>
            """;
        var inference = XmlSchemaOperations.Infer(sample);

        Assert.True(inference.IsWellFormed);
        Assert.Empty(inference.Diagnostics);
        var generated = Assert.Single(inference.Schemas);
        Assert.Equal("schema.xsd", generated.Name);
        Assert.Contains("xs:unsignedByte", generated.Text);
        Assert.Empty(XmlSchemaOperations.Validate(sample, inference.Schemas));
    }

    /// <summary>Confirms XML syntax faults carry source coordinates and produce no schema.</summary>
    [Fact]
    public void ReportsMismatchedXmlTagsAndTheirLocation()
    {
        var result = XmlSchemaOperations.Infer("<inventory>\n  <count>2</inventory>");

        Assert.False(result.IsWellFormed);
        Assert.Empty(result.Schemas);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(XmlDiagnosticSource.Xml, diagnostic.Source);
        Assert.Equal(2, diagnostic.Line);
        Assert.True(diagnostic.Column > 0);
    }

    /// <summary>Checks that inference validates trailing XML and rejects multiple roots.</summary>
    [Fact]
    public void DoesNotInferFromOnlyTheFirstOfMultipleRoots()
    {
        var result = XmlSchemaOperations.Infer("<inventory/>\n<extra/>");

        Assert.False(result.IsWellFormed);
        Assert.Empty(result.Schemas);
        Assert.Equal(2, Assert.Single(result.Diagnostics).Line);
    }

    /// <summary>Confirms structure errors can be distinguished from malformed XML.</summary>
    [Fact]
    public void ReportsSchemaTypeAndRequiredAttributeErrorsInXml()
    {
        const string sample = """
            <inventory>
              <count>none</count>
            </inventory>
            """;
        var diagnostics = XmlSchemaOperations.Validate(sample, [new("inventory.xsd", InventorySchema)]);

        Assert.True(diagnostics.Count >= 2);
        Assert.All(diagnostics, item => Assert.Equal(XmlDiagnosticSource.Xml, item.Source));
        Assert.Contains(diagnostics, item => item.Line == 1 && !item.IsWarning);
        Assert.Contains(diagnostics, item => item.Line == 2 && !item.IsWarning);
    }

    /// <summary>Prevents declaring unrelated or namespaced roots valid through warning-only defaults.</summary>
    [Theory]
    [InlineData("<document/>")]
    [InlineData("<inventory xmlns='urn:unexpected'/>")]
    public void RequiresARootElementDeclaration(string source)
    {
        var diagnostic = Assert.Single(XmlSchemaOperations.Validate(source, [new("inventory.xsd", InventorySchema)]));

        Assert.Equal(XmlDiagnosticSource.Xml, diagnostic.Source);
        Assert.False(diagnostic.IsWarning);
        Assert.Contains("do not declare the root", diagnostic.Message);
    }

    /// <summary>Reports schema diagnostics in the XSD input separately from XML issues.</summary>
    [Fact]
    public void PlacesMalformedXsdDiagnosticsInTheSchemaEditor()
    {
        const string incomplete = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
                <xs:element>
            </xs:schema>
            """;
        var diagnostic = Assert.Single(XmlSchemaOperations.Validate("<inventory/>", [new("bad.xsd", incomplete)]));

        Assert.Equal(XmlDiagnosticSource.Schema, diagnostic.Source);
        Assert.Equal(0, diagnostic.SchemaIndex);
        Assert.Equal(3, diagnostic.Line);
    }

    /// <summary>Confirms distinct XML namespaces produce a primary schema and linked companion schemas.</summary>
    [Fact]
    public void GeneratesAllSelectedNamespaceSchemas()
    {
        var result = XmlSchemaOperations.Infer("""
            <app:catalog xmlns:app="urn:catalog" xmlns:p="urn:products">
              <p:product id="cam-2"/>
            </app:catalog>
            """);

        Assert.True(result.IsWellFormed);
        Assert.Empty(result.Diagnostics);
        Assert.Collection(result.Schemas, primary =>
        {
            Assert.Equal("urn:catalog", primary.TargetNamespace);
            Assert.Contains("schemaLocation=\"schema-2.xsd\"", primary.Text);
        }, companion => Assert.Equal("urn:products", companion.TargetNamespace));
        Assert.Empty(XmlSchemaOperations.Validate("""
            <app:catalog xmlns:app="urn:catalog" xmlns:p="urn:products">
              <p:product id="cam-2"/>
            </app:catalog>
            """, result.Schemas));
    }

    /// <summary>Infers a schema for XML that uses the reserved xml attributes and validates the sample with it.</summary>
    [Theory]
    [InlineData("""<note xml:lang="en"><line>5</line></note>""")]
    [InlineData("""<note xml:space="preserve"><line xml:lang="fr">5</line></note>""")]
    [InlineData("""<n:note xmlns:n="urn:notes" xml:lang="en" xml:id="first"><n:line>5</n:line></n:note>""")]
    public void InfersAndValidatesReservedXmlAttributes(string sample)
    {
        var inference = XmlSchemaOperations.Infer(sample);

        Assert.True(inference.IsWellFormed);
        Assert.Empty(inference.Diagnostics);
        var generated = Assert.Single(inference.Schemas);
        Assert.Contains("ref=\"xml:", generated.Text, StringComparison.Ordinal);
        Assert.Empty(XmlSchemaOperations.Validate(sample, inference.Schemas));
    }

    /// <summary>Validates against a supplied schema that imports the reserved xml namespace without a location.</summary>
    [Fact]
    public void ValidatesReservedXmlAttributesDeclaredByASuppliedSchema()
    {
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:import namespace="http://www.w3.org/XML/1998/namespace" />
              <xs:element name="note">
                <xs:complexType>
                  <xs:simpleContent>
                    <xs:extension base="xs:string">
                      <xs:attribute ref="xml:lang" use="required" />
                      <xs:attribute ref="xml:space" />
                    </xs:extension>
                  </xs:simpleContent>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        XmlSchemaDocument[] schemas = [new("note.xsd", schema)];

        Assert.Empty(XmlSchemaOperations.Validate("""<note xml:lang="en" xml:space="preserve">text</note>""", schemas));
        Assert.Contains("lang", Assert.Single(XmlSchemaOperations.Validate("<note>text</note>", schemas)).Message, StringComparison.Ordinal);
        Assert.Contains("space", Assert.Single(XmlSchemaOperations.Validate(
            """<note xml:lang="en" xml:space="compact">text</note>""", schemas)).Message, StringComparison.Ordinal);
    }

    /// <summary>Uses well-known namespace identity for an explicit import and blocks implicit network imports.</summary>
    [Fact]
    public void OnlyUsesExplicitlySuppliedImportedSchemas()
    {
        const string root = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:i="urn:inventory" targetNamespace="urn:catalog">
              <xs:import namespace="urn:inventory" schemaLocation="https://example.invalid/remote.xsd" />
              <xs:element name="catalog" type="i:CatalogType"/>
            </xs:schema>
            """;
        const string dependency = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:inventory">
              <xs:simpleType name="CatalogType"><xs:restriction base="xs:string"/></xs:simpleType>
            </xs:schema>
            """;
        const string xml = """<catalog xmlns="urn:catalog">local catalog</catalog>""";
        var primary = new XmlSchemaDocument("catalog.xsd", root);
        var missing = Assert.Single(XmlSchemaOperations.Validate(xml, [primary]));

        Assert.Contains("urn:inventory", missing.Message);
        Assert.False(missing.IsWarning);
        Assert.Empty(XmlSchemaOperations.Validate(xml, [primary, new("inventory.xsd", dependency)]));
    }

    /// <summary>Rejects DTDs and unsupported XSD external declarations.</summary>
    [Fact]
    public void RejectsDtdAndExternalIncludes()
    {
        const string xml = """
            <!DOCTYPE inventory [<!ENTITY external SYSTEM "https://example.invalid/value">]>
            <inventory>&external;</inventory>
            """;
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:include schemaLocation="https://example.invalid/remote.xsd" />
            </xs:schema>
            """;

        Assert.False(XmlSchemaOperations.Infer(xml).IsWellFormed);
        var include = Assert.Single(XmlSchemaOperations.Validate("<inventory/>", [new("include.xsd", schema)]));
        Assert.Contains("include and redefine", include.Message);
        Assert.Equal(2, include.Line);
    }

    /// <summary>Bounds XML nesting before using the schema inference engine.</summary>
    [Fact]
    public void RejectsExcessiveDepth()
    {
        var xml = string.Concat(Enumerable.Repeat("<node>", 139)) + string.Concat(Enumerable.Repeat("</node>", 139));

        var result = XmlSchemaOperations.Infer(xml);

        Assert.False(result.IsWellFormed);
        Assert.Contains("maximum nesting depth", Assert.Single(result.Diagnostics).Message);
    }

    /// <summary>Preserves XML declaration, Unicode data, and line endings through a local save and open.</summary>
    [Fact]
    public async Task RoundTripsDeclaredUnicodeEncoding()
    {
        var path = Path.Combine(Path.GetTempPath(), $"briareus-xml-{Guid.NewGuid():N}.xml");
        const string original = "<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n<message>مرحبا</message>";
        try
        {
            await XmlWorkspaceFiles.WriteAsync(path, original);
            var contents = await XmlWorkspaceFiles.ReadAsync(path);

            Assert.Equal(original, contents.Text);
            Assert.Equal(Encoding.Unicode.CodePage, contents.Encoding.CodePage);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
