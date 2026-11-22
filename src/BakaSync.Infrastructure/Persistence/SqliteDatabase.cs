using System.Globalization;
using Microsoft.Data.Sqlite;

namespace BakaSync.Infrastructure.Persistence;

/// <summary>
/// Owns the SQLite connection string and creates/migrates the schema.
/// </summary>
public sealed class SqliteDatabase
{
    private readonly string _connectionString;

    public SqliteDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        }.ToString();
    }

    public string DatabasePath { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        command.ExecuteNonQuery();

        return connection;
    }

    public void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema.Sql;
        command.ExecuteNonQuery();
    }
}

internal static class Schema
{
    public const string Sql = """
                              CREATE TABLE IF NOT EXISTS accounts (
                                  id TEXT NOT NULL PRIMARY KEY,
                                  school_base_url TEXT NOT NULL,
                                  user_id TEXT NOT NULL,
                                  display_name TEXT NULL,
                                  class_name TEXT NULL,
                                  school_name TEXT NULL,
                                  created_at_utc TEXT NOT NULL,
                                  is_active INTEGER NOT NULL DEFAULT 0
                              );

                              CREATE UNIQUE INDEX IF NOT EXISTS ix_accounts_active
                                  ON accounts (is_active)
                                  WHERE is_active = 1;

                              CREATE TABLE IF NOT EXISTS lessons (
                                  account_id TEXT NOT NULL,
                                  lesson_key TEXT NOT NULL,
                                  date TEXT NOT NULL,
                                  hour_id INTEGER NOT NULL,
                                  period_number INTEGER NOT NULL,
                                  starts_at TEXT NOT NULL,
                                  ends_at TEXT NOT NULL,
                                  subject TEXT NULL,
                                  subject_abbrev TEXT NULL,
                                  teacher TEXT NULL,
                                  teacher_abbrev TEXT NULL,
                                  room TEXT NULL,
                                  room_abbrev TEXT NULL,
                                  "group" TEXT NULL,
                                  theme TEXT NULL,
                                  change_type INTEGER NOT NULL,
                                  change_description TEXT NULL,
                                  revision_hash TEXT NOT NULL,
                                  last_seen_at_utc TEXT NOT NULL,
                                  PRIMARY KEY (account_id, lesson_key)
                              );

                              CREATE INDEX IF NOT EXISTS ix_lessons_account_date
                                  ON lessons (account_id, date);

                              CREATE TABLE IF NOT EXISTS school_events (
                                  account_id TEXT NOT NULL,
                                  event_id TEXT NOT NULL,
                                  first_date TEXT NOT NULL,
                                  last_date TEXT NOT NULL,
                                  payload_json TEXT NOT NULL,
                                  revision_hash TEXT NOT NULL,
                                  last_seen_at_utc TEXT NOT NULL,
                                  PRIMARY KEY (account_id, event_id)
                              );

                              CREATE INDEX IF NOT EXISTS ix_school_events_account_dates
                                  ON school_events (account_id, first_date, last_date);

                              CREATE TABLE IF NOT EXISTS calendar_mappings (
                                  account_id TEXT NOT NULL,
                                  mapping_key TEXT NOT NULL,
                                  event_id TEXT NOT NULL,
                                  calendar_id TEXT NULL,
                                  content_hash TEXT NOT NULL,
                                  updated_at_utc TEXT NOT NULL,
                                  PRIMARY KEY (account_id, mapping_key)
                              );

                              CREATE TABLE IF NOT EXISTS sync_runs (
                                  id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                                  account_id TEXT NOT NULL,
                                  trigger INTEGER NOT NULL,
                                  outcome INTEGER NOT NULL,
                                  message TEXT NULL,
                                  lessons_added INTEGER NOT NULL DEFAULT 0,
                                  lessons_updated INTEGER NOT NULL DEFAULT 0,
                                  lessons_removed INTEGER NOT NULL DEFAULT 0,
                                  calendar_added INTEGER NOT NULL DEFAULT 0,
                                  calendar_updated INTEGER NOT NULL DEFAULT 0,
                                  calendar_removed INTEGER NOT NULL DEFAULT 0,
                                  started_at_utc TEXT NOT NULL,
                                  completed_at_utc TEXT NOT NULL,
                                  duration_ms INTEGER NOT NULL
                              );

                              CREATE INDEX IF NOT EXISTS ix_sync_runs_account
                                  ON sync_runs (account_id, id DESC);

                              CREATE TABLE IF NOT EXISTS settings (
                                  key TEXT NOT NULL PRIMARY KEY,
                                  value TEXT NOT NULL
                              );

                              PRAGMA user_version = 2;
                              """;
}

internal static class SqliteValue
{
    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O");

    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

internal static class SqliteCommandExtensions
{
    public static SqliteCommand Command(this SqliteConnection connection, string sql,
        SqliteTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    public static SqliteCommand With(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
