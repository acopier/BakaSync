using AppKit;
using BakaSync.MacOS.Views;
using Foundation;
using ObjCRuntime;

namespace BakaSync.MacOS;

public sealed class AppDelegate : NSApplicationDelegate
{
    private AppHost? _host;

    public override void DidFinishLaunching(NSNotification notification)
    {
        NSApplication.SharedApplication.MainMenu = BuildMainMenu();
        _ = StartAsync();
    }

    public override void DidBecomeActive(NSNotification notification)
    {
        _host?.RefreshOnActivation();
    }

    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => false;

    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        _host?.ShowMainWindow();
        return true;
    }

    public override void WillTerminate(NSNotification notification)
    {
        var host = _host;
        _host = null;
        host?.Dispose();
    }

    private async Task StartAsync()
    {
        try
        {
            _host = AppHost.Create();
            await _host.StartAsync();
        }
        catch (Exception ex)
        {
            _host?.LogFatal(ex);
            UiAlerts.Error("BakaSync could not start", ex.Message);
            NSApplication.SharedApplication.Terminate(null);
        }
    }

    private static NSMenu BuildMainMenu()
    {
        var mainMenu = new NSMenu();
        var applicationItem = new NSMenuItem("BakaSync");
        var applicationMenu = new NSMenu();
        applicationItem.Submenu = applicationMenu;
        mainMenu.AddItem(applicationItem);

        applicationMenu.AddItem(new NSMenuItem(
            "About BakaSync",
            (_, _) => UiAlerts.Info(
                "BakaSync",
                "Bakaláři timetable synchronization for macOS.\n\n" +
                "Lessons are cached locally and managed calendar events carry a BakaSync marker.")));

        applicationMenu.AddItem(new NSMenuItem(
            "Hide BakaSync",
            (_, _) => NSApplication.SharedApplication.Hide(null))
        {
            KeyEquivalent = "h"
        });

        applicationMenu.AddItem(NSMenuItem.SeparatorItem);

        applicationMenu.AddItem(new NSMenuItem(
            "Quit BakaSync",
            (_, _) => NSApplication.SharedApplication.Terminate(null))
        {
            KeyEquivalent = "q",
            KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask
        });

        // A standard Edit menu is required for the familiar text-editing key
        // equivalents to reach the field editors used by the login and settings
        // views.
        var editItem = new NSMenuItem("Edit");
        var editMenu = new NSMenu("Edit");
        editItem.Submenu = editMenu;
        mainMenu.AddItem(editItem);

        editMenu.AddItem(new NSMenuItem("Undo", new Selector("undo:"), "z"));
        editMenu.AddItem(new NSMenuItem("Redo", new Selector("redo:"), "Z")
        {
            KeyEquivalentModifierMask = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask
        });
        editMenu.AddItem(NSMenuItem.SeparatorItem);
        editMenu.AddItem(new NSMenuItem("Cut", new Selector("cut:"), "x"));
        editMenu.AddItem(new NSMenuItem("Copy", new Selector("copy:"), "c"));
        editMenu.AddItem(new NSMenuItem("Paste", new Selector("paste:"), "v"));
        editMenu.AddItem(new NSMenuItem("Select All", new Selector("selectAll:"), "a"));

        return mainMenu;
    }
}
