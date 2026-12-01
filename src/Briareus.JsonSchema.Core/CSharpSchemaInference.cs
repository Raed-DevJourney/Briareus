using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;

namespace Briareus.JsonSchema.Core;

/// <summary>Projects statically declared System.Text.Json contracts into Draft 2020-12 schemas.</summary>
internal sealed class CSharpSchemaInference
{
    private const string Json = "System.Text.Json.Serialization.";
    private const string Annotations = "System.ComponentModel.DataAnnotations.";
    private const string NullableAttributes = "System.Diagnostics.CodeAnalysis.";
    private readonly Dictionary<INamedTypeSymbol, string> definitionNames = new(SymbolEqualityComparer.Default);
    private readonly JsonObject definitions = new();
    private INamedTypeSymbol root = null!;

    /// <summary>Generates a schema and a best-effort JSON example without executing supplied source.</summary>
    internal CSharpSchemaResult Infer(INamedTypeSymbol rootType)
    {
        root = rootType;
        var schema = new JsonObject
        {
            ["$schema"] = JsonSchemaOperations.Draft,
            ["title"] = root.Name
        };

        var rootShape = root.TypeKind is TypeKind.Class or TypeKind.Struct
            && IsSourceType(root) && FindCollectionInterface(root) is null
                ? BuildObject(root, 0)
                : BuildType(root, 0);
        foreach (var keyword in rootShape)
        {
            schema.Add(keyword.Key, keyword.Value?.DeepClone());
        }

        if (definitions.Count != 0)
        {
            schema["$defs"] = definitions;
        }

        var example = new CSharpSchemaExample(schema).Create();
        return new CSharpSchemaResult(JsonSchemaOperations.Format(schema), JsonSchemaOperations.Format(example));
    }

    /// <summary>Gets an attribute by its fully qualified CLR name.</summary>
    internal static AttributeData? Attribute(ISymbol symbol, string fullName) =>
        symbol.GetAttributes().FirstOrDefault(attribute => FrameworkAttributeName(attribute) == fullName);

    /// <summary>Recognizes metadata attributes without allowing source-defined lookalikes.</summary>
    private static string? FrameworkAttributeName(AttributeData attribute) =>
        attribute.AttributeClass is { } type && !IsSourceType(type) ? type.ToDisplayString() : null;

    /// <summary>Builds a schema for the complete type, including supported converters and nullability.</summary>
    private JsonObject BuildType(ITypeSymbol type, int depth, ISymbol? member = null, int defaultNumberHandling = 0)
    {
        if (depth > 64)
        {
            throw new FormatException("The C# type graph is too deeply nested to convert.");
        }

        var nullable = type.NullableAnnotation == NullableAnnotation.Annotated;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullableValue)
        {
            type = nullableValue.TypeArguments[0];
            nullable = true;
        }

        var converter = member is null ? null : Attribute(member, Json + "JsonConverterAttribute");
        converter ??= Attribute(type, Json + "JsonConverterAttribute");
        var schema = converter is null
            ? BuildNonNullableType(type, depth)
            : BuildConvertedType(type, converter);

        if (member is not null)
        {
            ApplyAnnotations(schema, member);
            var requiredAnnotation = Attribute(member, Annotations + "RequiredAttribute");
            if (Attribute(member, NullableAttributes + "AllowNullAttribute") is not null)
            {
                nullable = true;
            }

            if (requiredAnnotation is not null || Attribute(member, NullableAttributes + "DisallowNullAttribute") is not null)
            {
                nullable = false;
            }
        }

        var numberHandling = IntegerArgument(member is null ? null : Attribute(member, Json + "JsonNumberHandlingAttribute"))
            ?? IntegerArgument(Attribute(type, Json + "JsonNumberHandlingAttribute")) ?? defaultNumberHandling;
        if (numberHandling != 0)
        {
            schema = ApplyNumberHandling(schema, numberHandling);
        }

        if (nullable && schema.Count > 0)
        {
            schema = new JsonObject { ["anyOf"] = new JsonArray(schema, Shape("null")) };
        }

