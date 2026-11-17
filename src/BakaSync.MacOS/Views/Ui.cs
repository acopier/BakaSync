using AppKit;
using CoreGraphics;
using Foundation;

namespace BakaSync.MacOS.Views;

/// <summary>
/// Small factory and style helpers. All views use manual frames so the host
/// does not depend on Auto Layout or a UI markup package.
/// </summary>
public static class Ui
{
    public const float SidebarWidth = 200;
    public const float Padding = 24;

    public static NSFont Body => NSFont.SystemFontOfSize(13)!;

    public static NSFont Small => NSFont.SystemFontOfSize(11)!;

    public static NSFont Bold => NSFont.BoldSystemFontOfSize(13)!;

    public static NSFont Heading => NSFont.BoldSystemFontOfSize(22)!;

    public static NSFont Mono => NSFont.MonospacedSystemFont(12, NSFontWeight.Regular)!;

    public static NSTextField Label(string text, CGRect frame)
    {
        var label = NSTextField.CreateLabel(text);
        label.Frame = frame;
        label.Font = Body;
        label.TextColor = NSColor.Label;
        return label;
    }

    public static NSTextField HeadingLabel(string text, CGRect frame)
    {
        var label = NSTextField.CreateLabel(text);
        label.Frame = frame;
        label.Font = Heading;
        label.TextColor = NSColor.Label;
        return label;
    }

    public static NSTextField Secondary(string text, CGRect frame)
    {
        var label = NSTextField.CreateLabel(text);
        label.Frame = frame;
        label.Font = Body;
        label.TextColor = NSColor.SecondaryLabel;
        return label;
    }

    public static NSTextField SmallSecondary(string text, CGRect frame)
    {
        var label = NSTextField.CreateLabel(text);
        label.Frame = frame;
        label.Font = Small;
        label.TextColor = NSColor.SecondaryLabel;
        return label;
    }

    public static NSTextField WrappingSecondary(string text, CGRect frame)
    {
        var label = NSTextField.CreateWrappingLabel(text);
        label.Frame = frame;
        label.Font = Small;
        label.TextColor = NSColor.SecondaryLabel;
        label.MaximumNumberOfLines = 0;
        return label;
    }

    public static NSTextField Input(CGRect frame, string placeholder)
    {
        var field = new NSTextField(frame)
        {
            PlaceholderString = placeholder,
            Font = Body,
            Bezeled = true,
            Editable = true,
            Selectable = true
        };
        return field;
    }

    public static NSSecureTextField Password(CGRect frame, string placeholder)
    {
        var field = new NSSecureTextField(frame)
        {
            PlaceholderString = placeholder,
            Font = Body,
            Bezeled = true,
            Editable = true,
            Selectable = true
        };
        return field;
    }

    public static NSButton Button(string title, CGRect frame, Action action)
    {
        var button = NSButton.CreateButton(title, action);
        button.Frame = frame;
        button.Font = Body;
        button.BezelStyle = NSBezelStyle.Push;
        return button;
    }

    public static NSButton Checkbox(string title, CGRect frame, bool value, Action action)
    {
        var button = NSButton.CreateCheckbox(title, action);
        button.Frame = frame;
        button.Font = Body;
        button.State = value ? NSCellStateValue.On : NSCellStateValue.Off;
        return button;
    }

    public static NSPopUpButton Popup(CGRect frame)
    {
        var popup = new NSPopUpButton(frame, pullsDown: false)
        {
            Font = Body
        };
        return popup;
    }
}

/// <summary>AppKit view with a top-left origin, matching how the frames are laid out.</summary>
public sealed class FlippedView : NSView
{
    public FlippedView()
    {
    }

    public FlippedView(CGRect frame)
        : base(frame)
    {
    }

    public override bool IsFlipped => true;
}

/// <summary>Read-only monospaced text inside a scroll view.</summary>
public sealed class TextViewPanel : IDisposable
{
    public TextViewPanel(CGRect frame)
    {
        TextView = new NSTextView(new CGRect(0, 0, frame.Width, frame.Height))
        {
            Editable = false,
            Selectable = true,
            RichText = false,
            DrawsBackground = true,
            BackgroundColor = NSColor.TextBackground,
            TextColor = NSColor.Label,
            Font = Ui.Mono,
            TextContainerInset = new CGSize(10, 10),
            VerticallyResizable = true,
            HorizontallyResizable = true,
            MinSize = new CGSize(0, frame.Height),
            MaxSize = new CGSize(nfloat.MaxValue, nfloat.MaxValue)
        };

        ScrollView = new NSScrollView(frame)
        {
            BorderType = NSBorderType.BezelBorder,
            HasVerticalScroller = true,
            HasHorizontalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = true,
            BackgroundColor = NSColor.TextBackground,
            DocumentView = TextView,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
    }

    public NSScrollView ScrollView { get; }

    public NSTextView TextView { get; }

    public string Text
    {
        get => TextView.Value;
        set
        {
            TextView.Value = value;
            TextView.ScrollRangeToVisible(new NSRange(0, 0));
        }
    }

    public void Dispose()
    {
        ScrollView.Dispose();
        TextView.Dispose();
    }
}

public static class UiAlerts
{
    public static void Info(string title, string message)
        => Show(title, message, NSAlertStyle.Informational, "OK");

    public static void Error(string title, string message)
        => Show(title, message, NSAlertStyle.Warning, "OK");

    public static nint Confirm(string title, string message, params string[] buttons)
    {
        if (buttons.Length == 0)
        {
            buttons = ["OK"];
        }

        return Show(title, message, NSAlertStyle.Warning, buttons);
    }

    private static nint Show(string title, string message, NSAlertStyle style, params string[] buttons)
    {
        var alert = new NSAlert
        {
            MessageText = title,
            InformativeText = message,
            AlertStyle = style
        };

        foreach (var button in buttons)
        {
            alert.AddButton(button);
        }

        return alert.RunModal();
    }
}
