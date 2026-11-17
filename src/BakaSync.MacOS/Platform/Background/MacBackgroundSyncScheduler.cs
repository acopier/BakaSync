using BakaSync.Core.Abstractions;
using Foundation;
using Microsoft.Extensions.Logging;

namespace BakaSync.MacOS.Platform.Background;

/// <summary>
/// Best-effort periodic synchronization through NSBackgroundActivityScheduler.
/// macOS decides when the activity actually runs; the shared sync engine still
/// prevents overlap with manual or foreground runs.
/// </summary>
public sealed class MacBackgroundSyncScheduler : IBackgroundSyncScheduler, IDisposable
{
    public const string ActivityIdentifier = "cz.bakasync.timetable.refresh";

    private static readonly TimeSpan MaximumRunTime = TimeSpan.FromMinutes(2);

    private readonly Func<CancellationToken, Task> _work;
    private readonly ILogger<MacBackgroundSyncScheduler> _log;
    private readonly object _gate = new();

    private NSBackgroundActivityScheduler? _activity;
    private CancellationTokenSource? _lifetime;
    private bool _disposed;

    public MacBackgroundSyncScheduler(
        Func<CancellationToken, Task> work,
        ILogger<MacBackgroundSyncScheduler> log)
    {
        _work = work;
        _log = log;
    }

    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ScheduleAsync(TimeSpan interval, CancellationToken cancellationToken)
        => MainThread.RunAsync(() =>
        {
            ThrowIfDisposed();
            CancelCore();

            var seconds = Math.Max(15 * 60, interval.TotalSeconds);
            var activity = new NSBackgroundActivityScheduler(ActivityIdentifier)
            {
                Repeats = true,
                Interval = seconds,
                Tolerance = Math.Min(300, seconds / 4),
                QualityOfService = NSQualityOfService.Utility
            };

            var lifetime = new CancellationTokenSource();
            var lifetimeToken = lifetime.Token;
            lock (_gate)
            {
                _activity = activity;
                _lifetime = lifetime;
            }

            activity.Schedule(completion => _ = RunActivityAsync(completion, lifetimeToken));

            _log.LogInformation(
                "Background synchronization scheduled every {Minutes} minutes",
                Math.Round(seconds / 60));
            return true;
        }, cancellationToken);

    public Task CancelAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () =>
            {
                CancelCore();
                return true;
            },
            cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (MainThread.IsMain)
        {
            CancelCore();
            return;
        }

        try
        {
            MainThread.RunAsync(CancelCore).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Background scheduler cleanup failed");
        }
    }

    private void CancelCore()
    {
        NSBackgroundActivityScheduler? activity;
        CancellationTokenSource? lifetime;

        lock (_gate)
        {
            activity = _activity;
            lifetime = _lifetime;
            _activity = null;
            _lifetime = null;
        }

        if (lifetime is not null)
        {
            try
            {
                lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            lifetime.Dispose();
        }

        // Invalidate is the documented teardown. The wrapper is left to the GC so
        // a completion block that is already in flight can still finish safely.
        activity?.Invalidate();
    }

    /// <summary>
    /// Runs the shared work away from the activity callback thread and only then
    /// completes the activity. This avoids blocking the main thread if macOS
    /// invokes the callback there.
    /// </summary>
    private async Task RunActivityAsync(
        NSBackgroundActivityCompletionHandler completion,
        CancellationToken lifetimeToken)
    {
        var result = NSBackgroundActivityResult.Finished;
        try
        {
            using var timeout = new CancellationTokenSource(MaximumRunTime);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                lifetimeToken,
                timeout.Token);

            await Task.Run(() => _work(linked.Token), linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.LogInformation("Background synchronization was cancelled");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Background synchronization failed");
        }
        finally
        {
            try
            {
                completion(result);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Background activity completion failed");
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(MacBackgroundSyncScheduler));
        }
    }
}
