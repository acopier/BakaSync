using AppKit;
using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.MacOS.Platform;
using BakaSync.MacOS.Views;
using CoreGraphics;

namespace BakaSync.MacOS;

public enum MainSection
{
    Today,
    Week,
    SyncStatus,
    Settings
}

/// <summary>
/// Root sidebar plus content host. The sidebar is always present; the section
/// buttons only appear after sign-in.
/// </summary>
public sealed class RootViewController : NSViewController
{
    private readonly AppSession _session;
    private readonly NSView _root;
    private readonly NSView _sidebar;
    private readonly NSView _content;
    private readonly NSTextField _accountLabel;
    private readonly NSTextField _statusLabel;
    private readonly NSButton _todayButton;
    private readonly NSButton _weekButton;
    private readonly NSButton _syncStatusButton;
    private readonly NSButton _settingsButton;
    private readonly NSButton _signOutButton;

    private LoginViewController? _login;
    private TimetableViewController? _today;
    private TimetableViewController? _week;
    private SyncStatusViewController? _syncStatus;
    private SettingsViewController? _settings;
    private MainSection _current = MainSection.Today;
    private bool _signedIn;

    public RootViewController(AppSession session)
    {
        _session = session;

        _root = new FlippedView(new CGRect(0, 0, 1080, 740));
        _sidebar = new FlippedView(new CGRect(0, 0, Ui.SidebarWidth, 740))
        {
            AutoresizingMask = NSViewResizingMask.HeightSizable
        };
        _content = new FlippedView(new CGRect(Ui.SidebarWidth, 0, 1080 - Ui.SidebarWidth, 740))
        {
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };

        _root.AddSubview(_sidebar);
        _root.AddSubview(_content);

        var title = Ui.HeadingLabel("BakaSync", new CGRect(20, 24, 160, 30));
        _accountLabel = Ui.WrappingSecondary("Not signed in", new CGRect(20, 60, 160, 44));
        _statusLabel = Ui.WrappingSecondary("Starting…", new CGRect(20, 110, 160, 44));

        _sidebar.AddSubview(title);
        _sidebar.AddSubview(_accountLabel);
        _sidebar.AddSubview(_statusLabel);

        _todayButton = AddSectionButton("Today", 184, () => ShowSection(MainSection.Today));
        _weekButton = AddSectionButton("Week", 224, () => ShowSection(MainSection.Week));
        _syncStatusButton = AddSectionButton("Sync status", 264, () => ShowSection(MainSection.SyncStatus));
        _settingsButton = AddSectionButton("Settings", 304, () => ShowSection(MainSection.Settings));
        _signOutButton = Ui.Button("Sign Out", new CGRect(20, 364, 160, 30), () => _ = SignOutAsync());
        _sidebar.AddSubview(_signOutButton);

        View = _root;

        _session.StateChanged += OnStateChanged;
        UpdateChrome();
    }

    public Task ReloadAsync()
        => MainThread.RunAsync(() =>
        {
            UpdateChrome();
            if (_session.CurrentAccount is null)
            {
                ShowLogin();
            }
            else
            {
                ShowMain();
            }

            return true;
        });

    public void ShowSection(MainSection section)
    {
        if (_session.CurrentAccount is null)
        {
            ShowLogin();
            return;
        }

        _current = section;
        switch (section)
        {
            case MainSection.Today:
                _today ??= new TimetableViewController(_session, weekMode: false);
                Swap(_today);
                _ = _today.ReloadAsync();
                break;
            case MainSection.Week:
                _week ??= new TimetableViewController(_session, weekMode: true);
                Swap(_week);
                _ = _week.ReloadAsync();
                break;
            case MainSection.SyncStatus:
                _syncStatus ??= new SyncStatusViewController(_session);
                Swap(_syncStatus);
                _ = _syncStatus.ReloadAsync();
                break;
            case MainSection.Settings:
                _settings ??= new SettingsViewController(_session);
                Swap(_settings);
                _ = _settings.ReloadAsync();
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _session.StateChanged -= OnStateChanged;
            _login?.Dispose();
            _today?.Dispose();
            _week?.Dispose();
            _syncStatus?.Dispose();
            _settings?.Dispose();
        }

        base.Dispose(disposing);
    }

