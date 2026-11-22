using System.Globalization;
using BakaSync.Core.App;
using BakaSync.Core.Presentation;
using BakaSync.Core.Sync;
using BakaSync.MacOS.Platform;
using BakaSync.MacOS.Views;

namespace BakaSync.MacOS;

/// <summary>
/// Day or week timetable backed by the local SQLite cache. Cached lessons are
/// shown immediately; the synchronization engine updates them in the background.
/// </summary>
public sealed class TimetableViewController : NSViewController
{
    private readonly AppSession _session;
    private readonly bool _weekMode;
    private readonly NSTextField _subheading;
    private readonly TextViewPanel _panel;
    private DateOnly _anchor;
    private int _loadVersion;

    public TimetableViewController(AppSession session, bool weekMode)
    {
        _session = session;
        _weekMode = weekMode;
        _anchor = DateOnly.FromDateTime(DateTime.Today);

        var view = new FlippedView(new CGRect(0, 0, 1080 - Ui.SidebarWidth, 740));
        var heading = Ui.HeadingLabel(
            weekMode ? "Week" : "Today",
            new CGRect(24, 18, 600, 32));
        _subheading = Ui.Secondary(string.Empty, new CGRect(24, 52, 760, 22));

        var previous = Ui.Button("‹ Previous", new CGRect(24, 86, 110, 30), () => Shift(-1));
        var current = Ui.Button(weekMode ? "This Week" : "Today", new CGRect(142, 86, 110, 30), GoToday);
        var next = Ui.Button("Next ›", new CGRect(260, 86, 110, 30), () => Shift(1));

        _panel = new TextViewPanel(new CGRect(24, 130, 832, 586));

        view.AddSubview(heading);
        view.AddSubview(_subheading);
        view.AddSubview(previous);
        view.AddSubview(current);
        view.AddSubview(next);
        view.AddSubview(_panel.ScrollView);

        View = view;
    }

    public async Task ReloadAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        try
        {
            var from = _weekMode ? TimetableFormatter.StartOfWeek(_anchor) : _anchor;
            var to = _weekMode ? from.AddDays(6) : _anchor;

            var (lessons, schoolEvents) = await Task.Run(async () =>
            {
                var cachedLessons = await _session.GetLessonsAsync(from, to, CancellationToken.None);
                var cachedEvents = await _session.GetEventsAsync(from, to, CancellationToken.None);
                return (cachedLessons, cachedEvents);
            });

            MainThread.Post(() =>
            {
                if (version != _loadVersion)
                {
                    return;
                }

                _subheading.StringValue = _weekMode
                    ? $"Week of {from:dddd, d. M. yyyy}"
                    : _anchor.ToString("dddd, d. M. yyyy", CultureInfo.InvariantCulture);

                var settings = _session.Settings;
                var displayedEvents = settings.ShowMyEventsInTimetable
                    ? schoolEvents
                    : [];
                var absences = AbsenceCalculator.Calculate(
                    lessons,
                    includeFullDay: settings.CountFullDayClassAbsence,
                    includePartial: settings.CountPartialClassAbsence);

                _panel.Text = _weekMode
                    ? TimetableFormatter.FormatWeek(_anchor, lessons, displayedEvents, absences)
                    : TimetableFormatter.FormatDay(_anchor, lessons, displayedEvents, absences);
            });
        }
        catch (Exception ex)
        {
            MainThread.Post(() =>
            {
                if (version != _loadVersion)
                {
                    return;
                }

                _subheading.StringValue = "Could not load the timetable.";
                _panel.Text = ex.Message;
            });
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

    private void Shift(int amount)
    {
        _anchor = _weekMode
            ? _anchor.AddDays(7 * amount)
            : _anchor.AddDays(amount);
        _ = ReloadAsync();
    }

    private void GoToday()
    {
        _anchor = DateOnly.FromDateTime(DateTime.Today);
        _ = ReloadAsync();
    }
}
