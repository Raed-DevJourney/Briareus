using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using Schema = System.Xml.Schema.XmlSchema;

namespace Briareus.Tools.XmlSchema;

/// <summary>Identifies the input an XML diagnostic belongs to.</summary>
internal enum XmlDiagnosticSource { Xml, Schema, Inference }

/// <summary>Describes a diagnostic and the input location it points to.</summary>
/// <param name="Source">The input or operation that produced the diagnostic.</param>
/// <param name="SchemaIndex">The zero-based local schema index, or -1 for XML source.</param>
/// <param name="Line">The one-based source line, or zero when no line was reported.</param>
/// <param name="Column">The one-based source column, or zero when no column was reported.</param>
/// <param name="Message">The parser or validation diagnostic.</param>
/// <param name="IsWarning">Whether this diagnostic allows validation to continue.</param>
internal sealed record XmlDiagnostic(
    XmlDiagnosticSource Source, int SchemaIndex, int Line, int Column, string Message, bool IsWarning = false)
{
    /// <summary>Gets the human-readable label of the input containing the diagnostic.</summary>
    public string Origin => Source switch
    {
        XmlDiagnosticSource.Schema when SchemaIndex >= 0 => $"XSD {SchemaIndex + 1}",
        XmlDiagnosticSource.Schema => "XSD",
        XmlDiagnosticSource.Inference => "Inference",
        _ => "XML"
    };

    /// <summary>Gets the text shown in the diagnostic list.</summary>
    public string Display => Line > 0
        ? $"{Origin} · {(IsWarning ? "Warning" : "Error")} · Line {Line}, column {Column} — {Message}"
        : $"{Origin} · {(IsWarning ? "Warning" : "Error")} — {Message}";
}

/// <summary>Holds an individual XSD document, including its display name and optional target namespace.</summary>
/// <param name="Name">The suggested local file name.</param>
/// <param name="Text">The editable or generated schema source.</param>
/// <param name="TargetNamespace">The inferred schema namespace, when available.</param>
internal sealed record XmlSchemaDocument(string Name, string Text, string? TargetNamespace = null)
{
    /// <summary>Gets the visible document selection label.</summary>
    public string Display => TargetNamespace is { Length: > 0 } ? $"{Name}  ·  {TargetNamespace}" : Name;
}

/// <summary>Reports whether the sample XML parsed and which schemas were inferred from it.</summary>
/// <param name="IsWellFormed">Whether the full XML document parsed successfully.</param>
/// <param name="Schemas">The generated documents, with the root namespace first.</param>
/// <param name="Diagnostics">Syntax or inference issues.</param>
internal sealed record XmlInferenceResult(
    bool IsWellFormed, IReadOnlyList<XmlSchemaDocument> Schemas, IReadOnlyList<XmlDiagnostic> Diagnostics);

/// <summary>Checks and infers bounded local XML without retrieving external XML or schemas.</summary>
internal static class XmlSchemaOperations
{
    /// <summary>Gets the maximum source characters supported by the workspace.</summary>
    internal const int MaximumCharacters = 2_000_000;

    /// <summary>Gets the maximum number of schema files accepted in a local set.</summary>
    internal const int MaximumSchemas = 16;

