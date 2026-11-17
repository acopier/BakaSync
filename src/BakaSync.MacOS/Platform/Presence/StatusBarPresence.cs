using AppKit;
using BakaSync.Core.Abstractions;
using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.MacOS.Views;
using Microsoft.Extensions.Logging;

namespace BakaSync.MacOS.Platform.Presence;

/// <summary>
/// NSStatusItem-based menu-bar presence. It mirrors the application state and
/// exposes the Open / Sync now / Calendar status / Settings / Quit actions.
/// </summary>
public sealed class StatusBarPresence : IApplicationPresence, IDisposable
{
    private readonly AppSession _session;
    private readonly MainWindowController _window;
    private readonly ILogger<StatusBarPresence> _log;
    private readonly CancellationTokenSource _lifetime = new();

    private NSStatusItem? _statusItem;
    private NSMenu? _menu;
    private NSMenuItem? _openItem;
    private NSMenuItem? _syncItem;
    private NSMenuItem? _calendarItem;
    private NSMenuItem? _settingsItem;
    private bool _disposed;
    private int _syncRunning;

    public StatusBarPresence(
        AppSession session,
        MainWindowController window,
        ILogger<StatusBarPresence> log)
    {
        _session = session;
        _window = window;
        _log = log;
        _session.StateChanged += OnStateChanged;
    }

    public Task InitializeAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync(() =>
        {
            if (_statusItem is not null)
            {
                return true;
            }

            _statusItem = NSStatusBar.SystemStatusBar.CreateStatusItem(NSStatusItemLength.Variable);
            _statusItem.Visible = true;
            BuildMenu();
            Apply(_session.CurrentAccount is null
                ? PresenceState.SignedOut()
                : new PresenceState(PresenceKind.Idle, "Ready", DateTimeOffset.UtcNow));
            return true;
        }, cancellationToken);

    public Task UpdateAsync(PresenceState state, CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () =>
            {
                Apply(state);
                return true;
            },
            cancellationToken);

    public Task ShowMainWindowAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () =>
            {
                _window.Show();
                return true;
            },
            cancellationToken);

    public Task HideMainWindowAsync(CancellationToken cancellationToken)
        => MainThread.RunAsync(
            () =>
            {
                _window.Hide();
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
        _session.StateChanged -= OnStateChanged;
        _lifetime.Cancel();

        if (MainThread.IsMain)
        {
            Cleanup();
        }
        else
        {
            MainThread.Post(Cleanup);
        }
    }

    private void BuildMenu()
    {
        var menu = new NSMenu
        {
            AutoEnablesItems = false
        };

        _openItem = new NSMenuItem("Open BakaSync", (_, _) => _window.Show());
        _syncItem = new NSMenuItem("Sync Now", (_, _) => _ = RunSyncAsync());
        _calendarItem = new NSMenuItem("Calendar Status…", (_, _) => _ = ShowCalendarStatusAsync());
        _settingsItem = new NSMenuItem("Settings…", (_, _) =>
        {
            _window.Show();
            _window.Navigate(MainSection.Settings);
        });

        var quitItem = new NSMenuItem(
            "Quit BakaSync",
            (_, _) => NSApplication.SharedApplication.Terminate(null))
        {
            KeyEquivalent = "q"
        };

        menu.AddItem(_openItem);
        menu.AddItem(_syncItem);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(_calendarItem);
        menu.AddItem(_settingsItem);
        menu.AddItem(NSMenuItem.SeparatorItem);
        menu.AddItem(quitItem);

        _menu = menu;
        if (_statusItem is not null)
        {
            _statusItem.Menu = menu;
        }
    }

    private void Apply(PresenceState state)
    {
        if (_statusItem is null)
        {
            return;
        }

        var button = _statusItem.Button;
        if (button is not null)
        {
            var image = NSImage.GetSystemSymbol(IconName(state.Kind), "BakaSync");
            if (image is not null)
            {
                image.Template = true;
                button.Image = image;
                button.Title = string.Empty;
            }
            else
            {
                button.Image = null;
                button.Title = "B";
            }

            button.ToolTip = $"BakaSync — {state.Message}";
        }

        if (_syncItem is not null)
        {
            _syncItem.Enabled = _session.CurrentAccount is not null
                && state.Kind != PresenceKind.Syncing;
        }

        if (_calendarItem is not null)
        {
            _calendarItem.Enabled = _session.CurrentAccount is not null;
        }

        if (_settingsItem is not null)
        {
            _settingsItem.Enabled = true;
        }

        if (_openItem is not null)
        {
            _openItem.Enabled = true;
        }
    }

    private void OnStateChanged(object? sender, PresenceState state)
    {
        if (_disposed)
        {
            return;
        }

        MainThread.Post(() => Apply(state));
    }

    private async Task RunSyncAsync()
    {
        if (_session.CurrentAccount is null)
        {
            _window.Show();
            return;
        }

        if (Interlocked.Exchange(ref _syncRunning, 1) == 1)
        {
            return;
        }

        try
        {
            _log.LogInformation("Manual synchronization requested from the menu bar");
            var result = await Task.Run(
                () => _session.SyncNowAsync(SyncTrigger.Manual, _lifetime.Token));
            _log.LogInformation("Manual synchronization finished with {Outcome}", result.Outcome);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Manual synchronization from the menu bar failed");
        }
        finally
        {
            Interlocked.Exchange(ref _syncRunning, 0);
        }
    }

    private async Task ShowCalendarStatusAsync()
    {
        if (_session.CurrentAccount is null)
        {
            _window.Show();
            return;
        }

        try
        {
            var permission = await _session
                .GetCalendarPermissionAsync(_lifetime.Token)
                .ConfigureAwait(false);
            var settings = _session.Settings;

            var lines = new List<string>
            {
                $"Permission: {Describe(permission)}"
            };

            if (string.IsNullOrWhiteSpace(settings.CalendarId))
            {
                lines.Add("Calendar: no destination selected");
            }
            else
            {
                lines.Add($"Calendar: {settings.CalendarName ?? settings.CalendarId}");
            }

            lines.Add(settings.CalendarSyncEnabled
                ? "Calendar synchronization is enabled."
                : "Calendar synchronization is disabled.");

            await MainThread.RunAsync(
                () => UiAlerts.Info("Calendar Status", string.Join(Environment.NewLine, lines))).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not read calendar status");
            await MainThread.RunAsync(
                () => UiAlerts.Error("Calendar Status", ex.Message)).ConfigureAwait(false);
        }
    }

    private static string Describe(CalendarPermission permission) => permission switch
    {
        CalendarPermission.Authorized => "full access granted",
        CalendarPermission.WriteOnly => "write-only access granted",
        CalendarPermission.Denied => "denied",
        CalendarPermission.Restricted => "restricted",
        _ => "not requested"
    };

    private static string IconName(PresenceKind kind) => kind switch
    {
        PresenceKind.Syncing => "arrow.triangle.2.circlepath",
        PresenceKind.Success => "calendar.badge.checkmark",
        PresenceKind.Warning => "exclamationmark.triangle",
        PresenceKind.Error => "xmark.octagon",
        PresenceKind.SignedOut => "person.crop.circle.badge.xmark",
        _ => "calendar"
    };

    private void Cleanup()
    {
        if (_statusItem is not null)
        {
            _statusItem.Menu = null;
            _statusItem.Visible = false;
            _statusItem.Dispose();
            _statusItem = null;
        }

        _menu?.Dispose();
        _menu = null;
        _openItem = null;
        _syncItem = null;
        _calendarItem = null;
        _settingsItem = null;
        _lifetime.Dispose();
    }
}
