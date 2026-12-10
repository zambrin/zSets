using System.Collections.Concurrent;
using System.Diagnostics;
using ZSets.Win32;

namespace ZSets.Hardware.Tests;

/// <summary>
/// Starts a real ETW session and checks that a throwaway child process (ping.exe) is seen starting and stopping.
/// Needs an elevated test run (GitHub's Windows runners are); skipped otherwise.
/// </summary>
public sealed class ProcessEventWatcherTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    [Fact]
    public void Start_and_stop_of_a_child_process_are_reported()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Environment.IsPrivilegedProcess, "ETW real-time sessions need an elevated process.");

        var events = new BlockingCollection<ProcessEvent>();
        using var watcher = ProcessEventWatcher.Start(events.Add, sessionName: "zSets-Test-" + Environment.ProcessId);

        using var child = Process.Start(new ProcessStartInfo("ping.exe", "-n 2 127.0.0.1")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
        var pid = child.Id;
        child.WaitForExit();

        var started = false;
        var stopped = false;
        var deadline = Stopwatch.StartNew();
        while (!(started && stopped) && deadline.Elapsed < Wait)
        {
            if (events.TryTake(out var e, TimeSpan.FromMilliseconds(200)) && e.ProcessId == pid)
            {
                started |= e.Started;
                stopped |= !e.Started;
            }
        }

        Assert.True(started, "no ProcessStart event for the child");
        Assert.True(stopped, "no ProcessStop event for the child");
    }

    [Fact]
    public void A_leftover_session_with_the_same_name_is_replaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipUnless(Environment.IsPrivilegedProcess, "ETW real-time sessions need an elevated process.");

        var name = "zSets-Test-Leftover-" + Environment.ProcessId;
        var first = ProcessEventWatcher.Start(_ => { }, sessionName: name);
        try
        {
            // A second start with the same name (as after a crash) stops the old session and takes over.
            using var second = ProcessEventWatcher.Start(_ => { }, sessionName: name);
        }
        finally
        {
            first.Dispose();
        }
    }
}
