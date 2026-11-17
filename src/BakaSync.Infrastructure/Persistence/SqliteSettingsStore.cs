using System.Text.Json;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;

namespace BakaSync.Infrastructure.Persistence;

public sealed class SqliteSettingsStore : ISettingsStore
{
    private const string SettingsKey = "app";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SqliteDatabase _database;

    public SqliteSettingsStore(SqliteDatabase database) => _database = database;

    public async Task<AppSettings> GetAsync(CancellationToken cancellationToken)
    {
        await using var connection = _database.Open();
        await using var command = connection.Command(
            "SELECT value FROM settings WHERE key = $key;")
            .With("$key", SettingsKey);

        var json = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AppSettings();
        }

        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings()).Normalize();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(settings.Normalize(), JsonOptions);

        await using var connection = _database.Open();
        await using var command = connection.Command(
            """
            INSERT INTO settings (key, value)
            VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """)
            .With("$key", SettingsKey)
            .With("$value", json);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
