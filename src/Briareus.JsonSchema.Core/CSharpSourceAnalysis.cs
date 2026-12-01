using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Briareus.JsonSchema.Core;

/// <summary>Discovers DTOs using compiler metadata without producing or loading an assembly.</summary>
internal sealed class CSharpSourceAnalysis
{
    private static readonly SymbolDisplayFormat TypeNames = SymbolDisplayFormat.FullyQualifiedFormat
        .WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted);

    private static readonly Lazy<IReadOnlyList<MetadataReference>> FrameworkReferences = new(GetFrameworkReferences);

    private readonly IReadOnlyList<INamedTypeSymbol> candidates;

    /// <summary>Retains only the discovered types needed by the schema workflows.</summary>
    private CSharpSourceAnalysis(IReadOnlyList<INamedTypeSymbol> candidates) => this.candidates = candidates;

    /// <summary>Parses source and resolves its symbols against locally installed .NET metadata.</summary>
    internal static CSharpSourceAnalysis Create(IReadOnlyDictionary<string, string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0)
        {
            throw new ArgumentException("Load at least one C# source file.", nameof(sources));
        }

        var options = new CSharpParseOptions(LanguageVersion.CSharp15);
        var trees = sources.OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => CSharpSyntaxTree.ParseText(file.Value, options, file.Key))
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
            """, options);
        var compilation = CSharpCompilation.Create(
            assemblyName: "Briareus_Input",
            [.. trees, imports],
            FrameworkReferences.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDeclarationDiagnostics()
            .Concat(compilation.GetParseDiagnostics())
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Distinct()
            .Take(5)
            .ToArray();

        if (errors.Length != 0)
        {
            throw new FormatException("C# source could not be analyzed. " + string.Join(Environment.NewLine, errors.AsEnumerable()));
        }

        var discovered = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is INamedTypeSymbol type && IsRootCandidate(type))
                {
                    discovered.Add(type);
                }
            }
        }

        var referenced = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var owner in discovered)
        {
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

        var candidates = discovered
            .OrderBy(type => type.ContainingType is not null)
            .ThenBy(type => referenced.Contains(type))
            .ThenBy(type => type.TypeKind == TypeKind.Enum)
            .ThenBy(type => type.DeclaredAccessibility != Accessibility.Public)
            .ThenBy(TypeName, StringComparer.Ordinal)
            .ToArray();
        return new CSharpSourceAnalysis(candidates);
    }

    /// <summary>Returns eligible types in default selection order.</summary>
    internal IReadOnlyList<string> ListTypes() => candidates.Select(TypeName).ToArray();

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
