using BakaSync.Core;
using BakaSync.Core.Abstractions;
using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.Infrastructure;
using BakaSync.MacOS.Platform;
using BakaSync.MacOS.Platform.Background;
using BakaSync.MacOS.Platform.Calendar;
using BakaSync.MacOS.Platform.Logging;
using BakaSync.MacOS.Platform.Presence;
using BakaSync.MacOS.Platform.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BakaSync.MacOS;

/// <summary>
/// Composition root for the macOS host. Portable services are registered by
/// Core/Infrastructure; this class only wires platform adapters.
/// </summary>
public sealed class AppHost : IDisposable
{
    private static readonly TimeSpan ForegroundFreshness = TimeSpan.FromMinutes(10);

    private readonly ServiceProvider _services;
    private readonly AppSession _session;
    private readonly MainWindowController _window;
    private readonly StatusBarPresence _presence;
    private readonly ILogger<AppHost> _log;
    private readonly SemaphoreSlim _activationSync = new(1, 1);
    private bool _disposed;

    private AppHost(
        ServiceProvider services,
        AppSession session,
        MainWindowController window,
        StatusBarPresence presence,
        ILogger<AppHost> log)
    {
        _services = services;
        _session = session;
        _window = window;
        _presence = presence;
        _log = log;
    }

    public static AppHost Create()
    {
        var supportDirectory = AppPaths.SupportDirectory;
        var logDirectory = AppPaths.LogDirectory;
        Directory.CreateDirectory(supportDirectory);
        Directory.CreateDirectory(logDirectory);

        var databasePath = AppPaths.DatabasePath;
        var logPath = AppPaths.LogPath;

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddFilter("Microsoft", LogLevel.Warning);
            builder.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
            builder.AddProvider(new FileLoggerProvider(logPath));
        });

        services.AddBakaSyncCore();
        services.AddBakaSyncInfrastructure(databasePath);

        services.AddSingleton<ITokenStore, KeychainTokenStore>();
        services.AddSingleton<ICalendarService, EventKitCalendarService>();

        services.AddSingleton<IBackgroundSyncScheduler>(sp =>
        {
            var log = sp.GetRequiredService<ILogger<MacBackgroundSyncScheduler>>();
            return new MacBackgroundSyncScheduler(
                async cancellationToken =>
                {
                    var session = sp.GetRequiredService<AppSession>();
                    var result = await session
                        .SyncNowAsync(SyncTrigger.Background, cancellationToken)
                        .ConfigureAwait(false);

                    log.LogInformation(
                        "Background synchronization finished with {Outcome}",
                        result.Outcome);
                },
                log);
        });

        services.AddSingleton<MainWindowController>();
        services.AddSingleton<StatusBarPresence>();

        var provider = services.BuildServiceProvider();
        var session = provider.GetRequiredService<AppSession>();
        var window = provider.GetRequiredService<MainWindowController>();
        var presence = provider.GetRequiredService<StatusBarPresence>();
        var log = provider.GetRequiredService<ILogger<AppHost>>();

        log.LogInformation("BakaSync host created. Database: {DatabasePath}", databasePath);
        return new AppHost(provider, session, window, presence, log);
    }

    public async Task StartAsync()
    {
        await _presence.InitializeAsync(CancellationToken.None).ConfigureAwait(true);
        await _session.InitializeAsync(CancellationToken.None).ConfigureAwait(true);
        await _window.Root.ReloadAsync().ConfigureAwait(true);
        ShowMainWindow();

        // The cached timetable is already visible; refresh it in the background
        // when the last successful run is old (or this is the first launch).
        _ = RefreshIfStaleAsync();
    }

    public void ShowMainWindow() => _window.Show();

    /// <summary>
    /// Checks freshness when the app becomes active. The actual synchronization
    /// runs off the UI thread; the shared sync engine prevents overlaps.
    /// </summary>
    public void RefreshOnActivation()
    {
        if (_disposed || _session.CurrentAccount is null)
        {
            return;
        }

        _ = RefreshIfStaleAsync();
    }

    public void LogFatal(Exception exception) => _log.LogCritical(exception, "Unhandled host failure");

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _log.LogInformation("BakaSync shutting down");
        _services.Dispose();
        _activationSync.Dispose();
    }

    private async Task RefreshIfStaleAsync()
    {
        if (_session.CurrentAccount is null)
        {
            return;
        }

        if (!await _activationSync.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var runs = await _session
                .GetRecentRunsAsync(1, CancellationToken.None)
                .ConfigureAwait(false);

            var lastCompleted = runs.Count > 0
                ? runs[0].CompletedAtUtc
                : DateTimeOffset.MinValue;

            if (DateTimeOffset.UtcNow - lastCompleted < ForegroundFreshness)
            {
                return;
            }

            _log.LogInformation("Cached school data is stale; synchronizing after activation");
            await _session
                .SyncNowAsync(SyncTrigger.Foreground, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Foreground synchronization failed");
        }
        finally
        {
            _activationSync.Release();
        }
    }
}
