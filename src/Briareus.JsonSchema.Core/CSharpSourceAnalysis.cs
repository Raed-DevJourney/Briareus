using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Briareus.JsonSchema.Core;

/// <summary>Discovers DTOs using compiler metadata without producing or loading an assembly.</summary>
internal sealed class CSharpSourceAnalysis
{
    private const int EditorDiagnosticLimit = 100;
    private static readonly SymbolDisplayFormat TypeNames = SymbolDisplayFormat.FullyQualifiedFormat
        .WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

    private static readonly Lazy<IReadOnlyList<MetadataReference>> FrameworkReferences = new(GetFrameworkReferences);

    private readonly IReadOnlyList<INamedTypeSymbol> candidates;
    private readonly string? errorSummary;

    /// <summary>Retains the types or errors needed by the editor and schema workflows.</summary>
    private CSharpSourceAnalysis(
        IReadOnlyList<INamedTypeSymbol> candidates,
        IReadOnlyList<CSharpSourceDiagnostic> diagnostics,
        int diagnosticCount,
        string? errorSummary = null)
    {
        this.candidates = candidates;
        this.errorSummary = errorSummary;
        Diagnostics = diagnostics;
        DiagnosticCount = diagnosticCount;
    }

    /// <summary>Gets source errors sorted by physical document position, up to the editor limit.</summary>
    internal IReadOnlyList<CSharpSourceDiagnostic> Diagnostics { get; }

    /// <summary>Gets the total number of distinct errors before the editor limit is applied.</summary>
    internal int DiagnosticCount { get; }

    /// <summary>Parses source and resolves its symbols against locally installed .NET metadata.</summary>
    internal static CSharpSourceAnalysis Create(IReadOnlyDictionary<string, string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0)
        {
            throw new ArgumentException("Load at least one C# source file.", nameof(sources));
        }

