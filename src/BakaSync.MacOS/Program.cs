using AppKit;
using BakaSync.MacOS.Platform;

namespace BakaSync.MacOS;

public static class Program
{
    public static void Main(string[] args)
    {
        // Every continuation that starts on the AppKit thread must come back to
        // it, otherwise UI updates from awaited work would touch AppKit from a
        // thread-pool thread.
        SynchronizationContext.SetSynchronizationContext(new MacMainThreadSynchronizationContext());

#if DEBUG
        NSApplication.CheckForIllegalCrossThreadCalls = true;
#endif

        var application = NSApplication.SharedApplication;

        // NSApplication's delegate property is not a strong reference; keep a
        // managed root for as long as the event loop is running.
        var appDelegate = new AppDelegate();
        application.Delegate = appDelegate;
        application.Run();
        GC.KeepAlive(appDelegate);
    }
}
