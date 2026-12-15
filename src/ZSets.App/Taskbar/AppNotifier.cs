using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Windows.BadgeNotifications;
using ZSets.App.ViewModels;

namespace ZSets.App.Taskbar;

/// <summary>
/// App notifications and the taskbar badge through the Windows App SDK (unpackaged: registered at start, unregistered
/// at exit). Failures are written to the crash log and never stop the app: a notification is a courtesy.
/// </summary>
internal sealed class AppNotifier : INotifier, ITaskbarBadge
{
    private bool _registered;

    /// <summary>Raised (on a background thread) when the user clicks a notification or its button.</summary>
    public event EventHandler<AppCommand>? Invoked;

    /// <summary>Registers the app with Windows. Call once, before the window shows.</summary>
    public void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, e) =>
            {
                if (AppCommand.FromNotificationArguments(new Dictionary<string, string>(e.Arguments)) is { } command)
                {
                    Invoked?.Invoke(this, command);
                }
            };
            AppNotificationManager.Default.Register();
            _registered = true;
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
            SetPlaying(false);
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
        ex is COMException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or FileNotFoundException or TypeLoadException;

    public void SetPlaying(bool playing)
    {
        try
        {
            if (playing)
            {
                BadgeNotificationManager.Current.SetBadgeAsGlyph(BadgeNotificationGlyph.Playing);
            }
            else
            {
                BadgeNotificationManager.Current.ClearBadge();
            }
        }
        catch (Exception ex) when (IsWinRtFailure(ex))
        {
            App.WriteLog("The taskbar badge did not change", ex);
        }
    }
}
