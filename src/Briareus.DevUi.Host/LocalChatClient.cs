using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Briareus.DevUi.Host;

/// <summary>Provides deterministic offline chat and read-only response analysis without an external model.</summary>
/// <param name="modelId">The synthetic identifier shown by the local model.</param>
/// <param name="respond">The local operation applied to the most recent user message.</param>
internal sealed class LocalChatClient(string modelId, Func<string, string> respond) : IChatClient
{
    private readonly ChatClientMetadata metadata = new("Briareus", defaultModelId: modelId);

    /// <inheritdoc/>
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = messages.LastOrDefault(message => message.Role == ChatRole.User)?.Text ?? string.Empty;
        var result = new ChatResponse(new ChatMessage(ChatRole.Assistant, respond(prompt)))
        {
            ResponseId = Guid.NewGuid().ToString("N"),
            ModelId = metadata.DefaultModelId,
            FinishReason = ChatFinishReason.Stop
        };
        return Task.FromResult(result);
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text)
        {
            ResponseId = response.ResponseId,
            ModelId = response.ModelId,
            FinishReason = ChatFinishReason.Stop
        };
    }

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null :
        serviceType == typeof(ChatClientMetadata) ? metadata :
        serviceType.IsInstanceOfType(this) ? this : null;

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    /// <summary>Returns a deterministic reply for the zero-configuration chat sample.</summary>
    internal static string DemoReply(string prompt)
    {
        if (prompt.Trim().Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            return "This offline demo lets you try a conversation without a model account. " +
                "Switch providers in Briareus for AI chat, or select API Response Assistant for local JSON analysis.";
        }

        return $"Local mock reply. I received {prompt.Length} characters. Type **help** to see what you can try next.";
    }
}
