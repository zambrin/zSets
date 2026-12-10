using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.Etw;

namespace ZSets.Win32;

/// <summary>A process started or stopped.</summary>
/// <param name="ProcessId">The process.</param>
/// <param name="Started">True for a start, false for a stop.</param>
public readonly record struct ProcessEvent(int ProcessId, bool Started);

/// <summary>
/// Listens to process starts and stops through a real-time ETW session on the
/// <c>Microsoft-Windows-Kernel-Process</c> provider (ADR-0016). It only reads events Windows already publishes: it
/// opens no process and changes nothing. Needs an administrator or LocalSystem.
/// </summary>
/// <remarks>
/// Events arrive on a background thread, about once per second (the session's flush timer), in batches. Only the
/// process ID is read from each event; the caller takes a fresh process snapshot to see names and parents.
/// </remarks>
public sealed unsafe class ProcessEventWatcher : IDisposable
{
    /// <summary>Default name of the ETW session, visible in <c>logman query -ets</c>.</summary>
    public const string DefaultSessionName = "zSets-ProcessWatch";

    private const ushort ProcessStartEventId = 1;
    private const ushort ProcessStopEventId = 2;
    private const ulong ProcessKeyword = 0x10; // WINEVENT_KEYWORD_PROCESS
    private const uint EnableProvider = 1; // EVENT_CONTROL_CODE_ENABLE_PROVIDER
    private const int LoggerNameBytes = 1024;
    private const ulong InvalidTraceHandle = ulong.MaxValue;

    /// <summary>The provider GUID of <c>Microsoft-Windows-Kernel-Process</c>.</summary>
    public static readonly Guid KernelProcessProvider = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");

    private readonly string _sessionName;
    private readonly Action<ProcessEvent> _onEvent;
    private readonly Action<Exception>? _onFailure;
    private GCHandle _self;
    private GCHandle _pinnedName;
    private ulong _session;
    private PROCESSTRACE_HANDLE _trace = new(InvalidTraceHandle);
    private Thread? _thread;
    private int _disposed;

    private ProcessEventWatcher(string sessionName, Action<ProcessEvent> onEvent, Action<Exception>? onFailure)
    {
        _sessionName = sessionName;
        _onEvent = onEvent;
        _onFailure = onFailure;
    }

