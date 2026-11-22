using System.Globalization;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using Microsoft.Data.Sqlite;

namespace BakaSync.Infrastructure.Persistence;

public sealed class SqliteAccountStore : IAccountStore
{
    private readonly SqliteDatabase _database;

    public SqliteAccountStore(SqliteDatabase database) => _database = database;

    public async Task<Account?> GetAsync(string accountId, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
            """
            SELECT id, school_base_url, user_id, display_name, class_name, school_name, created_at_utc
            FROM accounts
            WHERE id = $id
            LIMIT 1;
            """).With("$id", accountId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public async Task<Account?> GetActiveAsync(CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
            """
            SELECT id, school_base_url, user_id, display_name, class_name, school_name, created_at_utc
            FROM accounts
            WHERE is_active = 1
            LIMIT 1;
            """);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public async Task SaveAsync(Account account, bool makeActive, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (makeActive)
        {
            await using var deactivate = connection.Command(
                "UPDATE accounts SET is_active = 0 WHERE is_active = 1;",
                (SqliteTransaction)transaction);
            await deactivate.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = connection.Command(
            """
            INSERT INTO accounts
                (id, school_base_url, user_id, display_name, class_name, school_name, created_at_utc, is_active)
            VALUES
                ($id, $school, $user, $name, $class, $schoolName, $created, $active)
            ON CONFLICT(id) DO UPDATE SET
                school_base_url = excluded.school_base_url,
                user_id = excluded.user_id,
                display_name = excluded.display_name,
                class_name = excluded.class_name,
                school_name = excluded.school_name,
                created_at_utc = excluded.created_at_utc,
                is_active = excluded.is_active;
            """,
            (SqliteTransaction)transaction);

        command
            .With("$id", account.Id)
            .With("$school", account.SchoolBaseUrl.AbsoluteUri)
            .With("$user", account.UserId)
            .With("$name", SqliteValue.Text(account.DisplayName))
            .With("$class", SqliteValue.Text(account.ClassName))
            .With("$schoolName", SqliteValue.Text(account.SchoolName))
            .With("$created", SqliteValue.Timestamp(account.CreatedAtUtc))
            .With("$active", makeActive ? 1 : 0);

        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteAsync(string accountId, CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        foreach (var table in new[] { "lessons", "school_events", "calendar_mappings", "sync_runs", "accounts" })
        {
            var column = table == "accounts" ? "id" : "account_id";
            await using var command = connection.Command(
                $"DELETE FROM {table} WHERE {column} = $id;",
                (SqliteTransaction)transaction).With("$id", accountId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static Account Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        SchoolBaseUrl = new Uri(reader.GetString(1), UriKind.Absolute),
        UserId = reader.GetString(2),
        DisplayName = reader.IsDBNull(3) ? null : reader.GetString(3),
        ClassName = reader.IsDBNull(4) ? null : reader.GetString(4),
        SchoolName = reader.IsDBNull(5) ? null : reader.GetString(5),
        CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind)
    };
}
