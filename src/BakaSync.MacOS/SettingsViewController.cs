using System.Globalization;
using BakaSync.Core.App;
using BakaSync.Core.Models;
using BakaSync.MacOS.Platform;
using BakaSync.MacOS.Views;

namespace BakaSync.MacOS;

/// <summary>
/// Synchronization, calendar and background preferences. Calendar permission is
/// only requested from the explicit Request Access button.
/// </summary>
public sealed class SettingsViewController : NSViewController
{
    private readonly AppSession _session;

    private readonly NSTextField _pastDays;
    private readonly NSTextField _futureDays;
    private readonly NSTextField _interval;
    private readonly NSButton _backgroundEnabled;
    private readonly NSButton _calendarEnabled;
    private readonly NSButton _includeCanceled;
    private readonly NSButton _showMyEvents;
    private readonly NSButton _countFullDayAbsence;
    private readonly NSButton _countPartialAbsence;
    private readonly NSButton _syncMyEventsToCalendar;
    private readonly NSButton _showAbsenceInCalendar;
    private readonly NSPopUpButton _calendarPopup;
    private readonly NSButton _requestAccess;
    private readonly NSButton _reloadCalendars;
    private readonly NSTextField _permissionLabel;
    private readonly NSTextField _calendarHint;
    private readonly NSTextField _status;

    private CalendarInfo[] _calendars = [];
    private CalendarPermission _permission = CalendarPermission.NotDetermined;

    public SettingsViewController(AppSession session)
    {
        _session = session;

        var view = new FlippedView(new CGRect(0, 0, 1080 - Ui.SidebarWidth, 740));
        var heading = Ui.HeadingLabel("Settings", new CGRect(24, 18, 600, 32));
        var subtitle = Ui.Secondary(
            "Settings and cached data stay on this Mac.",
            new CGRect(24, 52, 760, 22));

        var syncSection = Ui.Label("Synchronization", new CGRect(24, 92, 300, 22));
        syncSection.Font = Ui.Bold;

        var pastLabel = Ui.Label("Days before today", new CGRect(24, 126, 190, 20));
        _pastDays = Ui.Input(new CGRect(220, 122, 70, 26), "7");

        var futureLabel = Ui.Label("Days after today", new CGRect(316, 126, 140, 20));
        _futureDays = Ui.Input(new CGRect(460, 122, 70, 26), "28");

        var intervalLabel = Ui.Label("Background interval", new CGRect(24, 164, 190, 20));
        _interval = Ui.Input(new CGRect(220, 160, 70, 26), "60");
        var minutesLabel = Ui.SmallSecondary("minutes (15–1440)", new CGRect(300, 164, 160, 20));

        _backgroundEnabled = Ui.Checkbox(
            "Synchronize in the background",
            new CGRect(24, 198, 360, 24),
            value: true,
            UpdateBackgroundControls);

        var calendarSection = Ui.Label("Calendar", new CGRect(24, 240, 300, 22));
        calendarSection.Font = Ui.Bold;

        _calendarEnabled = Ui.Checkbox(
            "Add lessons to a calendar",
            new CGRect(24, 270, 400, 24),
            value: false,
            UpdateCalendarControls);

        var calendarLabel = Ui.Label("Destination calendar", new CGRect(24, 304, 190, 20));
        _calendarPopup = Ui.Popup(new CGRect(220, 300, 420, 26));
        _requestAccess = Ui.Button("Request Access…", new CGRect(650, 300, 130, 28), () => _ = RequestAccessAsync());
        _reloadCalendars = Ui.Button("Reload", new CGRect(788, 300, 68, 28), () => _ = ReloadCalendarsAsync());

        _permissionLabel = Ui.SmallSecondary("Calendar access has not been checked.", new CGRect(24, 340, 832, 20));
        _calendarHint = Ui.WrappingSecondary(string.Empty, new CGRect(24, 364, 832, 40));

        _includeCanceled = Ui.Checkbox(
            "Include canceled lessons",
            new CGRect(24, 410, 420, 24),
            value: true,
            UpdateCalendarControls);

        var daySection = Ui.Label("Today and Week", new CGRect(24, 438, 390, 22));
        daySection.Font = Ui.Bold;

        _showMyEvents = Ui.Checkbox(
            "Show My Events",
            new CGRect(24, 466, 390, 24),
            value: true,
            () => { });

        _countFullDayAbsence = Ui.Checkbox(
            "Count full-day absence as no learning",
            new CGRect(24, 494, 390, 24),
            value: true,
            () => { });

        _countPartialAbsence = Ui.Checkbox(
            "Count partial class absence",
            new CGRect(24, 522, 390, 24),
            value: true,
            () => { });

        var extrasSection = Ui.Label("Calendar extras", new CGRect(470, 410, 390, 22));
        extrasSection.Font = Ui.Bold;

        _syncMyEventsToCalendar = Ui.Checkbox(
            "Add My Events",
            new CGRect(470, 438, 390, 24),
            value: false,
            UpdateCalendarControls);

        _showAbsenceInCalendar = Ui.Checkbox(
            "Add class absence markers",
            new CGRect(470, 466, 390, 24),
            value: false,
            UpdateCalendarControls);

        var saveButton = Ui.Button("Save", new CGRect(470, 494, 100, 32), () => _ = SaveAsync());
        var rebuildButton = Ui.Button("Rebuild Calendar", new CGRect(578, 494, 160, 32),
            () => _ = RebuildCalendarAsync());

        _status = NSTextField.CreateWrappingLabel(string.Empty);
        _status.Frame = new CGRect(24, 572, 832, 40);
        _status.Font = Ui.Body;
        _status.TextColor = NSColor.SecondaryLabel;
        _status.MaximumNumberOfLines = 0;

        var storage = Ui.WrappingSecondary(
            "Database: " + AppPaths.DatabasePath + "\n" +
            "Log: " + AppPaths.LogPath + "\n" +
            "Signing out removes the local cache, tokens and BakaSync calendar mappings.",
            new CGRect(24, 620, 832, 55));

        view.AddSubview(heading);
        view.AddSubview(subtitle);
        view.AddSubview(syncSection);
        view.AddSubview(pastLabel);
        view.AddSubview(_pastDays);
        view.AddSubview(futureLabel);
        view.AddSubview(_futureDays);
        view.AddSubview(intervalLabel);
        view.AddSubview(_interval);
        view.AddSubview(minutesLabel);
        view.AddSubview(_backgroundEnabled);
        view.AddSubview(calendarSection);
        view.AddSubview(_calendarEnabled);
        view.AddSubview(calendarLabel);
        view.AddSubview(_calendarPopup);
        view.AddSubview(_requestAccess);
        view.AddSubview(_reloadCalendars);
        view.AddSubview(_permissionLabel);
        view.AddSubview(_calendarHint);
        view.AddSubview(_includeCanceled);
        view.AddSubview(daySection);
        view.AddSubview(extrasSection);
        view.AddSubview(_showMyEvents);
        view.AddSubview(_countFullDayAbsence);
        view.AddSubview(_countPartialAbsence);
        view.AddSubview(_syncMyEventsToCalendar);
        view.AddSubview(_showAbsenceInCalendar);
        view.AddSubview(saveButton);
        view.AddSubview(rebuildButton);
        view.AddSubview(_status);
        view.AddSubview(storage);

        View = view;
    }