        return schema;
    }

    /// <summary>Builds the natural System.Text.Json shape for a supported non-null CLR type.</summary>
    private JsonObject BuildNonNullableType(ITypeSymbol type, int depth)
    {
        if (type is IDynamicTypeSymbol || type.SpecialType == SpecialType.System_Object)
        {
            return new JsonObject();
        }

        if (PrimitiveShape(type) is { } primitive)
        {
            return primitive;
        }

        if (type is IArrayTypeSymbol array)
        {
            if (array.Rank != 1)
            {
                throw Unsupported(type, "multidimensional arrays are unsupported by System.Text.Json");
            }

            if (array.ElementType.SpecialType == SpecialType.System_Byte)
            {
                return new JsonObject { ["type"] = "string", ["contentEncoding"] = "base64" };
            }

            return new JsonObject { ["type"] = "array", ["items"] = BuildType(array.ElementType, depth + 1) };
        }

        if (type is not INamedTypeSymbol named)
        {
            throw Unsupported(type, "the member has no supported concrete CLR type");
        }

        if (named.TypeKind == TypeKind.Enum)
        {
            return PrimitiveShape(named.EnumUnderlyingType!)!;
        }

        if (CollectionShape(named, depth) is { } collection)
        {
            return collection;
        }

        if (named.IsTupleType || named.TypeKind is not (TypeKind.Class or TypeKind.Struct) || named.IsAbstract || named.IsRefLikeType)
        {
            throw Unsupported(type, "the member needs a concrete DTO or a supported collection type");
        }

        if (!IsSourceType(named))
        {
            throw Unsupported(type, "include its C# declaration or use a supported framework type");
        }

        if (SymbolEqualityComparer.Default.Equals(named, root))
        {
            return new JsonObject { ["$ref"] = "#" };
        }

        return ReferenceType(named, depth + 1);
    }

    /// <summary>Registers a reusable definition before projecting its members to support recursive DTOs.</summary>
    private JsonObject ReferenceType(INamedTypeSymbol type, int depth)
    {
        if (!definitionNames.TryGetValue(type, out var name))
        {
            name = CSharpSourceAnalysis.TypeName(type);
            if (definitions.Count == 512)
            {
                throw new FormatException("The C# type graph contains more than 512 reusable DTO definitions.");
            }

            definitionNames.Add(type, name);
            definitions[name] = null;
            definitions[name] = BuildObject(type, depth);
        }

        var token = name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
        return new JsonObject { ["$ref"] = "#/$defs/" + Uri.EscapeDataString(token) };
    }

    /// <summary>Reads a DTO's inherited properties and explicitly included fields as JSON members.</summary>
    private JsonObject BuildObject(INamedTypeSymbol type, int depth)
    {
        if (depth > 64)
        {
            throw new FormatException("The C# type graph is too deeply nested to convert.");
        }

        if (Attribute(type, Json + "JsonPolymorphicAttribute") is not null
            || Attribute(type, Json + "JsonDerivedTypeAttribute") is not null
            || Attribute(type, Json + "JsonConverterAttribute") is not null)
        {
            throw Unsupported(type, "custom object converters and polymorphic contracts require an explicit JSON Schema");
        }

        var members = new JsonObject();
        var required = new JsonArray();
        JsonNode? additional = IntegerArgument(Attribute(type, Json + "JsonUnmappedMemberHandlingAttribute")) == 1
            ? JsonValue.Create(false)
            : null;
        var extensionDataSeen = false;
        var defaultNumberHandling = IntegerArgument(Attribute(type, Json + "JsonNumberHandlingAttribute")) ?? 0;
        var defaultIgnore = IgnoreCondition(Attribute(type, Json + "JsonIgnoreAttribute"), fallback: 0);
        if (defaultIgnore is 1 or > 3)
        {
            throw Unsupported(type, "its type-level JSON ignore condition cannot be represented in one read/write schema");
        }

        var serializedOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        var ignoredOverrides = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers().OrderBy(member => member.Name, StringComparer.Ordinal))
            {
                if (ignoredOverrides.Contains(member) || !TryGetMemberType(member, out var memberType))
                {
                    continue;
                }

                if (member is IPropertySymbol property)
                {
                    for (var ancestor = property.OverriddenProperty; ancestor is not null; ancestor = ancestor.OverriddenProperty)
                    {
                        ignoredOverrides.Add(ancestor);
                    }
                }

                var ignore = IgnoreCondition(Attribute(member, Json + "JsonIgnoreAttribute"), defaultIgnore);
                if (ignore == 1)
                {
                    continue;
                }

                if (Attribute(member, Json + "JsonExtensionDataAttribute") is not null)
                {
                    if (extensionDataSeen || additional is not null || !IsExtensionDataType(memberType))
                    {
                        throw Unsupported(type, "the extension-data declaration conflicts with the object contract");
                    }

                    extensionDataSeen = true;
                    additional = JsonValue.Create(true);
                    continue;
                }

                if (Attribute(member, Json + "JsonIgnoreAttribute") is not null && ignore > 3)
                {
                    throw Unsupported(type, $"member '{member.Name}' has a direction-specific JSON ignore condition");
                }

                var name = JsonMemberName(type, member);
                if (!serializedOwners.TryAdd(name, member.Name))
                {
                    if (serializedOwners[name] == member.Name)
                    {
                        continue;
                    }

                    throw Unsupported(type, $"multiple serialized members have the JSON name '{name}'");
                }

                members.Add(name, BuildType(memberType, depth + 1, member, defaultNumberHandling));
                var isRequired = member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }
                    || Attribute(member, Json + "JsonRequiredAttribute") is not null
                    || Attribute(member, Annotations + "RequiredAttribute") is not null;
                if (isRequired && ignore is 0)
                {
                    required.Add(name);
                }
            }

            if (current.BaseType?.SpecialType == SpecialType.System_Object)
            {
                break;
            }
        }

        var schema = Shape("object");
        if (members.Count != 0)
        {
            schema["properties"] = members;
        }

        if (required.Count != 0)
        {
            schema["required"] = required;
        }

        if (additional is not null)
        {
            schema["additionalProperties"] = additional;
        }

        if (Attribute(type, "System.ComponentModel.DescriptionAttribute")?.ConstructorArguments is
            [{ Value: string description }])
        {
            schema["description"] = description;
        }

        return schema;
    }

    /// <summary>Uses the declared JSON member name or reports a malformed property-name attribute.</summary>
    private static string JsonMemberName(INamedTypeSymbol owner, ISymbol member)
    {
        var name = Attribute(member, Json + "JsonPropertyNameAttribute");
        return name switch
        {
            null => member.Name,
            { ConstructorArguments: [{ Value: string value }] } => value,
            _ => throw Unsupported(owner, $"member '{member.Name}' needs a non-null JsonPropertyName value")
        };
    }

    /// <summary>Finds JSON-visible fields and properties and extracts their semantic types.</summary>
    private static bool TryGetMemberType(ISymbol member, out ITypeSymbol type)
    {
        var explicitInclude = Attribute(member, Json + "JsonIncludeAttribute") is not null;
        var eligible = member switch
        {
            IPropertySymbol { IsStatic: false, IsIndexer: false } property
                when property.GetMethod?.DeclaredAccessibility == Accessibility.Public
                     || explicitInclude && property.GetMethod is not null => property.Type,
            IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false } field when explicitInclude => field.Type,
            _ => null
        };
        type = eligible!;
        return eligible is not null;
    }

    /// <summary>Builds schemas for generic dictionaries and enumerable collections.</summary>
    private JsonObject? CollectionShape(INamedTypeSymbol type, int depth)
    {
        if (TryDictionary(type) is { } dictionary)
        {
            if (dictionary.TypeArguments[0].SpecialType != SpecialType.System_String)
            {
                throw Unsupported(type, "only dictionaries with string keys are projected");
            }

            return new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = BuildType(dictionary.TypeArguments[1], depth + 1)
            };
        }

        var collection = FindCollectionInterface(type);
        return collection is null ? null : new JsonObject
        {
            ["type"] = "array",
            ["items"] = BuildType(collection.TypeArguments[0], depth + 1)
        };
    }

    /// <summary>Finds a supported synchronous or asynchronous enumeration interface.</summary>
    private static INamedTypeSymbol? FindCollectionInterface(INamedTypeSymbol type) =>
        type.AllInterfaces.Prepend(type).FirstOrDefault(candidate =>
            candidate.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
            || candidate.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IAsyncEnumerable<T>");

    /// <summary>Finds the dictionary interface implemented by a CLR type.</summary>
    private static INamedTypeSymbol? TryDictionary(INamedTypeSymbol? type) => type?.AllInterfaces.Prepend(type)
        .FirstOrDefault(candidate => candidate.OriginalDefinition.ToDisplayString()
            is "System.Collections.Generic.IDictionary<TKey, TValue>"
            or "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>");

    /// <summary>Checks the object and string-keyed dictionaries supported by JsonExtensionData.</summary>
    private static bool IsExtensionDataType(ITypeSymbol type) =>
        type.ToDisplayString().TrimEnd('?') == "System.Text.Json.Nodes.JsonObject" ||
        TryDictionary(type as INamedTypeSymbol) is { TypeArguments: [var key, var value] } dictionary
        && dictionary.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IDictionary<TKey, TValue>"
        && key.SpecialType == SpecialType.System_String
        && (value.SpecialType == SpecialType.System_Object || value.ToDisplayString() == "System.Text.Json.JsonElement");

    /// <summary>Identifies types whose declarations come from the supplied source.</summary>
    private static bool IsSourceType(INamedTypeSymbol type) => type.Locations.Any(location => location.IsInSource);

    /// <summary>Reads the numeric value of an enum argument.</summary>
    private static int? IntegerArgument(AttributeData? attribute) =>
        attribute?.ConstructorArguments is [{ Value: not null } value]
            ? Convert.ToInt32(value.Value, CultureInfo.InvariantCulture)
            : null;

    /// <summary>Reads an explicitly applied JsonIgnore condition and its CLR default.</summary>
    private static int IgnoreCondition(AttributeData? attribute, int fallback) => attribute is null
        ? fallback
        : attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "Condition").Value.Value is int condition
            ? condition
            : 1;

    /// <summary>Creates a targeted diagnostic for unsupported static contracts.</summary>
    private static FormatException Unsupported(ITypeSymbol type, string reason) =>
        new($"Cannot generate a JSON contract for '{CSharpSourceAnalysis.TypeName(type)}': {reason}.");

    /// <summary>Creates the JSON Schema type keyword for one JSON value kind.</summary>
    private static JsonObject Shape(string type) => new() { ["type"] = type };

    /// <summary>Maps CLR primitive and commonly serialized framework types to JSON shapes.</summary>
    private static JsonObject? PrimitiveShape(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Boolean => Shape("boolean"),
        SpecialType.System_String => Shape("string"),
        SpecialType.System_Char => new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 1 },
        SpecialType.System_SByte => IntegerShape("int8", sbyte.MinValue, sbyte.MaxValue),
        SpecialType.System_Byte => IntegerShape("uint8", byte.MinValue, byte.MaxValue),
        SpecialType.System_Int16 => IntegerShape("int16", short.MinValue, short.MaxValue),
        SpecialType.System_UInt16 => IntegerShape("uint16", ushort.MinValue, ushort.MaxValue),
        SpecialType.System_Int32 => IntegerShape("int32", int.MinValue, int.MaxValue),
        SpecialType.System_UInt32 => IntegerShape("uint32", uint.MinValue, uint.MaxValue),
        SpecialType.System_Int64 => IntegerShape("int64", long.MinValue, long.MaxValue),
        SpecialType.System_UInt64 => IntegerShape("uint64", ulong.MinValue, ulong.MaxValue),
        SpecialType.System_Single => new JsonObject { ["type"] = "number", ["format"] = "float" },
        SpecialType.System_Double => new JsonObject { ["type"] = "number", ["format"] = "double" },
        SpecialType.System_Decimal => new JsonObject { ["type"] = "number", ["format"] = "decimal" },
        _ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).TrimEnd('?') switch
        {
            "global::System.DateTime" or "global::System.DateTimeOffset" => FormattedString("date-time"),
            "global::System.DateOnly" => FormattedString("date"),
            "global::System.TimeOnly" => FormattedString("time-local"),
            "global::System.Guid" => FormattedString("uuid"),
            "global::System.Uri" => FormattedString("uri-reference"),
            "global::System.TimeSpan" => FormattedString("time-span"),
            "global::System.Version" => FormattedString("version"),
            "global::System.Text.Json.JsonDocument" or "global::System.Text.Json.JsonElement"
                or "global::System.Text.Json.Nodes.JsonNode" or "global::System.Text.Json.Nodes.JsonValue" => new JsonObject(),
            "global::System.Text.Json.Nodes.JsonObject" => Shape("object"),
            "global::System.Text.Json.Nodes.JsonArray" => Shape("array"),
            _ => null
        }
    };

    /// <summary>Builds a string schema with an interoperable format annotation.</summary>
    private static JsonObject FormattedString(string format) => new() { ["type"] = "string", ["format"] = format };

    /// <summary>Preserves the range of an integral CLR value.</summary>
    private static JsonObject IntegerShape(string format, decimal minimum, decimal maximum) => new()
    {
        ["type"] = "integer",
        ["format"] = format,
        ["minimum"] = minimum,
        ["maximum"] = maximum
    };

    /// <summary>Applies the standard string enum converter available by attribute.</summary>
    private static JsonObject BuildConvertedType(ITypeSymbol type, AttributeData converter)
    {
        var converterType = converter.ConstructorArguments is [{ Value: INamedTypeSymbol named }] ? named : null;
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType ||
            converterType is null || converterType.ConstructedFrom.ToDisplayString()
                is not ("System.Text.Json.Serialization.JsonStringEnumConverter"
                    or "System.Text.Json.Serialization.JsonStringEnumConverter<TEnum>")
            || converterType.TypeArguments is [var enumArgument] &&
                !SymbolEqualityComparer.Default.Equals(enumArgument, enumType))
        {
            throw Unsupported(type, "its custom JsonConverter changes the wire shape and cannot be evaluated statically");
        }

        var values = enumType.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue)
            .Select(field => Attribute(field, Json + "JsonStringEnumMemberNameAttribute")?.ConstructorArguments
                is [{ Value: string name }] ? name : field.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var strings = Shape("string");
        if (values.Length != 0 && Attribute(enumType, "System.FlagsAttribute") is null)
        {
            strings["enum"] = new JsonArray(values.Select(value => JsonValue.Create(value)).ToArray());
        }
        else if (values.Length != 0)
        {
            strings["examples"] = new JsonArray(values[0]);
        }

        return new JsonObject
        {
            ["anyOf"] = new JsonArray(strings, PrimitiveShape(enumType.EnumUnderlyingType!))
        };
    }

    /// <summary>Represents serializer number handling modes that put numeric values in strings.</summary>
    private static JsonObject ApplyNumberHandling(JsonObject schema, int numberHandling)
    {
        var kind = schema["type"]?.GetValue<string>();
        if (kind is not ("integer" or "number"))
        {
            var itemKeyword = kind == "array" ? "items" : kind == "object" ? "additionalProperties" : null;
            if (itemKeyword is not null && schema[itemKeyword] is JsonObject item)
            {
                schema[itemKeyword] = ApplyNumberHandling((JsonObject)item.DeepClone(), numberHandling);
            }

            return schema;
        }

        var alternatives = new JsonArray();
        if ((numberHandling & 2) != 0 || (numberHandling & 1) != 0)
        {
            var integer = kind == "integer";
            var pattern = integer ? "^-?(0|[1-9][0-9]*)$" : "^-?(0|[1-9][0-9]*)(\\.[0-9]+)?([eE][+-]?[0-9]+)?$";
            alternatives.Add(new JsonObject { ["type"] = "string", ["pattern"] = pattern, ["examples"] = new JsonArray("0") });
        }

        if ((numberHandling & 4) != 0 && schema["format"]?.GetValue<string>() is "double" or "float")
        {
            alternatives.Add(new JsonObject { ["enum"] = new JsonArray("NaN", "Infinity", "-Infinity") });
        }

        if ((numberHandling & 2) == 0 && alternatives.Count > 0)
        {
            alternatives.Insert(0, schema);
        }

        return alternatives.Count switch
        {
            0 => schema,
            1 => (JsonObject)alternatives[0]!.DeepClone(),
            _ => new JsonObject { ["anyOf"] = alternatives }
        };
    }

    /// <summary>Maps supported validation and descriptive attributes without invoking application code.</summary>
    private static void ApplyAnnotations(JsonObject schema, ISymbol member)
    {
        var type = schema["type"]?.GetValue<string>();
        foreach (var attribute in member.GetAttributes())
        {
            var name = FrameworkAttributeName(attribute);
            switch (name)
            {
                case Annotations + "RequiredAttribute" when type == "string":
                    if (attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "AllowEmptyStrings").Value.Value is not true)
                    {
                        SetBound(schema, "minLength", 1, minimum: true);
                    }
                    break;
                case Annotations + "StringLengthAttribute" when type == "string":
                    SetBound(schema, "maxLength", IntegerArgument(attribute), minimum: false);
                    if (attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "MinimumLength").Value.Value is int minimum)
                    {
                        SetBound(schema, "minLength", minimum, minimum: true);
                    }
                    break;
                case Annotations + "MinLengthAttribute" when type is "string" or "array":
                    SetBound(schema, type == "string" ? "minLength" : "minItems", IntegerArgument(attribute), minimum: true);
                    break;
                case Annotations + "MaxLengthAttribute" when type is "string" or "array":
                    SetBound(schema, type == "string" ? "maxLength" : "maxItems", IntegerArgument(attribute), minimum: false);
                    break;
                case Annotations + "RangeAttribute" when type is "integer" or "number":
                    ApplyRange(schema, attribute);
                    break;
                case Annotations + "EmailAddressAttribute" when type == "string":
                    schema["format"] = "email";
                    break;
                case Annotations + "UrlAttribute" when type == "string":
                    schema["format"] = "uri";
                    break;
                case "System.ComponentModel.DescriptionAttribute":
                    if (attribute.ConstructorArguments is [{ Value: string description }])
                    {
                        schema["description"] = description;
                    }
                    break;
            }
        }
    }

    /// <summary>Projects finite numeric range boundaries, preserving exclusive endpoints.</summary>
    private static void ApplyRange(JsonObject schema, AttributeData attribute)
    {
        var arguments = attribute.ConstructorArguments;
        if (arguments.Length is not (2 or 3)
            || !TryDecimal(arguments[^2].Value, out var minimum)
            || !TryDecimal(arguments[^1].Value, out var maximum))
        {
            return;
        }

        var minimumExclusive = attribute.NamedArguments.Any(argument =>
            argument.Key == "MinimumIsExclusive" && argument.Value.Value is true);
        var maximumExclusive = attribute.NamedArguments.Any(argument =>
            argument.Key == "MaximumIsExclusive" && argument.Value.Value is true);
        SetBound(schema, minimumExclusive ? "exclusiveMinimum" : "minimum", minimum, minimum: true);
        SetBound(schema, maximumExclusive ? "exclusiveMaximum" : "maximum", maximum, minimum: false);
    }

    /// <summary>Parses a numeric attribute argument using invariant culture.</summary>
    private static bool TryDecimal(object? value, out decimal number) => decimal.TryParse(
        Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out number);

    /// <summary>Retains the most restrictive boundary when multiple attributes constrain a value.</summary>
    private static void SetBound(JsonObject schema, string keyword, decimal? value, bool minimum)
    {
        if (value is null || value < 0 && keyword is ("minLength" or "maxLength" or "minItems" or "maxItems"))
        {
            return;
        }

        if (schema[keyword] is JsonValue current && TryDecimal(current.ToString(), out var existing))
        {
            value = minimum ? Math.Max(value.Value, existing) : Math.Min(value.Value, existing);
        }

        schema[keyword] = value.Value;
    }
}
