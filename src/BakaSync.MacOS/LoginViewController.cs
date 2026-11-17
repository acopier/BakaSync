using AppKit;
using BakaSync.Core;
using BakaSync.Core.App;
using BakaSync.Core.Validation;
using BakaSync.MacOS.Views;
using CoreGraphics;

namespace BakaSync.MacOS;

/// <summary>
/// School URL and credential entry. Passwords live only in this view and the
/// login request; they are never persisted.
/// </summary>
public sealed class LoginViewController : NSViewController
{
    private readonly AppSession _session;
    private readonly Action _onSignedIn;
    private readonly NSTextField _school;
    private readonly NSTextField _user;
    private readonly NSSecureTextField _password;
    private readonly NSTextField _status;
    private readonly NSProgressIndicator _spinner;
    private readonly NSButton _signInButton;
    private bool _busy;

    public LoginViewController(AppSession session, Action onSignedIn)
    {
        _session = session;
        _onSignedIn = onSignedIn;

        var view = new FlippedView(new CGRect(0, 0, 1080 - Ui.SidebarWidth, 740));

        var heading = Ui.HeadingLabel("Sign in to Bakaláři", new CGRect(180, 92, 520, 34));
        var subtitle = Ui.Secondary(
            "Use the same school address and credentials you use for the Bakaláři web app.",
            new CGRect(180, 132, 520, 22));

        var schoolLabel = Ui.Label("School URL", new CGRect(180, 188, 520, 20));
        _school = Ui.Input(new CGRect(180, 210, 520, 28), "https://school.example/bakalari/");

        var userLabel = Ui.Label("Username", new CGRect(180, 256, 520, 20));
        _user = Ui.Input(new CGRect(180, 278, 520, 28), "Bakaláři username");

        var passwordLabel = Ui.Label("Password", new CGRect(180, 324, 520, 20));
        _password = Ui.Password(new CGRect(180, 346, 520, 28), "Bakaláři password");

        _signInButton = Ui.Button("Sign In", new CGRect(180, 398, 140, 32), () => _ = SignInAsync());
        _signInButton.KeyEquivalent = "\r";

        _spinner = new NSProgressIndicator(new CGRect(336, 404, 20, 20))
        {
            Style = NSProgressIndicatorStyle.Spinning,
            Indeterminate = true,
            ControlSize = NSControlSize.Small,
            Hidden = true
        };

        _status = NSTextField.CreateWrappingLabel("Enter your school address, username and password.");
        _status.Frame = new CGRect(180, 452, 520, 90);
        _status.Font = Ui.Body;
        _status.TextColor = NSColor.SecondaryLabel;
        _status.MaximumNumberOfLines = 0;

        var privacy = Ui.WrappingSecondary(
            "BakaSync signs in directly with your school. Passwords are not stored; " +
            "only the resulting access and refresh tokens are kept in the macOS Keychain.",
            new CGRect(180, 556, 520, 50));

        view.AddSubview(heading);
        view.AddSubview(subtitle);
        view.AddSubview(schoolLabel);
        view.AddSubview(_school);
        view.AddSubview(userLabel);
        view.AddSubview(_user);
        view.AddSubview(passwordLabel);
        view.AddSubview(_password);
        view.AddSubview(_signInButton);
        view.AddSubview(_spinner);
        view.AddSubview(_status);
        view.AddSubview(privacy);

        View = view;
    }

    public void FocusSchoolUrl()
    {
        if (View.Window is not null)
        {
            View.Window.MakeFirstResponder(_school);
        }
    }

    public void Reset()
    {
        _password.StringValue = string.Empty;
        _status.StringValue = "Signed out.";
        _status.TextColor = NSColor.SecondaryLabel;
        SetBusy(false);
    }

    private async Task SignInAsync()
    {
        if (_busy)
        {
            return;
        }

        if (!SchoolUrl.TryNormalize(_school.StringValue, out var baseUrl, out var error))
        {
            ShowValidationError(error ?? "Enter a valid school URL.");
            return;
        }

        var username = _user.StringValue.Trim();
        if (username.Length == 0)
        {
            ShowValidationError("Enter your Bakaláři username.");
            return;
        }

        if (_password.StringValue.Length == 0)
        {
            ShowValidationError("Enter your Bakaláři password.");
            return;
        }

        SetBusy(true);
        _status.TextColor = NSColor.SecondaryLabel;
        _status.StringValue = "Signing in with your school…";

        try
        {
            var account = await _session.LoginAsync(
                baseUrl!,
                username,
                _password.StringValue,
                CancellationToken.None);

            _password.StringValue = string.Empty;
            _status.StringValue = $"Signed in as {account.DisplayName ?? account.UserId}.";
            _onSignedIn();
        }
        catch (BakalariAuthenticationException ex)
        {
            ShowError(ex.Message);
        }
        catch (BakalariNetworkException ex)
        {
            ShowError($"Could not reach the school: {ex.Message}");
        }
        catch (BakalariApiException ex)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            UiAlerts.Error("Sign in failed", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowValidationError(string message)
    {
        _status.StringValue = message;
        _status.TextColor = NSColor.SystemRed;
        UiAlerts.Error("Sign in", message);
    }

    private void ShowError(string message)
    {
        _status.StringValue = message;
        _status.TextColor = NSColor.SystemRed;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _signInButton.Enabled = !busy;
        _school.Enabled = !busy;
        _user.Enabled = !busy;
        _password.Enabled = !busy;
        _spinner.Hidden = !busy;

        if (busy)
        {
            _spinner.StartAnimation(null);
        }
        else
        {
            _spinner.StopAnimation(null);
        }
    }
}