    private NSButton AddSectionButton(string title, float y, Action action)
    {
        var button = Ui.Button(title, new CGRect(20, y, 160, 30), action);
        _sidebar.AddSubview(button);
        return button;
    }

    private void Swap(NSViewController controller)
    {
        foreach (var view in _content.Subviews)
        {
            view.RemoveFromSuperview();
        }

        var child = controller.View;
        child.Frame = _content.Bounds;
        child.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
        _content.AddSubview(child);
    }

    private void ShowLogin()
    {
        _login ??= new LoginViewController(_session, OnSignedIn);
        Swap(_login);
        _login.FocusSchoolUrl();
    }

    private void ShowMain()
    {
        if (_session.CurrentAccount is null)
        {
            ShowLogin();
            return;
        }

        UpdateChrome();
        ShowSection(_current);
    }

    private void UpdateChrome()
    {
        var account = _session.CurrentAccount;
        _signedIn = account is not null;

        _accountLabel.StringValue = account is null
            ? "Not signed in"
            : string.IsNullOrWhiteSpace(account.SchoolName)
                ? account.DisplayName ?? account.UserId
                : $"{account.DisplayName ?? account.UserId}\n{account.SchoolName}";

        _todayButton.Hidden = !_signedIn;
        _weekButton.Hidden = !_signedIn;
        _syncStatusButton.Hidden = !_signedIn;
        _settingsButton.Hidden = !_signedIn;
        _signOutButton.Hidden = !_signedIn;
    }

    private void OnSignedIn()
    {
        MainThread.Post(() =>
        {
            UpdateChrome();
            ShowSection(MainSection.Today);
        });
    }

    private void OnStateChanged(object? sender, PresenceState state)
    {
        MainThread.Post(() =>
        {
            _statusLabel.StringValue = state.Message;

            var signedIn = _session.CurrentAccount is not null;
            if (signedIn != _signedIn)
            {
                _signedIn = signedIn;
                UpdateChrome();
                if (signedIn)
                {
                    ShowMain();
                }
                else
                {
                    ShowLogin();
                }

                return;
            }

            if (signedIn && state.Kind is PresenceKind.Success or PresenceKind.Warning or PresenceKind.Error)
            {
                RefreshCurrent();
            }
        });
    }

    private void RefreshCurrent()
    {
        switch (_current)
        {
            case MainSection.Today:
                _ = _today?.ReloadAsync();
                break;
            case MainSection.Week:
                _ = _week?.ReloadAsync();
                break;
            case MainSection.SyncStatus:
                _ = _syncStatus?.ReloadAsync();
                break;
            case MainSection.Settings:
                _ = _settings?.ReloadAsync();
                break;
        }
    }

    private async Task SignOutAsync()
    {
        var answer = UiAlerts.Confirm(
            "Sign out of BakaSync?",
            "Choose whether BakaSync should also remove the events it created in your calendar. " +
            "Locally cached lessons, tokens and calendar mappings are always removed.",
            "Sign Out & Remove Events",
            "Sign Out & Keep Events",
            "Cancel");

        if (answer == 1000)
        {
            await LogoutAsync(removeCalendarEvents: true);
        }
        else if (answer == 1001)
        {
            await LogoutAsync(removeCalendarEvents: false);
        }
    }

    private async Task LogoutAsync(bool removeCalendarEvents)
    {
        try
        {
            await Task.Run(
                () => _session.LogoutAsync(removeCalendarEvents, CancellationToken.None));
        }
        catch (Exception ex)
        {
            MainThread.Post(() => UiAlerts.Error("Sign out failed", ex.Message));
            return;
        }

        MainThread.Post(() =>
        {
            ShowLogin();

            // Drop the old section controllers without disposing them: an
            // in-flight reload may still be completing and will simply update
            // detached views. They are released once those tasks finish.
            _today = null;
            _week = null;
            _syncStatus = null;
            _settings = null;

            _login?.Reset();
            UpdateChrome();
        });
    }
}
