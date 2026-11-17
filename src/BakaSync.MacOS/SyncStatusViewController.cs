using AppKit;
using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.Core.Presentation;
using BakaSync.MacOS.Platform;
using BakaSync.MacOS.Views;
using CoreGraphics;

namespace BakaSync.MacOS;

/// <summary>
/// Sync history plus manual sync and calendar rebuild actions.
/// </summary>
public sealed class SyncStatusViewController : NSViewController
{
    private readonly AppSession _session;
    private readonly NSTextField _subheading;
    private readonly TextViewPanel _panel;
    private readonly NSButton _syncButton;
    private readonly NSButton _rebuildButton;
    private readonly NSButton _refreshButton;
    private bool _busy;

    public SyncStatusViewController(AppSession session)
    {
        _session = session;

        var view = new FlippedView(new CGRect(0, 0, 1080 - Ui.SidebarWidth, 740));
        var heading = Ui.HeadingLabel("Sync status", new CGRect(24, 18, 600, 32));
        _subheading = Ui.Secondary(string.Empty, new CGRect(24, 52, 800, 22));

        _syncButton = Ui.Button("Sync Now", new CGRect(24, 86, 118, 30), () => _ = SyncNowAsync());
        _rebuildButton = Ui.Button("Rebuild Calendar", new CGRect(150, 86, 160, 30), () => _ = RebuildCalendarAsync());
        _refreshButton = Ui.Button("Refresh", new CGRect(318, 86, 100, 30), () => _ = ReloadAsync());

        _panel = new TextViewPanel(new CGRect(24, 130, 832, 586));

        view.AddSubview(heading);
        view.AddSubview(_subheading);
        view.AddSubview(_syncButton);
        view.AddSubview(_rebuildButton);
        view.AddSubview(_refreshButton);
        view.AddSubview(_panel.ScrollView);

        View = view;
    }

    public async Task ReloadAsync()
    {
        try
        {
            var runs = await Task.Run(
                async () => await _session.GetRecentRunsAsync(20, CancellationToken.None));

            MainThread.Post(() =>
            {
                var account = _session.CurrentAccount;
                _subheading.StringValue = account is null
                    ? "Not signed in."
                    : $"Account: {account.DisplayName ?? account.UserId} · {runs.Count} recent run(s)";

                _panel.Text = TimetableFormatter.FormatSyncHistory(runs);
            });
        }
        catch (Exception ex)
        {
            MainThread.Post(() => _panel.Text = ex.Message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _panel.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task SyncNowAsync()
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Synchronizing…");
        try
        {
            var result = await Task.Run(
                async () => await _session.SyncNowAsync(SyncTrigger.Manual, CancellationToken.None));
            SetBusy(false, Describe(result));
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            SetBusy(false, "Synchronization failed.");
            UiAlerts.Error("Sync failed", ex.Message);
        }
    }

    private async Task RebuildCalendarAsync()
    {
        if (_busy)
        {
            return;
        }

        var answer = UiAlerts.Confirm(
            "Rebuild managed calendar events?",
            "Every event created by BakaSync is removed and recreated from the locally cached timetable. " +
            "Events that were not created by BakaSync are left untouched.",
            "Rebuild",
            "Cancel");

        if (answer != 1000)
        {
            return;
        }

        SetBusy(true, "Rebuilding calendar events…");
        try
        {
            var result = await Task.Run(
                async () => await _session.RebuildCalendarAsync(CancellationToken.None));
            SetBusy(false, Describe(result));
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            SetBusy(false, "Calendar rebuild failed.");
            UiAlerts.Error("Calendar rebuild failed", ex.Message);
        }
    }

    private void SetBusy(bool busy, string message)
    {
        _busy = busy;
        _syncButton.Enabled = !busy;
        _rebuildButton.Enabled = !busy;
        _refreshButton.Enabled = !busy;
        _subheading.StringValue = message;
    }

    private static string Describe(SyncResult result)
    {
        var suffix = string.IsNullOrWhiteSpace(result.Message)
            ? string.Empty
            : $" — {result.Message}";
        return $"{result.Outcome}: lessons +{result.LessonsAdded}/~{result.LessonsUpdated}/-{result.LessonsRemoved}, " +
               $"calendar +{result.CalendarAdded}/~{result.CalendarUpdated}/-{result.CalendarRemoved}{suffix}";
    }
}
