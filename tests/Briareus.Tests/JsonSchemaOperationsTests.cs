using System.Text.Json;
using Briareus.JsonSchema.Core;
using Xunit;
using SchemaDocument = Json.Schema.JsonSchema;

namespace Briareus.Tests;

/// <summary>Exercises the public schema operations against representative inputs.</summary>
public sealed class JsonSchemaOperationsTests
{
    /// <summary>Checks that heterogeneous inputs validate without requiring occasional properties.</summary>
    [Fact]
    public void Infer_MergesArrayObjectEvidence()
    {
        const string sample = """
            [{"id":1,"label":"one","payload":null}, {"id":2.5,"payload":true}]
            """;

        var output = JsonSchemaOperations.Infer(sample);
        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        var item = root.GetProperty("items");

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", root.GetProperty("$schema").GetString());
        Assert.Equal(["id", "payload"], item.GetProperty("required").EnumerateArray()
            .Select(entry => entry.GetString()).Order(StringComparer.Ordinal));

        var schema = SchemaDocument.FromText(output);
        Assert.True(IsValid(schema, sample));
        Assert.True(IsValid(schema, """[{"id":99,"payload":null}]"""));
        Assert.False(IsValid(schema, """[{"payload":true}]"""));
        Assert.False(IsValid(schema, """[{"id":"99","payload":true}]"""));
    }

    /// <summary>Checks scalar and empty container inference against an independent validator.</summary>
    [Theory]
    [InlineData("null", "\"string\"")]
    [InlineData("false", "[]")]
    [InlineData("7", "7.5")]
    [InlineData("[]", "{}")]
    [InlineData("{}", "[]")]
    public void Infer_PreservesRootType(string sample, string incompatible)
    {
        var schema = SchemaDocument.FromText(JsonSchemaOperations.Infer(sample));

        Assert.True(IsValid(schema, sample));
        Assert.False(IsValid(schema, incompatible));
    }

    /// <summary>Checks that malformed JSON surfaces a parsing error.</summary>
    [Fact]
    public void Infer_RejectsMalformedJson()
    {
        Assert.NotNull(Record.Exception(() => JsonSchemaOperations.Infer("{\"name\":}")));
    }

    /// <summary>Checks static inspection across partial declarations and referenced DTOs.</summary>
    [Fact]
    public void FromCSharp_ResolvesPartialTypesAndSerializationAttributes()
    {
        var sources = new Dictionary<string, string>
        {
            ["Invoice.cs"] = """
                using System.Text.Json.Serialization;
                namespace Demo;

                public partial class Invoice
                {
                    [JsonPropertyName("invoice_id")]
                    public required string Id { get; init; }

                    [JsonIgnore]
                    public string LocalOnly { get; set; } = "";
                }
                """,
            ["Invoice.Details.cs"] = """
                namespace Demo;

                public partial class Invoice
                {
                    public Address? Delivery { get; set; }
                }

                public class Address
                {
                    public int Floor { get; set; }
                }
                """
        };

        Assert.Contains("Demo.Invoice", JsonSchemaOperations.ListCSharpTypes(sources));
        Assert.Contains("Demo.Address", JsonSchemaOperations.ListCSharpTypes(sources));
        var conversion = JsonSchemaOperations.FromCSharp(sources, "Demo.Invoice");
        var schema = SchemaDocument.FromText(conversion.Schema);

        using var json = JsonDocument.Parse(conversion.Json);
        Assert.True(json.RootElement.TryGetProperty("invoice_id", out _));
        Assert.False(json.RootElement.TryGetProperty("LocalOnly", out _));
        Assert.True(schema.Evaluate(json.RootElement).IsValid);
        Assert.True(IsValid(schema, """{"invoice_id":"a","Delivery":{"Floor":2}}"""));
        Assert.False(IsValid(schema, """{"Delivery":null}"""));
        Assert.False(IsValid(schema, """{"invoice_id":"a","Delivery":{"Floor":"two"}}"""));
    }

    /// <summary>Validates a JSON document using a schema from the independent test validator.</summary>
    private static bool IsValid(SchemaDocument schema, string json)
    {
        using var document = JsonDocument.Parse(json);
        return schema.Evaluate(document.RootElement).IsValid;
    }
}
