using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Owns one modern MCP notification stream and correlates its acknowledgement with the listen request.</summary>
internal sealed class McpInspectorSubscription : IAsyncDisposable
{
    private readonly string _id = $"briareus-listen-{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource<SubscriptionsListenNotifications> _acknowledgement =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _listen;

    /// <summary>Registers the acknowledgement callback before sending a long-lived SDK request.</summary>
    internal McpInspectorSubscription(McpClient client, SubscriptionsListenNotifications filter,
        McpInspectorTransportTrace trace)
    {
        _listen = ListenAsync(client, filter, trace);
    }

    /// <summary>Gets whether the listen request is still open.</summary>
    internal bool IsActive => !_listen.IsCompleted;

    /// <summary>Waits within the normal request timeout for the first stream notification.</summary>
    internal Task<SubscriptionsListenNotifications> AcknowledgeAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _acknowledgement.Task.WaitAsync(timeout, cancellationToken);

    /// <summary>Cancels the SDK request, which sends the protocol cancellation notification.</summary>
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await _listen.ConfigureAwait(false);
        }
        finally
        {
            _lifetime.Dispose();
        }
    }

    /// <summary>Uses the SDK's generic send API and keeps its notification handler scoped to the stream.</summary>
    private async Task ListenAsync(McpClient client, SubscriptionsListenNotifications filter,
        McpInspectorTransportTrace trace)
    {
        await using var handler = client.RegisterNotificationHandler(NotificationMethods.SubscriptionsAcknowledgedNotification,
            ReadAcknowledgement);
        try
        {
            await client.SendRequestAsync(new JsonRpcRequest
            {
                Id = new RequestId(_id),
                Method = RequestMethods.SubscriptionsListen,
                Params = JsonSerializer.SerializeToNode(new SubscriptionsListenRequestParams { Notifications = filter },
                    McpJsonUtilities.DefaultOptions)
            }, _lifetime.Token).ConfigureAwait(false);
            _acknowledgement.TrySetException(new InvalidOperationException("The server closed the stream before accepting the subscription."));
            trace.Record("Diagnostic", "The MCP subscription stream closed.");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            _acknowledgement.TrySetCanceled(_lifetime.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _acknowledgement.TrySetException(exception);
            trace.Record("Diagnostic", "The MCP subscription stream could not continue.");
        }
    }

    /// <summary>Accepts the filter only when the notification identifies this subscription.</summary>
    private ValueTask ReadAcknowledgement(JsonRpcNotification notification, CancellationToken cancellationToken)
    {
        if (notification.Params is JsonObject parameters && parameters["_meta"] is JsonObject metadata &&
            metadata[MetaKeys.SubscriptionId] is JsonValue identifier && identifier.TryGetValue<string>(out var value) &&
            StringComparer.Ordinal.Equals(value, _id))
        {
            try
            {
                var result = parameters.Deserialize<SubscriptionsAcknowledgedNotificationParams>(McpJsonUtilities.DefaultOptions);
                if (result?.Notifications is { } filter)
                {
                    _acknowledgement.TrySetResult(filter);
                }
                else
                {
                    _acknowledgement.TrySetException(new InvalidOperationException("The server acknowledgement omitted its notification filter."));
                }
            }
            catch (JsonException exception)
            {
                _acknowledgement.TrySetException(exception);
            }
        }

        return ValueTask.CompletedTask;
    }
}