    /// <summary>
    /// Starts the ETW session and the thread that reads it. A session with the same name left by a crashed run is
    /// stopped first.
    /// </summary>
    /// <param name="onEvent">Called on the reader thread for every process start and stop. Keep it short.</param>
    /// <param name="onFailure">Called if the reader stops on its own (session stopped from outside).</param>
    /// <param name="sessionName">Session name; tests use their own.</param>
    /// <returns>The running watcher; dispose it to stop the session.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The session could not start (not elevated, too many sessions).</exception>
    public static ProcessEventWatcher Start(Action<ProcessEvent> onEvent, Action<Exception>? onFailure = null, string sessionName = DefaultSessionName)
    {
        ArgumentNullException.ThrowIfNull(onEvent);
        ArgumentException.ThrowIfNullOrEmpty(sessionName);
        var watcher = new ProcessEventWatcher(sessionName, onEvent, onFailure);
        try
        {
            watcher.StartSession();
            watcher.OpenAndRead();
            return watcher;
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    /// <summary>Stops the ETW session and waits for the reader thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_session != 0)
        {
            StopSession(_sessionName);
            _session = 0;
        }

        if (_trace.Value != InvalidTraceHandle)
        {
            PInvoke.CloseTrace(_trace);
        }

        _thread?.Join(TimeSpan.FromSeconds(5));
        if (_self.IsAllocated)
        {
            _self.Free();
        }

        if (_pinnedName.IsAllocated)
        {
            _pinnedName.Free();
        }
    }

    private void StartSession()
    {
        var size = sizeof(EVENT_TRACE_PROPERTIES) + LoggerNameBytes;
        var buffer = stackalloc byte[size];
        for (var attempt = 0; ; attempt++)
        {
            new Span<byte>(buffer, size).Clear();
            var props = (EVENT_TRACE_PROPERTIES*)buffer;
            props->Wnode.BufferSize = (uint)size;
            props->Wnode.Flags = PInvoke.WNODE_FLAG_TRACED_GUID;
            props->Wnode.ClientContext = 1; // QueryPerformanceCounter timestamps
            props->LogFileMode = PInvoke.EVENT_TRACE_REAL_TIME_MODE;
            props->FlushTimer = 1; // deliver events at least once per second
            props->LoggerNameOffset = (uint)sizeof(EVENT_TRACE_PROPERTIES);

            ulong handle;
            WIN32_ERROR error;
            fixed (char* name = _sessionName)
            {
                error = PInvoke.StartTrace(&handle, name, props);
            }

            if (error == WIN32_ERROR.ERROR_SUCCESS)
            {
                _session = handle;
                break;
            }

            if (error == WIN32_ERROR.ERROR_ALREADY_EXISTS && attempt == 0)
            {
                // Left behind by a run that was killed: real-time sessions outlive their process.
                StopSession(_sessionName);
                continue;
            }

            throw new System.ComponentModel.Win32Exception((int)error, $"StartTrace({_sessionName}) failed.");
        }

        var provider = KernelProcessProvider;
        var enable = PInvoke.EnableTraceEx2(_session, &provider, EnableProvider, (byte)PInvoke.TRACE_LEVEL_INFORMATION, ProcessKeyword, 0, 0, null);
        if (enable != WIN32_ERROR.ERROR_SUCCESS)
        {
            throw new System.ComponentModel.Win32Exception((int)enable, "EnableTraceEx2(Microsoft-Windows-Kernel-Process) failed.");
        }
    }

    private void OpenAndRead()
    {
        _self = GCHandle.Alloc(this);
        // The session name stays pinned for the life of the trace: OpenTrace keeps pointers into the structure.
        _pinnedName = GCHandle.Alloc((_sessionName + "\0").ToCharArray(), GCHandleType.Pinned);
        var logfile = default(EVENT_TRACE_LOGFILEW);
        logfile.LoggerName = (char*)_pinnedName.AddrOfPinnedObject();
        logfile.ProcessTraceMode = PInvoke.PROCESS_TRACE_MODE_REAL_TIME | PInvoke.PROCESS_TRACE_MODE_EVENT_RECORD;
        logfile.Anonymous2.EventRecordCallback = &OnEventRecord;
        logfile.Context = (void*)GCHandle.ToIntPtr(_self);
        _trace = PInvoke.OpenTrace(ref logfile);

        if (_trace.Value == InvalidTraceHandle)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError(), "OpenTrace failed.");
        }

        var trace = _trace;
        _thread = new Thread(() =>
        {
            var handles = stackalloc PROCESSTRACE_HANDLE[1];
            handles[0] = trace;
            var result = PInvoke.ProcessTrace(handles, 1, null, null);
            if (Volatile.Read(ref _disposed) == 0)
            {
                _onFailure?.Invoke(new System.ComponentModel.Win32Exception((int)result, "The ETW process session stopped."));
            }
        })
        {
            IsBackground = true,
            Name = "zSets ETW reader",
        };
        _thread.Start();
    }

    private static void StopSession(string sessionName)
    {
        var size = sizeof(EVENT_TRACE_PROPERTIES) + LoggerNameBytes;
        var buffer = stackalloc byte[size];
        new Span<byte>(buffer, size).Clear();
        var props = (EVENT_TRACE_PROPERTIES*)buffer;
        props->Wnode.BufferSize = (uint)size;
        props->LoggerNameOffset = (uint)sizeof(EVENT_TRACE_PROPERTIES);
        fixed (char* name = sessionName)
        {
            _ = PInvoke.ControlTrace(0, name, props, EVENT_TRACE_CONTROL.EVENT_TRACE_CONTROL_STOP);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnEventRecord(EVENT_RECORD* record)
    {
        try
        {
            if (record->EventHeader.ProviderId != KernelProcessProvider || record->UserDataLength < sizeof(uint) || record->UserContext is null)
            {
                return;
            }

            var id = record->EventHeader.EventDescriptor.Id;
            if (id is not (ProcessStartEventId or ProcessStopEventId))
            {
                return;
            }

            // ProcessStart and ProcessStop both begin with the process ID (UInt32) in every version of the events.
            var processId = (int)*(uint*)record->UserData;
            if (GCHandle.FromIntPtr((nint)record->UserContext).Target is ProcessEventWatcher watcher)
            {
                watcher._onEvent(new ProcessEvent(processId, id == ProcessStartEventId));
            }
        }
#pragma warning disable CA1031 // An exception must never cross into native ETW code.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }
}
