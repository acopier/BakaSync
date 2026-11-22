using BakaSync.Core.Abstractions;
using BakaSync.Infrastructure.Api;
using BakaSync.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BakaSync.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Registers the API client and the SQLite-backed stores. The database is
    /// initialized before any repository is used.
    /// </summary>
    public static IServiceCollection AddBakaSyncInfrastructure(
        this IServiceCollection services,
        string databasePath)
    {
        var database = new SqliteDatabase(databasePath);
        database.Initialize();

        services.AddSingleton(database);
        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton<SqliteAccountStore>();
        services.TryAddSingleton<IAccountStore>(sp => sp.GetRequiredService<SqliteAccountStore>());
        services.TryAddSingleton<SqliteLessonRepository>();
        services.TryAddSingleton<ILessonRepository>(sp => sp.GetRequiredService<SqliteLessonRepository>());
        services.TryAddSingleton<SqliteSchoolEventRepository>();
        services.TryAddSingleton<ISchoolEventRepository>(sp => sp.GetRequiredService<SqliteSchoolEventRepository>());
        services.TryAddSingleton<SqliteCalendarMappingStore>();
        services.TryAddSingleton<ICalendarMappingStore>(sp => sp.GetRequiredService<SqliteCalendarMappingStore>());
        services.TryAddSingleton<SqliteSyncRunStore>();
        services.TryAddSingleton<ISyncRunStore>(sp => sp.GetRequiredService<SqliteSyncRunStore>());
        services.TryAddSingleton<SqliteSettingsStore>();
        services.TryAddSingleton<ISettingsStore>(sp => sp.GetRequiredService<SqliteSettingsStore>());

        services.AddHttpClient<IBakalariClient, BakalariApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BakaSync/1.0 (macOS)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        });

        return services;
    }
}
