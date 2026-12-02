using System.IO;
using Briareus.Tools.ApiClient;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises offline Postman collection migration.</summary>
public sealed class ApiPostmanImportTests
{
    /// <summary>Preserves folder paths, disabled rows, request bodies, and editable path references.</summary>
    [Fact]
    public void Read_ImportsNestedRequestsWithoutAuthenticationSecrets()
    {
        const string collection = """
            {
                "info":{"schema":"https://schema.getpostman.com/json/collection/v2.1.0/collection.json"},
                "item":[{"name":"Orders","item":[{"name":"Update","request":{
                    "method":"PATCH",
                    "url":{"raw":"{{base}}/orders/:id?include=summary&access_token=hidden",
                           "query":[{"key":"include","value":"summary","disabled":true},{"key":"access_token","value":"hidden"}]},
                    "header":[{"key":"Authorization","value":"Bearer hidden"},{"key":"Accept","value":"application/json"}],
                    "auth":{"type":"bearer","bearer":[{"key":"token","value":"hidden"}]},
                    "body":{"mode":"raw","raw":"{\"confirmed\":true}","options":{"raw":{"language":"json"}}}
                }}]}]
            }
            """;
        var request = Assert.Single(ApiPostmanImport.Read(collection));

        Assert.Equal("Orders / Update", request.Name);
        Assert.Equal("PATCH", request.Draft.Method);
        Assert.Equal("{{base}}/orders/{{id}}", request.Draft.Url);
        Assert.Equal("Accept", Assert.Single(request.Draft.Headers).Name);
        Assert.False(Assert.Single(request.Draft.Query).Enabled);
        Assert.Equal(ApiBodyFormat.Json, request.Draft.BodyFormat);
        Assert.Equal("""{"confirmed":true}""", request.Draft.Body);
    }

    /// <summary>Checks that importing a local binary request requires the operator to reselect its file.</summary>
    [Fact]
    public void Read_RequiresExplicitSelectionOfBinaryInput()
    {
        const string collection = """
            {
              "info":{"schema":"https://schema.postman.com/collection/json/v2.0.0/draft-04/collection.json"},
              "item":[{"name":"Upload","request":{"method":"POST","url":"http://127.0.0.1/file?token=hidden&size=1",
                "body":{"mode":"file","file":{"src":"C:/private/input.bin"}}}}]
            }
            """;
        var request = Assert.Single(ApiPostmanImport.Read(collection));

        Assert.Equal(ApiBodyFormat.Binary, request.Draft.BodyFormat);
        Assert.Equal("http://127.0.0.1/file?size=1", request.Draft.Url);
        Assert.Empty(request.Draft.Body);
        Assert.Contains("Select", request.Note);
    }

    /// <summary>Imports URLs and header text which have no preassembled raw address.</summary>
    [Fact]
    public void Read_UsesStructuredUrlWhenRawIsAbsent()
    {
        const string collection = """
            {
              "info":{"schema":"https://schema.postman.com/json/collection/v2.1.0/collection.json"},
              "item":[{"name":"Health","request":{
                "header":"Accept: application/json\nCookie: private",
                "url":{"protocol":"https","host":["api","example","test"],"port":"8443","path":["health"]}
              }}]
            }
            """;
        var request = Assert.Single(ApiPostmanImport.Read(collection));

        Assert.Equal("https://api.example.test:8443/health", request.Draft.Url);
        Assert.Equal("Accept", Assert.Single(request.Draft.Headers).Name);
    }

    /// <summary>Rejects unrelated JSON files.</summary>
    [Fact]
    public void Read_RejectsAnUnsupportedFormat() =>
        Assert.Throws<InvalidDataException>(() => ApiPostmanImport.Read("""{"item":[]}"""));
}