        var analysis = Inspect(sources, CancellationToken.None);
        analysis.ThrowIfInvalid();
        return analysis;
    }

    /// <summary>Inspects a workspace and captures errors for the editor without treating an unfinished draft as an exception.</summary>
    internal static CSharpSourceAnalysis Inspect(IReadOnlyDictionary<string, string> sources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        cancellationToken.ThrowIfCancellationRequested();
        if (sources.Count == 0)
        {
            return new CSharpSourceAnalysis([], [], 0);
        }

        var options = new CSharpParseOptions(LanguageVersion.CSharp15);
        var trees = sources.OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => CSharpSyntaxTree.ParseText(file.Value, options, file.Key, cancellationToken: cancellationToken))
            .ToArray();
        var imports = CSharpSyntaxTree.ParseText(
            """
            global using System;
            global using System.Collections.Generic;
            global using System.IO;
            global using System.Linq;
            global using System.Net.Http;
            global using System.Threading;
            global using System.Threading.Tasks;
            """, options, cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            assemblyName: "Briareus_Input",
            [.. trees, imports],
            FrameworkReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDeclarationDiagnostics(cancellationToken)
            .Concat(compilation.GetParseDiagnostics(cancellationToken))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Distinct()
            .ToArray();

        if (errors.Length != 0)
        {
            return CaptureErrors(errors, imports, cancellationToken);
        }

        return new CSharpSourceAnalysis(DiscoverCandidates(compilation, trees, cancellationToken), [], 0);
    }

    /// <summary>Captures stable source locations for the editor and keeps the legacy exception summary.</summary>
    private static CSharpSourceAnalysis CaptureErrors(
        IReadOnlyList<Diagnostic> errors,
        SyntaxTree generatedImports,
        CancellationToken cancellationToken)
    {
        // Sort and bound the diagnostics before materializing messages and line coordinates.
        var editorErrors = errors
            .OrderBy(error => error.Location.SourceTree?.FilePath ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(error => error.Location.SourceSpan.Start)
            .ThenBy(error => error.Location.SourceSpan.Length)
            .ThenBy(error => error.Id, StringComparer.Ordinal)
            .Take(EditorDiagnosticLimit)
            .Select(error => ToSourceDiagnostic(error, generatedImports))
            .ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var summary = "C# source could not be analyzed. " + string.Join(Environment.NewLine, errors.Take(5));
        return new CSharpSourceAnalysis([], Array.AsReadOnly(editorErrors), errors.Count, summary);
    }

    /// <summary>Uses physical UTF-16 positions so diagnostics point into the text visible in the editor.</summary>
    private static CSharpSourceDiagnostic ToSourceDiagnostic(Diagnostic error, SyntaxTree generatedImports)
    {
        var location = error.Location;
        if (location.SourceTree is not { } tree || ReferenceEquals(tree, generatedImports))
        {
            return new CSharpSourceDiagnostic(string.Empty, error.Id, error.GetMessage(), 0, 0, 1, 1);
        }

        var span = location.SourceSpan;
        var position = location.GetLineSpan().StartLinePosition;
        return new CSharpSourceDiagnostic(tree.FilePath, error.Id, error.GetMessage(), span.Start, span.Length,
            position.Line + 1, position.Character + 1);
    }

    /// <summary>Discovers and ranks possible schema roots from the already inspected compilation.</summary>
    private static IReadOnlyList<INamedTypeSymbol> DiscoverCandidates(
        CSharpCompilation compilation,
        IReadOnlyList<SyntaxTree> trees,
        CancellationToken cancellationToken)
    {
        var discovered = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var tree in trees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot(cancellationToken).DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is INamedTypeSymbol type && IsRootCandidate(type))
                {
                    discovered.Add(type);
                }
            }
        }

        var referenced = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var owner in discovered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var member in owner.GetMembers())
            {
                switch (member)
                {
                    case IPropertySymbol { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public } property:
                        AddDependencies(property.Type, owner, referenced);
                        break;
                    case IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false } field
                        when CSharpSchemaInference.Attribute(field, "System.Text.Json.Serialization.JsonIncludeAttribute") is not null:
                        AddDependencies(field.Type, owner, referenced);
                        break;
                }
            }
        }

        return discovered
            .OrderBy(type => type.ContainingType is not null)
            .ThenBy(type => referenced.Contains(type))
            .ThenBy(type => type.TypeKind == TypeKind.Enum)
            .ThenBy(type => type.DeclaredAccessibility != Accessibility.Public)
            .ThenBy(TypeName, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Returns eligible types in default selection order.</summary>
    internal string[] ListTypes() => candidates.Select(TypeName).ToArray();

    /// <summary>Preserves the schema workflow exception for a workspace containing compiler errors.</summary>
    internal void ThrowIfInvalid()
    {
        if (errorSummary is not null)
        {
            throw new FormatException(errorSummary);
        }
    }

    /// <summary>Finds the named root, or picks the first eligible root when the caller supplies none.</summary>
    internal INamedTypeSymbol FindRoot(string? rootType)
    {
        if (candidates.Count == 0)
        {
            throw new FormatException("The source files contain no concrete class, struct, record, or enum to use as a JSON root.");
        }

        if (string.IsNullOrWhiteSpace(rootType))
        {
            return candidates[0];
        }

        var name = rootType.StartsWith("global::", StringComparison.Ordinal) ? rootType[8..] : rootType;
        return candidates.FirstOrDefault(type => TypeName(type) == name)
            ?? throw new ArgumentException($"The C# root type '{rootType}' was not found in the source files.", nameof(rootType));
    }

    /// <summary>Displays a qualified type name consistently across diagnostics and generated definitions.</summary>
    internal static string TypeName(ITypeSymbol type) => type.ToDisplayString(TypeNames);

    /// <summary>Allows closed, concrete data declarations as roots.</summary>
    private static bool IsRootCandidate(INamedTypeSymbol type)
    {
        for (var containing = type; containing is not null; containing = containing.ContainingType)
        {
            if (containing.Arity != 0)
            {
                return false;
            }
        }

        return type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Enum
            && !type.IsStatic
            && !type.IsAbstract
            && !type.IsRefLikeType;
    }

    /// <summary>Records declared member dependencies for choosing the likely document root.</summary>
    private static void AddDependencies(ITypeSymbol type, INamedTypeSymbol owner, HashSet<ITypeSymbol> references)
    {
        if (!SymbolEqualityComparer.Default.Equals(type, owner))
        {
            references.Add(type);
        }

        if (type is IArrayTypeSymbol array)
        {
            AddDependencies(array.ElementType, owner, references);
        }
        else if (type is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments)
            {
                AddDependencies(argument, owner, references);
            }
        }
    }

    /// <summary>Creates Roslyn metadata references to the active .NET runtime's managed assembly files.</summary>
    private static IReadOnlyList<MetadataReference> GetFrameworkReferences()
    {
        var runtimeDirectory = Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory());
        var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
            ?? throw new InvalidOperationException("The .NET runtime did not provide its trusted framework assembly list.");

        return trustedAssemblies.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => string.Equals(Path.GetDirectoryName(path), runtimeDirectory, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();
    }
}
