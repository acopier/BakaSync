using BakaSync.Core.App;

namespace BakaSync.MacOS;

/// <summary>
/// Owns the normal AppKit window. Closing the window only hides it; the app
/// keeps running in the menu bar until the user chooses Quit.
/// </summary>
public sealed class MainWindowController : IDisposable
{
    private readonly NSWindow _window;

    public MainWindowController(AppSession session)
    {
        Root = new RootViewController(session);
        _window = new NSWindow(
            new CGRect(0, 0, 1080, 740),
            NSWindowStyle.Titled
            | NSWindowStyle.Closable
            | NSWindowStyle.Miniaturizable
            | NSWindowStyle.Resizable,
            NSBackingStore.Buffered,
            deferCreation: false)
        {
            Title = "BakaSync",
            ContentViewController = Root,
            ContentMinSize = new CGSize(1080, 740),
            DangerousReleasedWhenClosed = false
        };

        var windowDelegate = new WindowDelegate();
        _window.Delegate = windowDelegate;
        _window.SetContentSize(new CGSize(1080, 740));
        _window.Center();
    }

    public RootViewController Root { get; }

    public void Show()
    {
        if (_window.IsMiniaturized)
        {
            _window.Deminiaturize(null);
        }

        _window.OrderFrontRegardless();
        _window.MakeKeyWindow();
        NSApplication.SharedApplication.Activate();
    }

    public void Hide() => _window.OrderOut(null);

    public void Navigate(MainSection section) => Root.ShowSection(section);

    public void Dispose()
    {
        Root.Dispose();
        _window.Close();
        _window.Dispose();
    }

    private sealed class WindowDelegate : NSWindowDelegate
    {
        public override bool WindowShouldClose(NSObject sender)
        {
            if (sender is NSWindow window)
            {
                // Closing the main window hides it; the menu-bar item remains
                // available to show the same window again.
                window.OrderOut(null);
            }

            return false;
        }
    }
}
