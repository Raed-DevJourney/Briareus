using System.IO;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Briareus.Tools.YamlEditor;

/// <summary>Describes a validation error and its one-based position in the editor.</summary>
/// <param name="Message">The validation message.</param>
/// <param name="Line">The one-based line number.</param>
/// <param name="Column">The one-based column number.</param>
public sealed record YamlDiagnostic(string Message, int Line, int Column);

/// <summary>Describes the result of checking a YAML stream.</summary>
/// <param name="DocumentCount">The number of documents read before validation finished.</param>
/// <param name="Diagnostics">The errors in source order.</param>
public sealed record YamlValidationResult(int DocumentCount, IReadOnlyList<YamlDiagnostic> Diagnostics)
{
    /// <summary>Gets whether the stream passed the syntax and structure checks.</summary>
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>Checks YAML syntax and structure from parser events without constructing application objects.</summary>
public static class YamlValidator
{
    /// <summary>Gets the maximum number of UTF-16 code units accepted for validation.</summary>
    public const int MaximumSourceLength = 2 * 1024 * 1024;

    private const int MaximumCollectionDepth = 128;
    private const int MaximumParserEvents = 250_000;
    private const int MaximumDiagnostics = 100;

    /// <summary>Validates the supplied YAML stream and reports errors with source locations.</summary>
    /// <param name="source">The original YAML text.</param>
    /// <param name="cancellationToken">Cancels work when the editor has a newer snapshot.</param>
    /// <returns>The document count and any diagnostics.</returns>
    public static YamlValidationResult Validate(string source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();

        if (source.Length > MaximumSourceLength)
        {
            return new(0, [new("Validation supports up to 2,097,152 characters per file.", 1, 1)]);
        }

        using var reader = new CancellationAwareReader(source, cancellationToken);
        var scanner = new YamlStreamScanner(new Scanner(reader));
        var parser = new Parser(scanner);
        var diagnostics = new List<YamlDiagnostic>();
        var structure = new YamlDocumentStructure(diagnostics);
        var documentCount = 0;
        var eventCount = 0;

        while (TryRead(parser, scanner, source, diagnostics) is { } current)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (++eventCount > MaximumParserEvents)
            {
                diagnostics.Add(CreateDiagnostic(current.Start, "Validation stopped because the YAML stream has too many nodes."));
                break;
            }

            if (current is DocumentStart)
            {
                documentCount++;
                structure.Reset();
            }

            if (structure.CollectionDepth == MaximumCollectionDepth && current is MappingStart or SequenceStart)
            {
                diagnostics.Add(CreateDiagnostic(current.Start, $"Validation supports up to {MaximumCollectionDepth} nested collections."));
                break;
            }

            structure.Read(current);
            if (diagnostics.Count >= MaximumDiagnostics)
            {
                diagnostics.RemoveRange(MaximumDiagnostics, diagnostics.Count - MaximumDiagnostics);
                var position = KeepPositionInSource(current.End, source);
                diagnostics.Add(CreateDiagnostic(position, $"Validation stopped after {MaximumDiagnostics} errors. Fix the listed errors and validate again."));
                break;
            }
        }

        diagnostics.Sort(static (first, second) => first.Line == second.Line
            ? first.Column.CompareTo(second.Column)
            : first.Line.CompareTo(second.Line));

        return new(documentCount, diagnostics.AsReadOnly());
    }

    /// <summary>Creates a diagnostic from the parser's one-based source coordinates.</summary>
    internal static YamlDiagnostic CreateDiagnostic(Mark mark, string message) =>
        new(message, (int)mark.Line, (int)mark.Column);

    /// <summary>Reads the next event or records a parser error and ends the stream.</summary>
    private static ParsingEvent? TryRead(Parser parser, IScanner scanner, string source, List<YamlDiagnostic> diagnostics)
    {
        try
        {
            return parser.MoveNext() ? parser.Current : null;
        }
        catch (YamlException exception)
        {
            var mark = exception.Start == Mark.Empty ? scanner.Current?.Start ?? scanner.CurrentPosition : exception.Start;
            diagnostics.Add(CreateDiagnostic(KeepPositionInSource(mark, source), exception.Message));
            return null;
        }
        catch (ArgumentException exception)
        {
            // YamlDotNet reports invalid URI tags and Unicode escape values as argument errors.
            var mark = scanner.Current?.Start ?? scanner.CurrentPosition;
            diagnostics.Add(CreateDiagnostic(KeepPositionInSource(mark, source), exception.Message));
            return null;
        }
        catch (InvalidOperationException)
        {
            var mark = scanner.Current?.Start ?? scanner.CurrentPosition;
            diagnostics.Add(CreateDiagnostic(KeepPositionInSource(mark, source), "The YAML parser could not continue at this location."));
            return null;
        }
    }

    /// <summary>Translates the scanner's implicit final line break to the editor's end position.</summary>
    private static Mark KeepPositionInSource(Mark mark, string source)
    {
        if (mark.Index < source.Length)
        {
            return mark;
        }

        var line = 1;
        var column = 1;
        for (var offset = 0; offset < source.Length; offset++)
        {
            switch (source[offset])
            {
                case '\r' when offset + 1 < source.Length && source[offset + 1] == '\n':
                    break;

                case '\r' or '\n':
                    line++;
                    column = 1;
                    break;

                default:
                    column++;
                    break;
            }
        }

        return new Mark(source.Length, line, column);
    }

    /// <summary>Stops the scanner during long scalars as soon as it requests more source text.</summary>
    private sealed class CancellationAwareReader(string source, CancellationToken cancellationToken) : StringReader(source)
    {
        /// <inheritdoc />
        public override int Read()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return base.Read();
        }

        /// <inheritdoc />
        public override int Read(char[] buffer, int index, int count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return base.Read(buffer, index, count);
        }
    }
}
