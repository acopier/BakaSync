using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Microsoft.Data.Sqlite;

namespace BakaSync.Infrastructure.Persistence;

/// <summary>
/// Caches "My Events" payloads per account. The complete event document is kept
/// as JSON because events are only queried by date range in the UI; the indexed
/// first/last dates keep those range queries cheap.
/// </summary>
public sealed class SqliteSchoolEventRepository : ISchoolEventRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SqliteDatabase _database;

    public SqliteSchoolEventRepository(SqliteDatabase database) => _database = database;

    public async Task<IReadOnlyList<SchoolEvent>> GetRangeAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                """
                SELECT payload_json
                FROM school_events
                WHERE account_id = $account
                  AND last_date >= $from
                  AND first_date <= $to
                ORDER BY first_date, event_id;
                """)
            .With("$account", accountId)
            .With("$from", SqliteValue.Date(from))
            .With("$to", SqliteValue.Date(to));

        var events = new List<SchoolEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            try
            {
                var schoolEvent = JsonSerializer.Deserialize<SchoolEvent>(reader.GetString(0), JsonOptions);
                if (schoolEvent is not null)
                {
                    events.Add(schoolEvent);
                }
            }
            catch (JsonException)
            {
                // Ignore a corrupt cache row; the next sync replaces the range.
            }
        }

        return events;
    }

    public async Task ApplySnapshotAsync(
        string accountId,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<SchoolEvent> events,
        DateTimeOffset retrievedAtUtc,
        CancellationToken cancellationToken)
    {
        var current = new Dictionary<string, SchoolEvent>(StringComparer.Ordinal);
        foreach (var schoolEvent in events)
        {
            if (!string.IsNullOrWhiteSpace(schoolEvent.Id)
                && schoolEvent.Times.Count > 0
                && schoolEvent.Overlaps(from, to))
            {
                current[schoolEvent.Id] = schoolEvent;
            }
        }

        await using var connection = _database.Open();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var delete = connection.Command(
                             """
                             DELETE FROM school_events
                             WHERE account_id = $account
                               AND last_date >= $from
                               AND first_date <= $to;
                             """,
                             transaction)
                         .With("$account", accountId)
                         .With("$from", SqliteValue.Date(from))
                         .With("$to", SqliteValue.Date(to)))
        {
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insert = connection.Command(
                             """
                             INSERT INTO school_events
                                 (account_id, event_id, first_date, last_date, payload_json,
                                  revision_hash, last_seen_at_utc)
                             VALUES
                                 ($account, $event, $first, $last, $payload, $hash, $seen)
                             ON CONFLICT(account_id, event_id) DO UPDATE SET
                                 first_date = excluded.first_date,
                                 last_date = excluded.last_date,
                                 payload_json = excluded.payload_json,
                                 revision_hash = excluded.revision_hash,
                                 last_seen_at_utc = excluded.last_seen_at_utc;
                             """,
                             transaction))
        {
            insert.Parameters.Add("$account", SqliteType.Text).Value = accountId;
            insert.Parameters.Add("$event", SqliteType.Text);
            insert.Parameters.Add("$first", SqliteType.Text);
            insert.Parameters.Add("$last", SqliteType.Text);
            insert.Parameters.Add("$payload", SqliteType.Text);
            insert.Parameters.Add("$hash", SqliteType.Text);
            insert.Parameters.Add("$seen", SqliteType.Text);

            foreach (var schoolEvent in current.Values)
            {
                var payload = JsonSerializer.Serialize(schoolEvent, JsonOptions);
                var parameters = insert.Parameters;
                var times = schoolEvent.Times;
                if (times.Count == 0)
                {
                    continue;
                }

                parameters["$event"].Value = schoolEvent.Id;
                parameters["$first"].Value = SqliteValue.Date(times.Min(time => time.StartDate));
                parameters["$last"].Value = SqliteValue.Date(times.Max(time => time.EndDate));
                parameters["$payload"].Value = payload;
                parameters["$hash"].Value = Hash(payload);
                parameters["$seen"].Value = SqliteValue.Timestamp(retrievedAtUtc);

                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static string Hash(string payload)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
    }
}
