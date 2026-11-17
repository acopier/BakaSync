using BakaSync.Core.App;
using BakaSync.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BakaSync.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the portable domain, synchronization engine and application
    /// facade. Platform hosts add their own adapters.
    /// </summary>
    public static IServiceCollection AddBakaSyncCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LessonNormalizer>();
        services.TryAddSingleton<CalendarReconciler>();
        services.TryAddSingleton<TimetableSyncService>();
        services.TryAddSingleton<AppSession>();
        return services;
    }
}
