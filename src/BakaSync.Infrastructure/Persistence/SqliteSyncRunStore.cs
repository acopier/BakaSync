using System.Globalization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;

namespace BakaSync.Infrastructure.Persistence;

public sealed class SqliteSyncRunStore : ISyncRunStore
{
    private readonly SqliteDatabase _database;

    public SqliteSyncRunStore(SqliteDatabase database) => _database = database;

    public async Task RecordAsync(SyncRun run, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                """
                INSERT INTO sync_runs
                    (account_id, trigger, outcome, message,
                     lessons_added, lessons_updated, lessons_removed,
                     calendar_added, calendar_updated, calendar_removed,
                     started_at_utc, completed_at_utc, duration_ms)
                VALUES
                    ($account, $trigger, $outcome, $message,
                     $lessonsAdded, $lessonsUpdated, $lessonsRemoved,
                     $calendarAdded, $calendarUpdated, $calendarRemoved,
                     $started, $completed, $duration);
                """)
            .With("$account", run.AccountId)
            .With("$trigger", (int)run.Trigger)
            .With("$outcome", (int)run.Outcome)
            .With("$message", SqliteValue.Text(run.Message))
            .With("$lessonsAdded", run.LessonsAdded)
            .With("$lessonsUpdated", run.LessonsUpdated)
            .With("$lessonsRemoved", run.LessonsRemoved)
            .With("$calendarAdded", run.CalendarAdded)
            .With("$calendarUpdated", run.CalendarUpdated)
            .With("$calendarRemoved", run.CalendarRemoved)
            .With("$started", SqliteValue.Timestamp(run.StartedAtUtc))
            .With("$completed", SqliteValue.Timestamp(run.CompletedAtUtc))
            .With("$duration", run.DurationMs);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SyncRun>> GetRecentAsync(
        string accountId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                """
                SELECT account_id, trigger, outcome, message,
                       lessons_added, lessons_updated, lessons_removed,
                       calendar_added, calendar_updated, calendar_removed,
                       started_at_utc, completed_at_utc, duration_ms
                FROM sync_runs
                WHERE account_id = $account
                ORDER BY id DESC
                LIMIT $limit;
                """)
            .With("$account", accountId)
            .With("$limit", Math.Clamp(limit, 1, 200));

        var runs = new List<SyncRun>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            runs.Add(new SyncRun
            {
                AccountId = reader.GetString(0),
                Trigger = (SyncTrigger)reader.GetInt32(1),
                Outcome = (SyncOutcome)reader.GetInt32(2),
                Message = reader.IsDBNull(3) ? null : reader.GetString(3),
                LessonsAdded = reader.GetInt32(4),
                LessonsUpdated = reader.GetInt32(5),
                LessonsRemoved = reader.GetInt32(6),
                CalendarAdded = reader.GetInt32(7),
                CalendarUpdated = reader.GetInt32(8),
                CalendarRemoved = reader.GetInt32(9),
                StartedAtUtc = DateTimeOffset.Parse(
                    reader.GetString(10), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind),
                CompletedAtUtc = DateTimeOffset.Parse(
                    reader.GetString(11), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind),
                DurationMs = reader.GetInt64(12)
            });
        }

        return runs;
    }
}
