using System.IO;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Briareus.Tools.McpInspector;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises SDK extension operations using an isolated in-memory MCP peer.</summary>
public sealed class McpExtensionsSdkIntegrationTests
{
    private const string SkillUri = "skill://fixture/SKILL.md";
    private const string SkillText = "---\nname: fixture\ndescription: Local fixture\n---\nSynthetic instructions.";
    private const string AppUri = "ui://fixture/view.html";
    private const string AppMarkup = "<h1>Local fixture</h1>";
    private const string TaskId = "fixture-task";
    private const string Stamp = "2026-07-28T12:00:00Z";

    /// <summary>Validates task opt-in, a completed task, digest-checked skill reads, and typed App links.</summary>
    [Fact]
    public async Task SdkExtensionsInspectDeterministicResponses()
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var clientOutput = new Pipe();
        var serverOutput = new Pipe();
        var fixture = RunFixtureAsync(clientOutput.Reader.AsStream(), serverOutput.Writer.AsStream(), lifetime.Token);
        var transport = new StreamClientTransport(clientOutput.Writer.AsStream(), serverOutput.Reader.AsStream());
        try
        {
            await using var client = await McpClient.CreateAsync(transport,
                new McpClientOptions { ProtocolVersion = "2026-07-28" }, cancellationToken: lifetime.Token);
            Assert.Equal(new McpExtensionAvailability(true, true, true), McpExtensionOperations.GetAvailability(client));

            var tool = McpExtensionOperations.CreateTaskToolRequest("echo", """{"message":"fixture"}""");
            var start = await client.CallToolAsTaskAsync(tool, lifetime.Token);
            Assert.Equal(TaskId, start.TaskCreated?.TaskId);
            var completed = await client.GetTaskAsync(TaskId, lifetime.Token);
            Assert.Equal(McpTaskStatus.Completed, completed.Status);

            var listed = Assert.Single(await McpExtensionOperations.ListSkillsAsync(client, lifetime.Token));
            Assert.Equal(SkillUri, listed.Uri);
            var refreshed = await McpExtensionOperations.GetSkillAsync(client, listed.Uri, lifetime.Token);
            var file = Assert.Single(refreshed.Files!);
            Assert.Equal(SkillText, await McpExtensionOperations.ReadSkillFileAsync(client, refreshed, file, lifetime.Token));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                McpExtensionOperations.ReadSkillFileAsync(client, refreshed, file, lifetime.Token));

            var app = Assert.Single(await McpExtensionOperations.ListAppsAsync(client, lifetime.Token));
            Assert.Equal(new McpAppEntry("echo", AppUri, "model"), app);
            var resource = await McpExtensionOperations.ReadAppAsync(client, app.Uri, lifetime.Token);
            Assert.Equal(AppMarkup, resource.Html);
            Assert.Contains("prefersBorder", resource.Metadata, StringComparison.Ordinal);
        }
        finally
        {
            await lifetime.CancelAsync();
            try
            {
                await fixture;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>Answers explicitly selected extension requests without accessing the network.</summary>
    private static async Task RunFixtureAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(input);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true };
        var skillReads = 0;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            using var request = JsonDocument.Parse(line);
            var message = request.RootElement;
            if (!message.TryGetProperty("id", out var id))
            {
                continue;
            }

            var method = message.GetProperty("method").GetString();
            message.TryGetProperty("params", out var parameters);
            if (method == "tools/call")
            {
                Assert.True(parameters.GetProperty("_meta").GetProperty("io.modelcontextprotocol/clientCapabilities")
                    .GetProperty("extensions").TryGetProperty("io.modelcontextprotocol/tasks", out _));
            }

            var badSkillRead = method == "resources/read" && parameters.GetProperty("uri").GetString() == SkillUri && skillReads++ > 0;
            var result = CreateResult(method, parameters, badSkillRead);
            object response = result is null
                ? new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } }
                : new { jsonrpc = "2.0", id, result };
            await writer.WriteLineAsync(JsonSerializer.Serialize(response).AsMemory(), cancellationToken);
        }
    }

    /// <summary>Builds the smallest valid responses for the SDK's typed extension APIs.</summary>
    private static object? CreateResult(string? method, JsonElement parameters, bool badSkillRead) => method switch
    {
        "server/discover" => new
        {
            supportedVersions = new[] { "2026-07-28" },
            capabilities = new
            {
                tools = new { },
                resources = new { },
                extensions = new Dictionary<string, object>
                {
                    ["io.modelcontextprotocol/tasks"] = new { },
                    ["io.modelcontextprotocol/skills"] = new { },
                    ["io.modelcontextprotocol/ui"] = new { }
                }
            }
        },
        "tools/list" => new
        {
            tools = new[]
            {
                new
                {
                    name = "echo",
                    inputSchema = new { type = "object" },
                    _meta = new { ui = new { resourceUri = AppUri, visibility = new[] { "model" } } }
                }
            }
        },
        "tools/call" => new { resultType = "task", taskId = TaskId, status = "working", createdAt = Stamp, lastUpdatedAt = Stamp },
        "tasks/get" => new
        {
            taskId = TaskId,
            status = "completed",
            createdAt = Stamp,
            lastUpdatedAt = Stamp,
            result = new { content = new[] { new { type = "text", text = "complete" } } }
        },
        "skills/list" => new { skills = new[] { CreateSkill() } },
        "skills/get" => new { skill = CreateSkill() },
        "resources/read" when parameters.GetProperty("uri").GetString() == SkillUri => new
        {
            contents = new[] { new { uri = SkillUri, mimeType = "text/markdown", text = badSkillRead ? SkillText + "." : SkillText } }
        },
        "resources/read" when parameters.GetProperty("uri").GetString() == AppUri => new
        {
            contents = new[]
            {
                new { uri = AppUri, mimeType = "text/html;profile=mcp-app", text = AppMarkup, _meta = new { ui = new { prefersBorder = true } } }
            }
        },
        _ => null
    };

    /// <summary>Builds the advertised skill manifest from fixed fixture bytes.</summary>
    private static object CreateSkill()
    {
        var bytes = Encoding.UTF8.GetBytes(SkillText);
        var digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
        return new
        {
            uri = SkillUri,
            frontmatter = new { name = "fixture", description = "Local fixture" },
            resources = new[] { new { uri = SkillUri, digest, size = bytes.Length } }
        };
    }
}
