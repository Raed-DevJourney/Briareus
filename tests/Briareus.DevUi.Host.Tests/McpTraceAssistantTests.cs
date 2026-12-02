using Briareus.DevUi.Host;
using Xunit;

namespace Briareus.DevUi.Host.Tests;

/// <summary>Checks local trace analysis with a synthetic redacted file.</summary>
public sealed class McpTraceAssistantTests
{
    /// <summary>Includes metadata and leaves arbitrary protocol bodies and diagnostics out of the summary.</summary>
    [Fact]
    public void AnalyzeIncludesCountsAndTimingWithoutContent()
    {
        const string trace = """
            {"version":1,"entries":[
                {"kind":"Request","method":"tools/list","payload":"sentinel-payload"},
                {"kind":"Error","method":"tools/list","latencyMilliseconds":20.1,"issue":"sentinel-issue"}
            ]}
            """;
        var summary = McpTraceAssistant.Analyze(trace);
        Assert.Contains("Requests: 1", summary);
        Assert.Contains("Problem entries: 1", summary);
        Assert.Contains("20.1 ms", summary);
        Assert.Contains("tools/list", summary);
        Assert.DoesNotContain("sentinel", summary);
    }

    /// <summary>Shows the accepted format if a chat message is not a trace.</summary>
    [Fact]
    public void AnalyzeRejectsAnUnrelatedDocument() =>
        Assert.Contains("version-one", McpTraceAssistant.Analyze("""{"entries":[]}"""));
}
