using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ZSets.App;

/// <summary>
/// The app's entry point: one app per user session. A second launch (a jump list task, the Start menu, a notification
/// started without the app) hands its arguments to the first one and ends.
/// </summary>
public static class Program
{
    /// <summary>The single-instance key.</summary>
    public const string InstanceKey = "zSets.App";

    /// <summary>Starts the app, or passes the launch to the one already running.</summary>
    /// <returns>The exit code.</returns>
    [STAThread]
    public static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (RedirectToRunningApp())
        {
            return 0;
        }

        Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    private static bool RedirectToRunningApp()
    {
        var main = AppInstance.FindOrRegisterForKey(InstanceKey);
        if (main.IsCurrent)
        {
            return false;
        }

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();

        // The redirect runs on another thread; WaitOne pumps COM on this STA thread while it does.
        using var done = new ManualResetEvent(false);
        _ = Task.Run(async () =>
        {
            try
            {
                await main.RedirectActivationToAsync(activation);
            }
            finally
            {
                done.Set();
            }
        });
        done.WaitOne();
        return true;
    }
}
