using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Services;

namespace ZSets.Win32;

/// <summary>
/// Registers and removes the zSets Windows service with the Service Control Manager (ADR-0016). Needs an elevated
/// caller.
/// </summary>
public static unsafe class ServiceInstaller
{
    /// <summary>
    /// The only privileges the service process keeps. The SCM strips every other privilege of LocalSystem from the
    /// token (no SeDebugPrivilege, no SeTcbPrivilege...), so the service opens processes exactly like an elevated
    /// <c>zsets apply</c> would (ADR-0005).
    /// </summary>
    public static readonly IReadOnlyList<string> RequiredPrivileges = ["SeChangeNotifyPrivilege", "SeCreateGlobalPrivilege"];

    private const uint ScManagerConnect = 0x0001;
    private const uint ScManagerCreateService = 0x0002;
    private const uint ServiceAllAccess = 0xF01FF;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint Delete = 0x00010000;

    /// <summary>Creates the service: own process, LocalSystem, automatic start, restart on crash.</summary>
    /// <param name="name">Service name, for example <c>zSets</c>.</param>
    /// <param name="displayName">Name shown in services.msc.</param>
    /// <param name="description">Description shown in services.msc.</param>
    /// <param name="commandLine">Full command line: quoted executable path and arguments.</param>
    /// <exception cref="Win32Exception">The SCM refused (not elevated, the service exists...).</exception>
    public static void Install(string name, string displayName, string description, string commandLine)
    {
        using var scm = OpenScm(ScManagerConnect | ScManagerCreateService);
        using var service = PInvoke.CreateService(
            scm,
            name,
            displayName,
            ServiceAllAccess,
            ENUM_SERVICE_TYPE.SERVICE_WIN32_OWN_PROCESS,
            SERVICE_START_TYPE.SERVICE_AUTO_START,
            SERVICE_ERROR.SERVICE_ERROR_NORMAL,
            commandLine,
            null,
            null,
            null, // LocalSystem
            null);
        if (service.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Could not create the {name} service.");
        }

        fixed (char* text = description)
        {
            var info = new SERVICE_DESCRIPTIONW { lpDescription = text };
            Check(PInvoke.ChangeServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_DESCRIPTION, &info), "description");
        }

        // Restart 5 s after a crash, twice; the restarted service replays the journal first. Counter resets daily.
        var actions = stackalloc SC_ACTION[3];
        actions[0] = new SC_ACTION { Type = SC_ACTION_TYPE.SC_ACTION_RESTART, Delay = 5000 };
        actions[1] = new SC_ACTION { Type = SC_ACTION_TYPE.SC_ACTION_RESTART, Delay = 5000 };
        actions[2] = new SC_ACTION { Type = SC_ACTION_TYPE.SC_ACTION_NONE, Delay = 0 };
        var failure = new SERVICE_FAILURE_ACTIONSW { dwResetPeriod = 24 * 60 * 60, cActions = 3, lpsaActions = actions };
        Check(PInvoke.ChangeServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_FAILURE_ACTIONS, &failure), "failure actions");

        // Also restart when the service stops itself with an error exit code, not only when the process crashes.
        var flag = new SERVICE_FAILURE_ACTIONS_FLAG { fFailureActionsOnNonCrashFailures = true };
        Check(PInvoke.ChangeServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_FAILURE_ACTIONS_FLAG, &flag), "failure actions flag");

        // Privileges: a double-null-terminated list.
        var list = string.Join('\0', RequiredPrivileges) + "\0\0";
        fixed (char* names = list)
        {
            var privileges = new SERVICE_REQUIRED_PRIVILEGES_INFOW { pmszRequiredPrivileges = names };
            Check(PInvoke.ChangeServiceConfig2W(service, SERVICE_CONFIG.SERVICE_CONFIG_REQUIRED_PRIVILEGES_INFO, &privileges), "required privileges");
        }
    }

    /// <summary>Marks the service for deletion (it goes once stopped and every handle to it is closed).</summary>
    /// <param name="name">Service name.</param>
    /// <returns>False when no such service exists.</returns>
    /// <exception cref="Win32Exception">The SCM refused.</exception>
    public static bool Uninstall(string name)
    {
        using var scm = OpenScm(ScManagerConnect);
        using var service = PInvoke.OpenService(scm, name, Delete);
        if (service.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            return error == (int)WIN32_ERROR.ERROR_SERVICE_DOES_NOT_EXIST
                ? false
                : throw new Win32Exception(error, $"Could not open the {name} service.");
        }

        if (!PInvoke.DeleteService(service))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != (int)WIN32_ERROR.ERROR_SERVICE_MARKED_FOR_DELETE)
            {
                throw new Win32Exception(error, $"Could not delete the {name} service.");
            }
        }

        return true;
    }

    /// <summary>Tells whether the service is registered. Works without elevation.</summary>
    /// <param name="name">Service name.</param>
    /// <returns>True when it exists.</returns>
    public static bool Exists(string name)
    {
        using var scm = OpenScm(ScManagerConnect);
        using var service = PInvoke.OpenService(scm, name, ServiceQueryStatus);
        return !service.IsInvalid;
    }

    private static CloseServiceHandleSafeHandle OpenScm(uint access)
    {
        var scm = PInvoke.OpenSCManager(null, null, access);
        if (scm.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            scm.Dispose();
            throw new Win32Exception(error, "Could not open the Service Control Manager.");
        }

        return scm;
    }

    private static void Check(BOOL ok, string what)
    {
        if (!ok)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Could not set the service {what}.");
        }
    }
}
