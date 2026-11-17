using Foundation;

namespace BakaSync.MacOS.Platform;

/// <summary>
/// Resolves the app's writable locations through Foundation so sandboxed builds
/// use their container and unsandboxed builds use the normal user library.
/// </summary>
public static class AppPaths
{
    public static string SupportDirectory
        => Path.Combine(SearchPath(NSSearchPathDirectory.ApplicationSupportDirectory), "BakaSync");

    public static string LogDirectory
        => Path.Combine(SearchPath(NSSearchPathDirectory.LibraryDirectory), "Logs", "BakaSync");

    public static string DatabasePath => Path.Combine(SupportDirectory, "bakasync.db");

    public static string LogPath => Path.Combine(LogDirectory, "bakasync.log");

    private static string SearchPath(NSSearchPathDirectory directory)
    {
        var urls = NSFileManager.DefaultManager.GetUrls(directory, NSSearchPathDomain.User);
        var path = urls.Length > 0 ? urls[0].Path : null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Environment.GetEnvironmentVariable("HOME") ?? ".";
        }

        return directory == NSSearchPathDirectory.LibraryDirectory
            ? Path.Combine(home, "Library")
            : Path.Combine(home, "Library", "Application Support");
    }
}
