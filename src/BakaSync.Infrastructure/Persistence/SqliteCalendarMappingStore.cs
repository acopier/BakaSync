using System.Globalization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;

namespace BakaSync.Infrastructure.Persistence;

public sealed class SqliteCalendarMappingStore : ICalendarMappingStore
{
    private readonly SqliteDatabase _database;

    public SqliteCalendarMappingStore(SqliteDatabase database) => _database = database;

    public async Task<IReadOnlyList<CalendarMapping>> GetForAccountAsync(
        string accountId,
        CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
            """
            SELECT account_id, mapping_key, event_id, calendar_id, content_hash, updated_at_utc
            FROM calendar_mappings
            WHERE account_id = $account;
            """).With("$account", accountId);

        var mappings = new List<CalendarMapping>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            mappings.Add(new CalendarMapping
            {
                AccountId = reader.GetString(0),
                MappingKey = reader.GetString(1),
                EventId = reader.GetString(2),
                CalendarId = reader.IsDBNull(3) ? null : reader.GetString(3),
                ContentHash = reader.GetString(4),
                UpdatedAtUtc = DateTimeOffset.Parse(
                    reader.GetString(5),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind)
            });
        }

        return mappings;
    }

    public async Task SaveAsync(CalendarMapping mapping, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                """
                INSERT INTO calendar_mappings
                    (account_id, mapping_key, event_id, calendar_id, content_hash, updated_at_utc)
                VALUES
                    ($account, $key, $eventId, $calendarId, $hash, $updated)
                ON CONFLICT(account_id, mapping_key) DO UPDATE SET
                    event_id = excluded.event_id,
                    calendar_id = excluded.calendar_id,
                    content_hash = excluded.content_hash,
                    updated_at_utc = excluded.updated_at_utc;
                """)
            .With("$account", mapping.AccountId)
            .With("$key", mapping.MappingKey)
            .With("$eventId", mapping.EventId)
            .With("$calendarId", SqliteValue.Text(mapping.CalendarId))
            .With("$hash", mapping.ContentHash)
            .With("$updated", SqliteValue.Timestamp(mapping.UpdatedAtUtc));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(string accountId, string mappingKey, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                "DELETE FROM calendar_mappings WHERE account_id = $account AND mapping_key = $key;")
            .With("$account", accountId)
            .With("$key", mappingKey);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteForAccountAsync(string accountId, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
                "DELETE FROM calendar_mappings WHERE account_id = $account;")
            .With("$account", accountId);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
