using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using ZSets.App.ViewModels;

namespace ZSets.App.Taskbar;

/// <summary>
/// App notifications through the Windows App SDK (unpackaged: registered with a name and icon at start, unregistered at exit). Failures are written to the crash log and never stop the app: a notification is a courtesy.
/// </summary>
internal sealed class AppNotifier : INotifier
{
    private const string DisplayName = "zSets";

    private static readonly string IconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "zsets.ico");

    private bool _registered;

    /// <summary>Raised (on a background thread) when the user clicks a notification or its button.</summary>
    public event EventHandler<AppCommand>? Invoked;

    private static readonly Lazy<bool> Elevated = new(() =>
    {
        try
        {
            // The SDK's IsSupported is "not elevated" (high integrity, so also an administrator with UAC off): ask
            // it rather than the token, so the answer matches what Register and Show will do.
            return !AppNotificationManager.IsSupported();
        }
        catch (Exception ex) when (IsWinRtFailure(ex))
        {
            // No notification runtime at all: Register logs that, and elevation is not the reason.
            return false;
        }
    });

    /// <summary>The app runs elevated, where the Windows App SDK skips every notification call without an error.</summary>
    public static bool RunningElevated => Elevated.Value;

    /// <summary>Registers the app with Windows. Call once, before the window shows.</summary>
    public void Register()
    {
        if (RunningElevated)
        {
            App.WriteLog("Notifications are off: zSets runs as administrator, and Windows shows no notifications from it", null);
            return;
        }

        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, e) =>
            {
                if (AppCommand.FromNotificationArguments(new Dictionary<string, string>(e.Arguments)) is { } command)
                {
                    Invoked?.Invoke(this, command);
                }
            };
            // An unpackaged app has no Start menu shortcut to take a name and icon from: without them Windows
            // keeps the toast out of the notification center (the lab PC showed none), so pass both.
            AppNotificationManager.Default.Register(DisplayName, new Uri(IconPath));
            _registered = true;
            // One line per start: the lab and CI read it to see what Windows said, since failures here are silent.
            App.WriteLog($"Notifications registered ({AppNotificationManager.Default.Setting})", null);
        }
        catch (Exception ex) when (IsWinRtFailure(ex))
        {
            App.WriteLog("Notifications are not available", ex);
        }
    }

    /// <summary>Removes the registration (the app is ending).</summary>
    public void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch (Exception ex) when (IsWinRtFailure(ex))
        {
            App.WriteLog("Notifications did not unregister", ex);
        }
    }

    public void Show(AppNotice notice)
    {
        if (!_registered)
        {
            return;
        }

        try
        {
            var builder = new AppNotificationBuilder().AddText(notice.Title).AddText(notice.Body);
            var button = new AppNotificationButton(notice.ActionLabel);
            foreach (var (key, value) in notice.Action.ToNotificationArguments())
            {
                builder.AddArgument(key, value);
                button.AddArgument(key, value);
            }

            AppNotificationManager.Default.Show(builder.AddButton(button).BuildNotification());
        }
        catch (Exception ex) when (IsWinRtFailure(ex))
        {
            App.WriteLog("A notification was not shown", ex);
        }
    }

    /// <summary>What a Windows App SDK call throws when the feature is not there (class not registered, no identity).</summary>
    private static bool IsWinRtFailure(Exception ex) =>
        ex is COMException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or FileNotFoundException or TypeLoadException;
}
