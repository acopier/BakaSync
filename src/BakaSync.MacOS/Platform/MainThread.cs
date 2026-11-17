using AppKit;
using Foundation;

namespace BakaSync.MacOS.Platform;

/// <summary>
/// Tiny bridge for work that must execute on the AppKit main thread. All EventKit
/// and UI adapter calls go through this helper.
/// </summary>
public static class MainThread
{
    public static bool IsMain => NSThread.IsMain;

    public static void Post(Action action)
    {
        if (IsMain)
        {
            action();
            return;
        }

        NSOperationQueue.MainQueue.AddOperation(action);
    }

    public static Task RunAsync(Action action, CancellationToken cancellationToken = default)
        => RunAsync(
            () =>
            {
                action();
                return true;
            },
            cancellationToken);

    public static Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        if (IsMain)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<T>(cancellationToken);
            }

            try
            {
                return Task.FromResult(action());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        NSOperationQueue.MainQueue.AddOperation(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                completion.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                completion.TrySetResult(action());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        return completion.Task;
    }
}

/// <summary>
/// Synchronization context used by <see cref="Program"/>. It posts through
/// <see cref="NSOperationQueue.MainQueue"/> instead of assuming a run loop.
/// </summary>
public sealed class MacMainThreadSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state)
        => MainThread.Post(() => d(state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (MainThread.IsMain)
        {
            d(state);
            return;
        }

        using var completed = new ManualResetEventSlim();
        Exception? failure = null;
        MainThread.Post(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                completed.Set();
            }
        });

        completed.Wait();
        if (failure is not null)
        {
            throw new AggregateException(failure);
        }
    }

    public override SynchronizationContext CreateCopy() => this;
}