    public async Task ReloadAsync()
    {
        try
        {
            var settings = (await _session.ReloadSettingsAsync(CancellationToken.None)).Normalize();
            var permission = await _session.GetCalendarPermissionAsync(CancellationToken.None);

            IReadOnlyList<CalendarInfo> calendars = [];
            if (permission is CalendarPermission.Authorized or CalendarPermission.WriteOnly)
            {
                calendars = await _session.GetCalendarsAsync(CancellationToken.None);
            }

            MainThread.Post(() => Apply(settings, permission, calendars));
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                _status.StringValue = ex.Message;
                _status.TextColor = NSColor.SystemRed;
            });
        }
    }

    private void Apply(AppSettings settings, CalendarPermission permission, IReadOnlyList<CalendarInfo> calendars)
    {
        _pastDays.StringValue = settings.SyncPastDays.ToString(CultureInfo.InvariantCulture);
        _futureDays.StringValue = settings.SyncFutureDays.ToString(CultureInfo.InvariantCulture);
        _interval.StringValue = settings.BackgroundIntervalMinutes.ToString(CultureInfo.InvariantCulture);

        _backgroundEnabled.State = settings.BackgroundSyncEnabled ? NSCellStateValue.On : NSCellStateValue.Off;
        _calendarEnabled.State = settings.CalendarSyncEnabled ? NSCellStateValue.On : NSCellStateValue.Off;
        _includeCanceled.State = settings.IncludeCanceledInCalendar ? NSCellStateValue.On : NSCellStateValue.Off;
        _showMyEvents.State = settings.ShowMyEventsInTimetable ? NSCellStateValue.On : NSCellStateValue.Off;
        _countFullDayAbsence.State = settings.CountFullDayClassAbsence ? NSCellStateValue.On : NSCellStateValue.Off;
        _countPartialAbsence.State = settings.CountPartialClassAbsence ? NSCellStateValue.On : NSCellStateValue.Off;
        _syncMyEventsToCalendar.State = settings.SyncMyEventsToCalendar ? NSCellStateValue.On : NSCellStateValue.Off;
        _showAbsenceInCalendar.State = settings.ShowClassAbsenceInCalendar ? NSCellStateValue.On : NSCellStateValue.Off;

        ApplyPermission(permission);
        ApplyCalendars(calendars, settings.CalendarId);
        UpdateBackgroundControls();
        UpdateCalendarControls();

        _status.StringValue = "Settings loaded.";
        _status.TextColor = NSColor.SecondaryLabel;
    }

    private void ApplyPermission(CalendarPermission permission)
    {
        _permission = permission;
        _permissionLabel.StringValue = "Calendar permission: " + Describe(permission);
        _permissionLabel.TextColor = permission switch
        {
            CalendarPermission.Authorized or CalendarPermission.WriteOnly => NSColor.SystemGreen,
            CalendarPermission.Denied or CalendarPermission.Restricted => NSColor.SystemRed,
            _ => NSColor.SecondaryLabel
        };

        _calendarHint.StringValue = permission switch
        {
            CalendarPermission.Denied or CalendarPermission.Restricted =>
                "Calendar access is denied. Enable BakaSync under System Settings → Privacy & Security → Calendars, then reopen Settings.",
            CalendarPermission.Authorized or CalendarPermission.WriteOnly =>
                "BakaSync only modifies events whose notes contain its BakaSyncId marker. Other events are never touched.",
            _ =>
                "Calendar access has not been requested. Choose Request Access to allow BakaSync to manage its own timetable events."
        };
    }

    private void ApplyCalendars(IReadOnlyList<CalendarInfo> calendars, string? selectedCalendarId)
    {
        _calendars = [.. calendars.Where(calendar => calendar.CanModify)];
        _calendarPopup.RemoveAllItems();

        foreach (var calendar in _calendars)
        {
            _calendarPopup.AddItem(FormatCalendar(calendar));
        }

        if (_calendars.Length == 0)
        {
            _calendarPopup.AddItem("No writable calendars");
            return;
        }

        var selected = Array.FindIndex(
            _calendars,
            calendar => string.Equals(calendar.Id, selectedCalendarId, StringComparison.Ordinal));

        _calendarPopup.SelectItem(selected >= 0 ? selected : 0);
    }

    private void UpdateCalendarControls()
    {
        var enabled = _calendarEnabled.State == NSCellStateValue.On
                      && _permission is CalendarPermission.Authorized or CalendarPermission.WriteOnly;

        _calendarPopup.Enabled = enabled && _calendars.Length > 0;
        _reloadCalendars.Enabled = _permission is CalendarPermission.Authorized or CalendarPermission.WriteOnly;
        _requestAccess.Enabled = _permission == CalendarPermission.NotDetermined;
        _includeCanceled.Enabled = _calendarEnabled.State == NSCellStateValue.On;
        _syncMyEventsToCalendar.Enabled = enabled;
        _showAbsenceInCalendar.Enabled = enabled;
    }

    private void UpdateBackgroundControls()
    {
        _interval.Enabled = _backgroundEnabled.State == NSCellStateValue.On;
    }

    private async Task RequestAccessAsync()
    {
        _requestAccess.Enabled = false;
        _status.StringValue = "Requesting calendar access…";
        _status.TextColor = NSColor.SecondaryLabel;

        try
        {
            var permission = await _session.RequestCalendarAccessAsync(CancellationToken.None);
            MainThread.Post(() => ApplyPermission(permission));

            if (permission is CalendarPermission.Authorized or CalendarPermission.WriteOnly)
            {
                await ReloadCalendarsAsync();
            }
            else
            {
                MainThread.Post(() => UiAlerts.Info(
                    "Calendar access",
                    "BakaSync does not have calendar access. You can grant it in " +
                    "System Settings → Privacy & Security → Calendars."));
            }
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                _status.StringValue = ex.Message;
                _status.TextColor = NSColor.SystemRed;
            });
        }
        finally
        {
            MainThread.Post(UpdateCalendarControls);
        }
    }

    private async Task ReloadCalendarsAsync()
    {
        try
        {
            var permission = await _session.GetCalendarPermissionAsync(CancellationToken.None);
            IReadOnlyList<CalendarInfo> calendars = [];
            if (permission is CalendarPermission.Authorized or CalendarPermission.WriteOnly)
            {
                calendars = await _session.GetCalendarsAsync(CancellationToken.None);
            }

            MainThread.Post(() =>
            {
                ApplyPermission(permission);
                ApplyCalendars(calendars, _session.Settings.CalendarId);
                UpdateCalendarControls();
                _status.StringValue = calendars.Count == 0
                    ? "No writable calendars were found."
                    : $"{calendars.Count} calendar(s) found.";
                _status.TextColor = NSColor.SecondaryLabel;
            });
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                _status.StringValue = ex.Message;
                _status.TextColor = NSColor.SystemRed;
            });
        }
    }

    private async Task SaveAsync()
    {
        if (!int.TryParse(_pastDays.StringValue.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var past)
            || past is < 0 or > 60)
        {
            ShowValidationError("Days before today must be a whole number between 0 and 60.");
            return;
        }

        if (!int.TryParse(_futureDays.StringValue.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture,
                out var future)
            || future is < 1 or > 120)
        {
            ShowValidationError("Days after today must be a whole number between 1 and 120.");
            return;
        }

        if (!int.TryParse(_interval.StringValue.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture,
                out var interval)
            || interval is < 15 or > 1440)
        {
            ShowValidationError("The background interval must be between 15 and 1440 minutes.");
            return;
        }

        var selectedIndex = (int)_calendarPopup.IndexOfSelectedItem;
        var selectedCalendar = selectedIndex >= 0 && selectedIndex < _calendars.Length
            ? _calendars[selectedIndex]
            : null;

        var calendarEnabled = _calendarEnabled.State == NSCellStateValue.On;
        if (calendarEnabled && selectedCalendar is null)
        {
            ShowValidationError("Choose a destination calendar before enabling calendar synchronization.");
            return;
        }

        var settings = new AppSettings
        {
            SyncPastDays = past,
            SyncFutureDays = future,
            BackgroundSyncEnabled = _backgroundEnabled.State == NSCellStateValue.On,
            BackgroundIntervalMinutes = interval,
            CalendarSyncEnabled = calendarEnabled,
            CalendarId = selectedCalendar?.Id ?? _session.Settings.CalendarId,
            CalendarName = selectedCalendar?.Title ?? _session.Settings.CalendarName,
            IncludeCanceledInCalendar = _includeCanceled.State == NSCellStateValue.On,
            ShowMyEventsInTimetable = _showMyEvents.State == NSCellStateValue.On,
            CountFullDayClassAbsence = _countFullDayAbsence.State == NSCellStateValue.On,
            CountPartialClassAbsence = _countPartialAbsence.State == NSCellStateValue.On,
            SyncMyEventsToCalendar = _syncMyEventsToCalendar.State == NSCellStateValue.On,
            ShowClassAbsenceInCalendar = _showAbsenceInCalendar.State == NSCellStateValue.On
        };

        try
        {
            await _session.SaveSettingsAsync(settings, CancellationToken.None);
            MainThread.Post(() =>
            {
                _status.StringValue = "Settings saved.";
                _status.TextColor = NSColor.SystemGreen;
            });
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                _status.StringValue = ex.Message;
                _status.TextColor = NSColor.SystemRed;
            });
        }
    }

    private async Task RebuildCalendarAsync()
    {
        var answer = UiAlerts.Confirm(
            "Rebuild managed calendar events?",
            "Every event created by BakaSync is removed and recreated from the cached timetable. " +
            "Other calendar events are left untouched.",
            "Rebuild",
            "Cancel");

        if (answer != 1000)
        {
            return;
        }

        try
        {
            var result = await Task.Run(async () => await _session.RebuildCalendarAsync(CancellationToken.None));
            MainThread.Post(() =>
            {
                _status.StringValue =
                    $"{result.Outcome}: calendar +{result.CalendarAdded}/~{result.CalendarUpdated}/-{result.CalendarRemoved}";
                _status.TextColor = result.IsSuccess ? NSColor.SystemGreen : NSColor.SystemOrange;
            });
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                _status.StringValue = ex.Message;
                _status.TextColor = NSColor.SystemRed;
            });
        }
    }

    private void ShowValidationError(string message)
    {
        _status.StringValue = message;
        _status.TextColor = NSColor.SystemRed;
        UiAlerts.Error("Settings", message);
    }

    private static string FormatCalendar(CalendarInfo calendar)
        => string.IsNullOrWhiteSpace(calendar.Source)
            ? calendar.Title
            : $"{calendar.Title} — {calendar.Source}";

    private static string Describe(CalendarPermission permission) => permission switch
    {
        CalendarPermission.Authorized => "full access granted",
        CalendarPermission.WriteOnly => "write-only access granted",
        CalendarPermission.Denied => "denied",
        CalendarPermission.Restricted => "restricted",
        _ => "not requested"
    };
}
