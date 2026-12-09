using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using ZSets.Core.Applying;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace ZSets.Win32;

/// <summary>
/// <see cref="IProcessControl"/> on real Windows. Each call opens the process with the smallest rights it needs,
/// checks the creation time against the <see cref="ProcessKey"/>, does one thing and closes the handle (ADR-0005):
/// <list type="bullet">
/// <item>reads: <c>PROCESS_QUERY_LIMITED_INFORMATION</c>;</item>
/// <item>CPU Sets and EcoQoS: <c>PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_LIMITED_INFORMATION</c>;</item>
/// <item>priority class (background only): <c>PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_INFORMATION</c>.</item>
/// </list>
/// It never enables a privilege; access denied is reported, not worked around.
/// </summary>
public sealed class Win32ProcessControl : IProcessControl
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;
    private const uint StillActive = 259;

    private const PROCESS_ACCESS_RIGHTS Query = PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION;
    private const PROCESS_ACCESS_RIGHTS SetLimited = Query | PROCESS_ACCESS_RIGHTS.PROCESS_SET_LIMITED_INFORMATION;
    private const PROCESS_ACCESS_RIGHTS SetInformation = Query | PROCESS_ACCESS_RIGHTS.PROCESS_SET_INFORMATION;

    /// <inheritdoc />
    public ControlResult<ProcessKey> Identify(int processId)
    {
        var open = Open(processId, Query);
        if (!open.IsOk)
        {
            return new(open.Status, default, open.ErrorCode);
        }

        try
        {
            var created = CreationTime(open.Value);
            if (created is null)
            {
                return Error<ProcessKey>();
            }

            return HasExited(open.Value)
                ? new(ControlStatus.Gone, default)
                : new(ControlStatus.Ok, new ProcessKey(processId, created.Value));
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public unsafe ControlResult<IReadOnlyList<uint>> GetDefaultCpuSets(ProcessKey process)
    {
        var open = OpenSame(process, Query);
        if (!open.IsOk)
        {
            return new(open.Status, null, open.ErrorCode);
        }

        try
        {
            var buffer = new uint[64];
            while (true)
            {
                uint required = 0;
                bool ok;
                fixed (uint* ids = buffer)
                {
                    ok = PInvoke.GetProcessDefaultCpuSets(open.Value, ids, (uint)buffer.Length, &required);
                }

                if (ok)
                {
                    return new(ControlStatus.Ok, buffer[..(int)required]);
                }

                if (Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer || required <= buffer.Length)
                {
                    return Error<IReadOnlyList<uint>>();
                }

                buffer = new uint[required];
            }
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public unsafe ControlResult SetDefaultCpuSets(ProcessKey process, IReadOnlyList<uint> cpuSetIds)
    {
        ArgumentNullException.ThrowIfNull(cpuSetIds);
        var open = OpenSame(process, SetLimited);
        if (!open.IsOk)
        {
            return open.WithoutValue;
        }

        try
        {
            var ids = cpuSetIds.ToArray();
            fixed (uint* p = ids)
            {
                // An empty list clears the default CPU Set (NULL, 0).
                return PInvoke.SetProcessDefaultCpuSets(open.Value, ids.Length == 0 ? null : p, (uint)ids.Length)
                    ? ControlResult.Ok
                    : Error();
            }
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public unsafe ControlResult<PowerThrottlingState> GetPowerThrottling(ProcessKey process)
    {
        var open = OpenSame(process, Query);
        if (!open.IsOk)
        {
            return new(open.Status, default, open.ErrorCode);
        }

        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE { Version = PInvoke.PROCESS_POWER_THROTTLING_CURRENT_VERSION };
            return PInvoke.GetProcessInformation(open.Value, PROCESS_INFORMATION_CLASS.ProcessPowerThrottling, &state, (uint)sizeof(PROCESS_POWER_THROTTLING_STATE))
                ? new(ControlStatus.Ok, new PowerThrottlingState(state.ControlMask, state.StateMask))
                : Error<PowerThrottlingState>();
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public unsafe ControlResult SetPowerThrottling(ProcessKey process, PowerThrottlingState state)
    {
        var open = OpenSame(process, SetLimited);
        if (!open.IsOk)
        {
            return open.WithoutValue;
        }

        try
        {
            var native = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PInvoke.PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = state.ControlMask,
                StateMask = state.StateMask,
            };
            return PInvoke.SetProcessInformation(open.Value, PROCESS_INFORMATION_CLASS.ProcessPowerThrottling, &native, (uint)sizeof(PROCESS_POWER_THROTTLING_STATE))
                ? ControlResult.Ok
                : Error();
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public ControlResult<PriorityClass> GetPriorityClass(ProcessKey process)
    {
        var open = OpenSame(process, Query);
        if (!open.IsOk)
        {
            return new(open.Status, default, open.ErrorCode);
        }

        try
        {
            var value = PInvoke.GetPriorityClass(open.Value);
            if (value == 0)
            {
                return Error<PriorityClass>();
            }

            return Enum.IsDefined((PriorityClass)value)
                ? new(ControlStatus.Ok, (PriorityClass)value)
                : new(ControlStatus.Failed, default);
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    /// <inheritdoc />
    public ControlResult SetPriorityClass(ProcessKey process, PriorityClass priority)
    {
        var open = OpenSame(process, SetInformation);
        if (!open.IsOk)
        {
            return open.WithoutValue;
        }

        try
        {
            return PInvoke.SetPriorityClass(open.Value, (PROCESS_CREATION_FLAGS)(uint)priority) ? ControlResult.Ok : Error();
        }
        finally
        {
            PInvoke.CloseHandle(open.Value);
        }
    }

    private static ControlResult<HANDLE> Open(int processId, PROCESS_ACCESS_RIGHTS access)
    {
        var handle = PInvoke.OpenProcess(access, false, (uint)processId);
        if (!handle.IsNull)
        {
            return new(ControlStatus.Ok, handle);
        }

        var error = Marshal.GetLastPInvokeError();
        // OpenProcess answers ERROR_INVALID_PARAMETER for a process ID that no longer exists.
        return error == ErrorInvalidParameter ? new(ControlStatus.Gone, default, error) : new(Map(error), default, error);
    }

    /// <summary>Opens the process and checks it is still the instance named by the key; closes it otherwise.</summary>
    private static ControlResult<HANDLE> OpenSame(ProcessKey process, PROCESS_ACCESS_RIGHTS access)
    {
        var open = Open(process.ProcessId, access);
        if (!open.IsOk)
        {
            return open;
        }

        if (CreationTime(open.Value) == process.CreationTime && !HasExited(open.Value))
        {
            return open;
        }

        PInvoke.CloseHandle(open.Value);
        return new(ControlStatus.Gone, default);
    }

    private static unsafe long? CreationTime(HANDLE handle)
    {
        FILETIME created, exited, kernel, user;
        if (!PInvoke.GetProcessTimes(handle, &created, &exited, &kernel, &user))
        {
            return null;
        }

        return ((long)(uint)created.dwHighDateTime << 32) | (uint)created.dwLowDateTime;
    }

    private static unsafe bool HasExited(HANDLE handle)
    {
        uint code;
        return PInvoke.GetExitCodeProcess(handle, &code) && code != StillActive;
    }

    private static ControlResult Error()
    {
        var error = Marshal.GetLastPInvokeError();
        return new(Map(error), error);
    }

    private static ControlResult<T> Error<T>()
    {
        var error = Marshal.GetLastPInvokeError();
        return new(Map(error), default, error);
    }

    private static ControlStatus Map(int error) => error switch
    {
        ErrorAccessDenied => ControlStatus.AccessDenied,
        _ => ControlStatus.Failed,
    };
}
