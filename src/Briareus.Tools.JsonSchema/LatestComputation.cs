namespace Briareus.Tools.JsonSchema;

/// <summary>Serializes background work and suppresses results superseded by new input.</summary>
internal sealed class LatestComputation
{
    private readonly SemaphoreSlim worker = new(1, 1);
    private CancellationTokenSource? currentRequest;

    /// <summary>Invalidates the current request and cancels any waits it has queued.</summary>
    public void Cancel()
    {
        currentRequest?.Cancel();
        currentRequest = null;
    }

    /// <summary>Computes a result off the UI thread and dispatches only the current outcome.</summary>
    public Task RunAsync<TResult>(
        Func<TResult> calculate,
        Action<TResult> onSuccess,
        Action<Exception> onFailure,
        TimeSpan debounce = default) => RunAsync(_ => calculate(), onSuccess, onFailure, debounce);

    /// <summary>Runs a cancellable calculation and dispatches only its current outcome.</summary>
    public async Task RunAsync<TResult>(
        Func<CancellationToken, TResult> calculate,
        Action<TResult> onSuccess,
        Action<Exception> onFailure,
        TimeSpan debounce = default)
    {
        Cancel();
        using var request = new CancellationTokenSource();
        currentRequest = request;
        var token = request.Token;

        try
        {
            if (debounce > TimeSpan.Zero)
            {
                await Task.Delay(debounce, token);
            }

            await worker.WaitAsync(token);
            TResult result;
            try
            {
                result = await Task.Run(() => calculate(token), token);
            }
            finally
            {
                worker.Release();
            }

            token.ThrowIfCancellationRequested();
            onSuccess(result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested)
            {
                onFailure(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(currentRequest, request))
            {
                currentRequest = null;
            }
        }
    }
}
