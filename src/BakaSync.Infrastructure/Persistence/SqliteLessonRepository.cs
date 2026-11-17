using System.Globalization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Microsoft.Data.Sqlite;

namespace BakaSync.Infrastructure.Persistence;

public sealed class SqliteLessonRepository : ILessonRepository
{
    private readonly SqliteDatabase _database;

    public SqliteLessonRepository(SqliteDatabase database) => _database = database;

    public async Task<IReadOnlyList<Lesson>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                """
                SELECT account_id, lesson_key, date, hour_id, period_number, starts_at, ends_at,
                       subject, subject_abbrev, teacher, teacher_abbrev, room, room_abbrev,
                       "group", theme, change_type, change_description, revision_hash, last_seen_at_utc
                FROM lessons
                WHERE account_id = $account AND date >= $from AND date <= $to
                ORDER BY date, period_number, starts_at;
                """)
            .With("$account", accountId)
            .With("$from", SqliteValue.Date(from))
            .With("$to", SqliteValue.Date(to));

        var lessons = new List<Lesson>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lessons.Add(Read(reader));
        }

        return lessons;
    }

    public async Task<SyncDiff> ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<Lesson> lessons,
        CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        var existing = new Dictionary<string, string>(StringComparer.Ordinal);
        await using (var select = connection.Command(
                             """
                             SELECT lesson_key, revision_hash
                             FROM lessons
                             WHERE account_id = $account AND date >= $from AND date <= $to;
                             """,
                             transaction)
                         .With("$account", accountId)
                         .With("$from", SqliteValue.Date(from))
                         .With("$to", SqliteValue.Date(to)))
        {
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existing[reader.GetString(0)] = reader.GetString(1);
            }
        }

        var added = 0;
        var updated = 0;
        var unchanged = 0;
        var currentKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var lesson in lessons)
        {
            currentKeys.Add(lesson.LessonKey);
            if (!existing.TryGetValue(lesson.LessonKey, out var hash))
            {
                added++;
            }
            else if (!string.Equals(hash, lesson.RevisionHash, StringComparison.Ordinal))
            {
                updated++;
            }
            else
            {
                unchanged++;
            }
        }

        var removed = existing.Keys.Count(key => !currentKeys.Contains(key));

        await using (var delete = connection.Command(
                             "DELETE FROM lessons WHERE account_id = $account AND date >= $from AND date <= $to;",
                             transaction)
                         .With("$account", accountId)
                         .With("$from", SqliteValue.Date(from))
                         .With("$to", SqliteValue.Date(to)))
        {
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insert = connection.Command(
                         """
                         INSERT INTO lessons
                             (account_id, lesson_key, date, hour_id, period_number, starts_at, ends_at,
                              subject, subject_abbrev, teacher, teacher_abbrev, room, room_abbrev,
                              "group", theme, change_type, change_description, revision_hash, last_seen_at_utc)
                         VALUES
                             ($account, $key, $date, $hourId, $period, $starts, $ends,
                              $subject, $subjectAbbrev, $teacher, $teacherAbbrev, $room, $roomAbbrev,
                              $group, $theme, $changeType, $changeDescription, $hash, $lastSeen);
                         """,
                         transaction))
        {
            insert.Parameters.Add("$account", SqliteType.Text).Value = accountId;
            insert.Parameters.Add("$key", SqliteType.Text);
            insert.Parameters.Add("$date", SqliteType.Text);
            insert.Parameters.Add("$hourId", SqliteType.Integer);
            insert.Parameters.Add("$period", SqliteType.Integer);
            insert.Parameters.Add("$starts", SqliteType.Text);
            insert.Parameters.Add("$ends", SqliteType.Text);
            insert.Parameters.Add("$subject", SqliteType.Text);
            insert.Parameters.Add("$subjectAbbrev", SqliteType.Text);
            insert.Parameters.Add("$teacher", SqliteType.Text);
            insert.Parameters.Add("$teacherAbbrev", SqliteType.Text);
            insert.Parameters.Add("$room", SqliteType.Text);
            insert.Parameters.Add("$roomAbbrev", SqliteType.Text);
            insert.Parameters.Add("$group", SqliteType.Text);
            insert.Parameters.Add("$theme", SqliteType.Text);
            insert.Parameters.Add("$changeType", SqliteType.Integer);
            insert.Parameters.Add("$changeDescription", SqliteType.Text);
            insert.Parameters.Add("$hash", SqliteType.Text);
            insert.Parameters.Add("$lastSeen", SqliteType.Text);

            foreach (var lesson in lessons)
            {
                var parameters = insert.Parameters;
                parameters["$key"].Value = lesson.LessonKey;
                parameters["$date"].Value = SqliteValue.Date(lesson.Date);
                parameters["$hourId"].Value = lesson.HourId;
                parameters["$period"].Value = lesson.PeriodNumber;
                parameters["$starts"].Value = SqliteValue.Timestamp(lesson.StartsAt);
                parameters["$ends"].Value = SqliteValue.Timestamp(lesson.EndsAt);
                parameters["$subject"].Value = SqliteValue.Text(lesson.Subject) ?? (object)DBNull.Value;
                parameters["$subjectAbbrev"].Value = SqliteValue.Text(lesson.SubjectAbbrev) ?? (object)DBNull.Value;
                parameters["$teacher"].Value = SqliteValue.Text(lesson.Teacher) ?? (object)DBNull.Value;
                parameters["$teacherAbbrev"].Value = SqliteValue.Text(lesson.TeacherAbbrev) ?? (object)DBNull.Value;
                parameters["$room"].Value = SqliteValue.Text(lesson.Room) ?? (object)DBNull.Value;
                parameters["$roomAbbrev"].Value = SqliteValue.Text(lesson.RoomAbbrev) ?? (object)DBNull.Value;
                parameters["$group"].Value = SqliteValue.Text(lesson.Group) ?? (object)DBNull.Value;
                parameters["$theme"].Value = SqliteValue.Text(lesson.Theme) ?? (object)DBNull.Value;
                parameters["$changeType"].Value = (int)lesson.ChangeType;
                parameters["$changeDescription"].Value =
                    SqliteValue.Text(lesson.ChangeDescription) ?? (object)DBNull.Value;
                parameters["$hash"].Value = lesson.RevisionHash;
                parameters["$lastSeen"].Value = SqliteValue.Timestamp(lesson.LastSeenAtUtc);

                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);

        return new SyncDiff
        {
            Added = added,
            Updated = updated,
            Removed = removed,
            Unchanged = unchanged
        };
    }

    private static Lesson Read(SqliteDataReader reader) => new()
    {
        AccountId = reader.GetString(0),
        LessonKey = reader.GetString(1),
        Date = DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd",
            CultureInfo.InvariantCulture),
        HourId = reader.GetInt32(3),
        PeriodNumber = reader.GetInt32(4),
        StartsAt = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind),
        EndsAt = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind),
        Subject = reader.IsDBNull(7) ? null : reader.GetString(7),
        SubjectAbbrev = reader.IsDBNull(8) ? null : reader.GetString(8),
        Teacher = reader.IsDBNull(9) ? null : reader.GetString(9),
        TeacherAbbrev = reader.IsDBNull(10) ? null : reader.GetString(10),
        Room = reader.IsDBNull(11) ? null : reader.GetString(11),
        RoomAbbrev = reader.IsDBNull(12) ? null : reader.GetString(12),
        Group = reader.IsDBNull(13) ? null : reader.GetString(13),
        Theme = reader.IsDBNull(14) ? null : reader.GetString(14),
        ChangeType = (LessonChangeType)reader.GetInt32(15),
        ChangeDescription = reader.IsDBNull(16) ? null : reader.GetString(16),
        RevisionHash = reader.GetString(17),
        LastSeenAtUtc =
            DateTimeOffset.Parse(reader.GetString(18), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind)
    };
}
