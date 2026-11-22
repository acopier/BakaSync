using System.Globalization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Microsoft.Extensions.Logging;

namespace BakaSync.Core.Sync;

/// <summary>
/// Reconciles normalized lessons with the managed calendar events. All decisions
/// live here; platform adapters only perform the actual calendar operations.
/// </summary>
public sealed class CalendarReconciler
{
    private readonly ICalendarService _calendar;
    private readonly ICalendarMappingStore _mappings;
    private readonly ILogger<CalendarReconciler> _log;
    private readonly TimeProvider _time;

    public CalendarReconciler(
        ICalendarService calendar,
        ICalendarMappingStore mappings,
        TimeProvider time,
        ILogger<CalendarReconciler> log)
    {
        _calendar = calendar;
        _mappings = mappings;
        _time = time;
        _log = log;
    }

    public async Task<CalendarReconcileResult> ReconcileAsync(
        Account account,
        IReadOnlyList<Lesson> lessons,
        AppSettings settings,
        CancellationToken cancellationToken,
        IReadOnlyList<SchoolEvent>? schoolEvents = null,
        IReadOnlyList<ClassAbsence>? absences = null)
    {
        if (!settings.CalendarSyncEnabled)
        {
            return CalendarReconcileResult.SkippedBecause("Calendar synchronization is disabled.");
        }

        if (string.IsNullOrWhiteSpace(settings.CalendarId))
        {
            return CalendarReconcileResult.SkippedBecause("No calendar has been selected.");
        }

        var permission = await _calendar.GetPermissionAsync(cancellationToken);
        if (permission == CalendarPermission.NotDetermined)
        {
            permission = await _calendar.RequestAccessAsync(cancellationToken);
        }

        if (permission is not (CalendarPermission.Authorized or CalendarPermission.WriteOnly))
        {
            return CalendarReconcileResult.SkippedBecause("Calendar access was not granted.");
        }

        var mappings = (await _mappings.GetForAccountAsync(account.Id, cancellationToken))
            .ToDictionary(m => m.MappingKey, StringComparer.Ordinal);

        var managedLessons = lessons
            .Where(l => l.ChangeType != LessonChangeType.Removed)
            .Where(l => !l.IsCanceled || settings.IncludeCanceledInCalendar)
            .ToArray();

        var wantedKeys = managedLessons
            .Select(l => LessonKeys.CreateMappingKey(account.Id, l.LessonKey))
            .ToHashSet(StringComparer.Ordinal);

        var extraEvents = new List<(string MappingKey, string ContentHash, CalendarEvent Event)>();

        if (settings.SyncMyEventsToCalendar)
        {
            foreach (var schoolEvent in schoolEvents ?? [])
            {
                var times = schoolEvent.Times
                    .Where(time => time.StartDate <= time.EndDate)
                    .OrderBy(time => time.StartsAt)
                    .ToArray();
                if (times.Length == 0)
                {
                    continue;
                }

                var isAllDay = times.All(time => time.WholeDay);
                var startsAt = times.Min(time => time.StartsAt);
                var endsAt = times.Max(time => time.EndsAt);

                var mappingKey = LessonKeys.CreateMappingKey(account.Id,
                    $"event:{schoolEvent.Id}");
                var hash = LessonKeys.Hash(
                    schoolEvent.Title,
                    schoolEvent.Description,
                    schoolEvent.Location,
                    startsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    endsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    settings.CalendarId,
                    isAllDay ? "school-event-allday" : "school-event-timed");
                var notes = string.Join(Environment.NewLine,
                    new[]
                    {
                        schoolEvent.Description,
                        schoolEvent.Note,
                        schoolEvent.Location is null ? null : "Location: " + schoolEvent.Location,
                        $"BakaSyncId: {mappingKey}"
                    }.Where(line => !string.IsNullOrWhiteSpace(line)));

                extraEvents.Add((mappingKey, hash, new CalendarEvent
                {
                    MappingKey = mappingKey,
                    Title = schoolEvent.Title,
                    StartsAt = startsAt,
                    EndsAt = endsAt,
                    Location = schoolEvent.Location,
                    Notes = notes,
                    CalendarId = settings.CalendarId,
                    IsAllDay = isAllDay
                }));
            }
        }

        if (settings.ShowClassAbsenceInCalendar)
        {
            extraEvents.AddRange(from absence in absences ?? []
                where absence is not { Coverage: AbsenceCoverage.FullDay, StartsAt: null }
                let mappingKey =
                    LessonKeys.CreateMappingKey(account.Id, $"absence:{absence.Date:yyyyMMdd}:{absence.Coverage}")
                let startsAt = absence.StartsAt ?? absence.Date.ToDateTime(new TimeOnly(0, 0), DateTimeKind.Utc)
                let endsAt = absence.EndsAt ?? absence.Date.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Utc)
                let title = absence.Coverage == AbsenceCoverage.FullDay
                    ? "NO LEARNING · Class absence"
                    : "PARTIAL ABSENCE · Class absence"
                let hash = LessonKeys.Hash(title, absence.Description,
                    startsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    endsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), settings.CalendarId,
                    absence.Coverage.ToString())
                select (mappingKey, hash, new CalendarEvent
                {
                    MappingKey = mappingKey,
                    Title = title,
                    StartsAt = startsAt,
                    EndsAt = endsAt,
                    Notes = $"{absence.Description}{Environment.NewLine}BakaSyncId: {mappingKey}",
                    CalendarId = settings.CalendarId,
                    IsCanceled = true
                }));
        }

        foreach (var extra in extraEvents)
        {
            wantedKeys.Add(extra.MappingKey);
        }

        var added = 0;
        var updated = 0;
        var removed = 0;
        var skipped = 0;
        var failures = 0;

        foreach (var lesson in managedLessons)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var mappingKey = LessonKeys.CreateMappingKey(account.Id, lesson.LessonKey);
            var contentHash = ContentHash(lesson, settings);
            mappings.TryGetValue(mappingKey, out var existing);
            var sameCalendar = existing is null
                               || string.Equals(existing.CalendarId, settings.CalendarId, StringComparison.Ordinal);

            if (existing is not null && sameCalendar && existing.ContentHash == contentHash)
            {
                skipped++;
                continue;
            }

            try
            {
                if (existing is not null && !sameCalendar)
                {
                    await _calendar.DeleteEventAsync(existing.EventId, cancellationToken);
                }

                var calendarEvent = BuildEvent(lesson, mappingKey, settings);
                var write = await _calendar.UpsertEventAsync(
                    calendarEvent,
                    sameCalendar ? existing?.EventId : null,
                    cancellationToken);

                await _mappings.SaveAsync(
                    new CalendarMapping
                    {
                        AccountId = account.Id,
                        MappingKey = mappingKey,
                        EventId = write.EventId,
                        CalendarId = write.CalendarId ?? settings.CalendarId,
                        ContentHash = contentHash,
                        UpdatedAtUtc = _time.GetUtcNow()
                    },
                    cancellationToken);

                if (existing is null)
                {
                    added++;
                }
                else
                {
                    updated++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures++;
                _log.LogWarning(ex, "Failed to write calendar event for lesson {LessonKey}", lesson.LessonKey);
            }
        }

        foreach (var (mappingKey, contentHash, calendarEvent) in extraEvents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            mappings.TryGetValue(mappingKey, out var existing);
            var sameCalendar = existing is null
                               || string.Equals(existing.CalendarId, settings.CalendarId, StringComparison.Ordinal);

            if (existing is not null && sameCalendar && existing.ContentHash == contentHash)
            {
                skipped++;
                continue;
            }

            try
            {
                if (existing is not null && !sameCalendar)
                {
                    await _calendar.DeleteEventAsync(existing.EventId, cancellationToken);
                }

                var write = await _calendar.UpsertEventAsync(
                    calendarEvent,
                    sameCalendar ? existing?.EventId : null,
                    cancellationToken);

                await _mappings.SaveAsync(new CalendarMapping
                {
                    AccountId = account.Id,
                    MappingKey = mappingKey,
                    EventId = write.EventId,
                    CalendarId = write.CalendarId ?? settings.CalendarId,
                    ContentHash = contentHash,
                    UpdatedAtUtc = _time.GetUtcNow()
                }, cancellationToken);

                if (existing is null)
                {
                    added++;
                }
                else
                {
                    updated++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures++;
                _log.LogWarning(ex, "Failed to write extra calendar event {MappingKey}", mappingKey);
            }
        }

        foreach (var mapping in mappings.Values.Where(m => !wantedKeys.Contains(m.MappingKey)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _calendar.DeleteEventAsync(mapping.EventId, cancellationToken);
                await _mappings.DeleteAsync(account.Id, mapping.MappingKey, cancellationToken);
                removed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures++;
                _log.LogWarning(ex, "Failed to remove calendar event {EventId}", mapping.EventId);
            }
        }

        return new CalendarReconcileResult
        {
            Added = added,
            Updated = updated,
            Removed = removed,
            Skipped = skipped,
            Message = failures == 0 ? null : $"{failures} calendar operation(s) failed."
        };
    }

    public static string ContentHash(Lesson lesson, AppSettings settings) => LessonKeys.Hash(
        lesson.Subject,
        lesson.SubjectAbbrev,
        lesson.Teacher,
        lesson.Room,
        lesson.RoomAbbrev,
        lesson.Group,
        lesson.Theme,
        lesson.ChangeType.ToString(),
        lesson.ChangeDescription,
        lesson.StartsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        lesson.EndsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        lesson.IsCanceled ? "canceled" : "active",
        settings.CalendarId,
        settings.IncludeCanceledInCalendar ? "include" : "exclude");

    private static CalendarEvent BuildEvent(Lesson lesson, string mappingKey, AppSettings settings)
    {
        var subject = lesson.DisplaySubject;
        var title = lesson.IsCanceled ? $"CANCELLED · {subject}" : subject;
        if (!string.IsNullOrWhiteSpace(lesson.RoomAbbrev))
        {
            title = $"{title} · {lesson.RoomAbbrev}";
        }

        var notes = string.Join(
            Environment.NewLine,
            new[]
            {
                lesson.Subject,
                string.IsNullOrWhiteSpace(lesson.Teacher) ? null : $"Teacher: {lesson.Teacher}",
                string.IsNullOrWhiteSpace(lesson.Room) ? null : $"Room: {lesson.Room}",
                string.IsNullOrWhiteSpace(lesson.Group) ? null : $"Group: {lesson.Group}",
                string.IsNullOrWhiteSpace(lesson.ChangeDescription) ? null : $"Change: {lesson.ChangeDescription}",
                string.IsNullOrWhiteSpace(lesson.Theme) ? null : $"Topic: {lesson.Theme}",
                $"BakaSyncId: {mappingKey}"
            }.Where(line => !string.IsNullOrWhiteSpace(line)));

        return new CalendarEvent
        {
            MappingKey = mappingKey,
            Title = title,
            StartsAt = lesson.StartsAt,
            EndsAt = lesson.EndsAt,
            Location = lesson.Room,
            Notes = notes,
            CalendarId = settings.CalendarId,
            IsCanceled = lesson.IsCanceled
        };
    }
}