    private const int MaximumDepth = 128;
    private const int MaximumDiagnostics = 50;
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>
    /// Declares the attributes of the reserved xml namespace (lang, space, base, and id). The tool never retrieves
    /// schemas from the network, so it supplies these declarations itself wherever a schema refers to them.
    /// </summary>
    private const string XmlNamespaceSchemaText = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="http://www.w3.org/XML/1998/namespace">
          <xs:attribute name="lang">
            <xs:simpleType>
              <xs:union memberTypes="xs:language">
                <xs:simpleType>
                  <xs:restriction base="xs:string">
                    <xs:enumeration value="" />
                  </xs:restriction>
                </xs:simpleType>
              </xs:union>
            </xs:simpleType>
          </xs:attribute>
          <xs:attribute name="space">
            <xs:simpleType>
              <xs:restriction base="xs:NCName">
                <xs:enumeration value="default" />
                <xs:enumeration value="preserve" />
              </xs:restriction>
            </xs:simpleType>
          </xs:attribute>
          <xs:attribute name="base" type="xs:anyURI" />
          <xs:attribute name="id" type="xs:ID" />
          <xs:attributeGroup name="specialAttrs">
            <xs:attribute ref="xml:base" />
            <xs:attribute ref="xml:lang" />
            <xs:attribute ref="xml:space" />
            <xs:attribute ref="xml:id" />
          </xs:attributeGroup>
        </xs:schema>
        """;

    /// <summary>Checks the complete XML document and generates the primary and companion schemas.</summary>
    internal static XmlInferenceResult Infer(string source, CancellationToken cancellationToken = default)
    {
        string rootNamespace;
        try
        {
            rootNamespace = ReadDocument(source, cancellationToken);
        }
        catch (XmlException exception)
        {
            return new(false, [], [FromXmlException(exception, XmlDiagnosticSource.Xml)]);
        }

        try
        {
            using var reader = CreateReader(source);
            var inference = new XmlSchemaInference
            {
                Occurrence = XmlSchemaInference.InferenceOption.Relaxed,
                TypeInference = XmlSchemaInference.InferenceOption.Restricted
            };
            var known = new XmlSchemaSet { XmlResolver = null };
            var xmlNamespaceSchema = known.Add(ReadXmlNamespaceSchema());
            var schemas = inference.InferSchema(reader, known).Schemas().Cast<Schema>()
                .Where(schema => !ReferenceEquals(schema, xmlNamespaceSchema)).ToArray();
            if (schemas.Length > MaximumSchemas)
            {
                return new(true, [], [new(XmlDiagnosticSource.Inference, -1, 0, 0,
                    $"The inferred schema set exceeds the {MaximumSchemas}-namespace limit.")]);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new(true, SerializeSchemas(schemas, rootNamespace, cancellationToken), []);
        }
        catch (XmlSchemaException exception)
        {
            return new(true, [], [FromSchemaException(exception, XmlDiagnosticSource.Inference)]);
        }
    }

    /// <summary>Validates XML using only the schema documents explicitly supplied by the caller.</summary>
    internal static IReadOnlyList<XmlDiagnostic> Validate(
        string source, IReadOnlyList<XmlSchemaDocument> schemas, CancellationToken cancellationToken = default)
    {
        if (schemas.Count is < 1 or > MaximumSchemas)
        {
            return [new(XmlDiagnosticSource.Schema, -1, 0, 0, $"Supply between one and {MaximumSchemas} XSD files.")];
        }

        try
        {
            ReadDocument(source, cancellationToken);
        }
        catch (XmlException exception)
        {
            return [FromXmlException(exception, XmlDiagnosticSource.Xml)];
        }

        var diagnostics = new List<XmlDiagnostic>();
        try
        {
            var schemaSet = CompileSchemas(schemas, diagnostics, cancellationToken);
            if (schemaSet is not null)
            {
                ValidateDocument(source, schemaSet, diagnostics, cancellationToken);
            }
        }
        catch (DiagnosticLimitException)
        {
            diagnostics.Add(new(XmlDiagnosticSource.Schema, -1, 0, 0,
                $"Validation stopped after {MaximumDiagnostics} diagnostics. Fix those issues and validate again."));
        }
        catch (XmlSchemaException exception)
        {
            diagnostics.Add(FromSchemaException(exception, XmlDiagnosticSource.Xml));
        }

        return diagnostics;
    }

    /// <summary>Reads every XML node, checking syntax, input size, and nesting depth.</summary>
    private static string ReadDocument(string source, CancellationToken cancellationToken, string baseUri = "")
    {
        using var reader = CreateReader(source, baseUri);
        var rootNamespace = string.Empty;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Depth > MaximumDepth)
            {
                var location = (IXmlLineInfo)reader;
                throw new XmlException($"The XML exceeds the maximum nesting depth of {MaximumDepth}.", null,
                    location.LineNumber, location.LinePosition);
            }

            if (reader is { NodeType: XmlNodeType.Element, Depth: 0 })
            {
                rootNamespace = reader.NamespaceURI;
            }
        }

        return rootNamespace;
    }

    /// <summary>Serializes every inferred namespace and assigns relative file references between them.</summary>
    private static IReadOnlyList<XmlSchemaDocument> SerializeSchemas(
        IReadOnlyList<Schema> schemas, string rootNamespace, CancellationToken cancellationToken)
    {
        var ordered = schemas.OrderBy(schema => (schema.TargetNamespace ?? "") != rootNamespace)
            .ThenBy(schema => schema.TargetNamespace, StringComparer.Ordinal).ToArray();
        var fileNames = ordered.Select((schema, index) =>
                (Namespace: schema.TargetNamespace ?? "", FileName: index == 0 ? "schema.xsd" : $"schema-{index + 1}.xsd"))
            .ToDictionary(item => item.Namespace, item => item.FileName, StringComparer.Ordinal);
        var documents = new List<XmlSchemaDocument>(ordered.Length);
        foreach (var schema in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var import in schema.Includes.OfType<XmlSchemaImport>())
            {
                if (fileNames.TryGetValue(import.Namespace ?? "", out var fileName))
                {
                    import.SchemaLocation = fileName;
                }
            }

            using var text = new Utf8StringWriter();
            using (var writer = XmlWriter.Create(text, new XmlWriterSettings { Indent = true }))
            {
                schema.Write(writer);
            }

            documents.Add(new(fileNames[schema.TargetNamespace ?? ""], text.ToString(), schema.TargetNamespace));
        }

        return documents;
    }

    /// <summary>Parses and compiles the explicitly supplied XSD 1.0 documents.</summary>
    private static XmlSchemaSet? CompileSchemas(
        IReadOnlyList<XmlSchemaDocument> documents, List<XmlDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var schemas = new Dictionary<string, (Schema Schema, int Index)>(StringComparer.Ordinal);
        for (var index = 0; index < documents.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var schema = ReadSchema(documents[index].Text, index, diagnostics, cancellationToken);
            if (schema is not null && !schemas.TryAdd(schema.TargetNamespace ?? "", (schema, index)))
            {
                AddDiagnostic(diagnostics, new(XmlDiagnosticSource.Schema, index, schema.LineNumber, schema.LinePosition,
                    "Supply one XSD per target namespace. More than one loaded file declares this namespace."));
            }
        }

        ResolveImports(schemas, diagnostics);
        if (diagnostics.Any(item => !item.IsWarning))
        {
            return null;
        }

        var set = new XmlSchemaSet { XmlResolver = null };
        set.ValidationEventHandler += (_, args) => AddDiagnostic(diagnostics,
            FromSchemaException(args.Exception, XmlDiagnosticSource.Schema, SchemaIndex(args.Exception.SourceUri),
                args.Severity == XmlSeverityType.Warning));
        try
        {
            if (!schemas.ContainsKey(XmlNamespace))
            {
                set.Add(ReadXmlNamespaceSchema());
            }

            foreach (var entry in schemas.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                set.Add(entry.Schema);
            }

            set.Compile();
        }
        catch (XmlSchemaException exception)
        {
            AddDiagnostic(diagnostics, FromSchemaException(exception, XmlDiagnosticSource.Schema,
                SchemaIndex(exception.SourceUri)));
        }

        return set.IsCompiled && diagnostics.All(item => item.IsWarning) ? set : null;
    }

    /// <summary>Reads a new copy of the built-in schema for the reserved xml namespace.</summary>
    /// <remarks>Each schema set receives its own copy because compiling a set changes the schemas it holds.</remarks>
    private static Schema ReadXmlNamespaceSchema()
    {
        using var reader = CreateReader(XmlNamespaceSchemaText);
        return Schema.Read(reader, validationEventHandler: null)!;
    }

    /// <summary>Reads a single XSD and records parser diagnostics using its source index.</summary>
    private static Schema? ReadSchema(
        string text, int index, List<XmlDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        try
        {
            var sourceUri = $"urn:briareus:xsd:{index}";
            ReadDocument(text, cancellationToken, sourceUri);
            using var reader = CreateReader(text, sourceUri);
            return Schema.Read(reader, (_, args) => AddDiagnostic(diagnostics,
                FromSchemaException(args.Exception, XmlDiagnosticSource.Schema, index, args.Severity == XmlSeverityType.Warning)));
        }
        catch (XmlException exception)
        {
            AddDiagnostic(diagnostics, FromXmlException(exception, XmlDiagnosticSource.Schema, index));
        }
        catch (XmlSchemaException exception)
        {
            AddDiagnostic(diagnostics, FromSchemaException(exception, XmlDiagnosticSource.Schema, index));
        }

        return null;
    }

    /// <summary>Links imports by target namespace using the supplied documents in memory.</summary>
    private static void ResolveImports(
        Dictionary<string, (Schema Schema, int Index)> schemas, List<XmlDiagnostic> diagnostics)
    {
        foreach (var (schema, index) in schemas.Values)
        {
            foreach (var reference in schema.Includes.OfType<XmlSchemaExternal>())
            {
                if (reference is not XmlSchemaImport import)
                {
                    AddDiagnostic(diagnostics, new(XmlDiagnosticSource.Schema, index, reference.LineNumber,
                        reference.LinePosition, "XSD include and redefine are unsupported. Supply a single combined file for this namespace."));
                    continue;
                }

                if (schemas.TryGetValue(import.Namespace ?? "", out var dependency))
                {
                    import.Schema = dependency.Schema;
                }
                else if (import.Namespace != XmlNamespace)
                {
                    var displayNamespace = import.Namespace ?? "(no namespace)";
                    AddDiagnostic(diagnostics, new(XmlDiagnosticSource.Schema, index, import.LineNumber,
                        import.LinePosition, $"Open an XSD for the imported namespace {displayNamespace} with this schema."));
                }

                import.SchemaLocation = null;
            }
        }
    }

    /// <summary>Runs XSD validation and requires a declaration for the XML document root.</summary>
    private static void ValidateDocument(
        string source, XmlSchemaSet schemas, List<XmlDiagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var settings = CreateSettings();
        settings.Schemas = schemas;
        settings.ValidationType = ValidationType.Schema;
        settings.ValidationFlags = XmlSchemaValidationFlags.ProcessIdentityConstraints |
            XmlSchemaValidationFlags.ReportValidationWarnings | XmlSchemaValidationFlags.AllowXmlAttributes;

        using (var rootReader = CreateReader(source))
        {
            rootReader.MoveToContent();
            var name = new XmlQualifiedName(rootReader.LocalName, rootReader.NamespaceURI);
            if (!schemas.GlobalElements.Contains(name))
            {
                var location = (IXmlLineInfo)rootReader;
                AddDiagnostic(diagnostics, new(XmlDiagnosticSource.Xml, -1, location.LineNumber, location.LinePosition,
                    $"The loaded schemas do not declare the root element '{name}'."));
                return;
            }
        }

        settings.ValidationEventHandler += (_, args) => AddDiagnostic(diagnostics,
            FromSchemaException(args.Exception, XmlDiagnosticSource.Xml, warning: args.Severity == XmlSeverityType.Warning));
        using var input = new StringReader(source);
        using var reader = XmlReader.Create(input, settings);
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>Creates settings with bounded input and external entity processing disabled.</summary>
    private static XmlReaderSettings CreateSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaximumCharacters
    };

    /// <summary>Opens an in-memory XML reader for text within the workspace size limit.</summary>
    private static XmlReader CreateReader(string source, string baseUri = "")
    {
        if (source.Length > MaximumCharacters)
        {
            throw new XmlException("The XML exceeds the two-million-character limit.");
        }

        var settings = CreateSettings();
        settings.CloseInput = true;
        return XmlReader.Create(new StringReader(source), settings, baseUri);
    }

    /// <summary>Creates a location-aware diagnostic from a well-formedness error.</summary>
    private static XmlDiagnostic FromXmlException(XmlException exception, XmlDiagnosticSource source, int index = -1) =>
        new(source, index, exception.LineNumber, exception.LinePosition, exception.Message);

    /// <summary>Creates a diagnostic from the XSD processor's result.</summary>
    private static XmlDiagnostic FromSchemaException(
        XmlSchemaException exception, XmlDiagnosticSource source, int index = -1, bool warning = false) =>
        new(source, index, exception.LineNumber, exception.LinePosition, exception.Message, warning);

    /// <summary>Recovers the index assigned to an explicitly loaded schema.</summary>
    private static int SchemaIndex(string? sourceUri) =>
        sourceUri is not null && sourceUri.StartsWith("urn:briareus:xsd:", StringComparison.Ordinal) &&
        int.TryParse(sourceUri.AsSpan("urn:briareus:xsd:".Length), out var index) ? index : -1;

    /// <summary>Records the diagnostic or stops analysis once the visual list has reached its limit.</summary>
    private static void AddDiagnostic(List<XmlDiagnostic> diagnostics, XmlDiagnostic diagnostic)
    {
        if (diagnostics.Count >= MaximumDiagnostics)
        {
            throw new DiagnosticLimitException();
        }

        diagnostics.Add(diagnostic);
    }

    /// <summary>Produces the encoding declaration used when writing XSD to disk.</summary>
    private sealed class Utf8StringWriter : StringWriter
    {
        /// <inheritdoc />
        public override Encoding Encoding => Encoding.UTF8;
    }

    /// <summary>Stops validation after the diagnostic limit has been reached.</summary>
    private sealed class DiagnosticLimitException : Exception;
}
