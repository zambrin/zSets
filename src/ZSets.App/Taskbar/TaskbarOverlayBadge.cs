using System.Runtime.InteropServices;
using ZSets.App.ViewModels;

namespace ZSets.App.Taskbar;

/// <summary>
/// The "playing" badge as an overlay icon on the window's taskbar button (<c>ITaskbarList3.SetOverlayIcon</c>).
/// The Windows App SDK <c>BadgeNotificationManager</c> answers "not applicable for unpackaged applications" (seen in
/// CI), so the classic shell call stands in. The button only exists while the window is shown, so the badge is
/// applied again each time it is.
/// </summary>
/// <param name="window">The window's handle while it is shown, else 0.</param>
/// <param name="iconPath">The overlay icon.</param>
internal sealed class TaskbarOverlayBadge(Func<nint> window, string iconPath) : ITaskbarBadge, IDisposable
{
    private ITaskbarList3? _taskbar;
    private System.Drawing.Icon? _icon;
    private bool _playing;

    public void SetPlaying(bool playing)
    {
        _playing = playing;
        Apply();
    }

    /// <summary>Puts the badge back on a taskbar button that was just created (the window was shown).</summary>
    public void Apply()
    {
        var hwnd = window();
        if (hwnd == 0)
        {
            return;
        }

        try
        {
            if (_taskbar is null)
            {
                var taskbar = (ITaskbarList3)new TaskbarList();
                taskbar.HrInit();
                _taskbar = taskbar;
            }

            _icon ??= new System.Drawing.Icon(iconPath, 16, 16);
            _taskbar.SetOverlayIcon(hwnd, _playing ? _icon.Handle : 0, _playing ? "A game is optimized" : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or IOException or ArgumentException)
        {
            App.WriteLog("The taskbar badge did not change", ex);
        }
    }

    public void Dispose()
    {
        if (_taskbar is not null)
        {
            Marshal.ReleaseComObject(_taskbar);
            _taskbar = null;
        }

        _icon?.Dispose();
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    private class TaskbarList;

    /// <summary>ITaskbarList, ITaskbarList2 and ITaskbarList3 methods in vtable order; only the first and SetOverlayIcon are called.</summary>
    [ComImport]
    [Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();

        void AddTab(nint hwnd);

        void DeleteTab(nint hwnd);

        void ActivateTab(nint hwnd);

        void SetActiveAlt(nint hwnd);

        void MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);

        void SetProgressValue(nint hwnd, ulong completed, ulong total);

        void SetProgressState(nint hwnd, int flags);

        void RegisterTab(nint tab, nint mdi);

        void UnregisterTab(nint tab);

        void SetTabOrder(nint tab, nint insertBefore);

        void SetTabActive(nint tab, nint mdi, uint reserved);

        void ThumbBarAddButtons(nint hwnd, uint count, nint buttons);

        void ThumbBarUpdateButtons(nint hwnd, uint count, nint buttons);

        void ThumbBarSetImageList(nint hwnd, nint imageList);

        void SetOverlayIcon(nint hwnd, nint icon, [MarshalAs(UnmanagedType.LPWStr)] string? description);

        void SetThumbnailTooltip(nint hwnd, [MarshalAs(UnmanagedType.LPWStr)] string? tip);

        void SetThumbnailClip(nint hwnd, nint clip);
    }
}
