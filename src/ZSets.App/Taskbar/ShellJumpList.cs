using System.Runtime.InteropServices;
using ZSets.App.ViewModels;

namespace ZSets.App.Taskbar;

/// <summary>
/// The jump list through the shell's <c>ICustomDestinationList</c>: the Windows App SDK <c>JumpList</c> needs package
/// identity, which the unpackaged app does not have. Each entry is a shell link to this exe with the command's
/// arguments; a second launch hands them to the running app (<see cref="Program"/>).
/// </summary>
/// <param name="appPath">This app's exe.</param>
internal sealed class ShellJumpList(string appPath) : IJumpList
{
    private const int EAccessDenied = unchecked((int)0x80070005);

    public IReadOnlyList<AppCommand> Update(JumpListContent content)
    {
        try
        {
            return Write(content);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            App.WriteLog("The jump list was not updated", ex);
            return [];
        }
    }

    /// <summary>Writes the list, leaving out what the user removed (the shell refuses those), and returns them.</summary>
    private IReadOnlyList<AppCommand> Write(JumpListContent content)
    {
        var created = new List<object>();
        var list = (ICustomDestinationList)new DestinationList();
        created.Add(list);
        try
        {
            var arrayId = typeof(IObjectArray).GUID;
            list.BeginList(out _, ref arrayId, out var removedObjects);
            created.Add(removedObjects);
            var removed = RemovedCommands((IObjectArray)removedObjects, created);
            try
            {
                var games = content.RecentGames.Where(g => !removed.Contains(g.Command)).ToList();
                if (games.Count > 0)
                {
                    try
                    {
                        list.AppendCategory("Recent games", Collect(games, created));
                    }
                    catch (COMException ex) when (ex.HResult == EAccessDenied)
                    {
                        // Removed before this app version tracked it: keep the tasks, drop the category this time.
                    }
                }

                list.AddUserTasks(Collect(content.Tasks, created));
                list.CommitList();
            }
            catch
            {
                list.AbortList();
                throw;
            }

            return [.. removed];
        }
        finally
        {
            foreach (var com in created)
            {
                if (Marshal.IsComObject(com))
                {
                    Marshal.ReleaseComObject(com);
                }
            }
        }
    }

    private static HashSet<AppCommand> RemovedCommands(IObjectArray removed, List<object> created)
    {
        var result = new HashSet<AppCommand>();
        removed.GetCount(out var count);
        var linkId = typeof(IShellLinkW).GUID;
        var buffer = Marshal.AllocCoTaskMem(1024 * sizeof(char));
        try
        {
            for (uint i = 0; i < count; i++)
            {
                removed.GetAt(i, ref linkId, out var item);
                created.Add(item);
                ((IShellLinkW)item).GetArguments(buffer, 1024);
                var command = AppCommand.Parse(AppCommand.SplitCommandLine(Marshal.PtrToStringUni(buffer) ?? "")).Command;
                result.Add(command);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(buffer);
        }

        return result;
    }

    private IObjectArray Collect(IReadOnlyList<JumpEntry> entries, List<object> created)
    {
        var collection = (IObjectCollection)new EnumerableObjectCollection();
        created.Add(collection);
        foreach (var entry in entries)
        {
            collection.AddObject(Link(entry, created));
        }

        return (IObjectArray)collection;
    }

    private IShellLinkW Link(JumpEntry entry, List<object> created)
    {
        var link = (IShellLinkW)new ShellLink();
        created.Add(link);
        link.SetPath(appPath);
        link.SetArguments(entry.Command.ToCommandLine());
        link.SetDescription(entry.Description);
        link.SetIconLocation(appPath, 0);
        var store = (IPropertyStore)link;
        var title = PropVariant.FromString(entry.Title);
        try
        {
            var key = PropertyKey.Title;
            store.SetValue(ref key, ref title);
            store.Commit();
        }
        finally
        {
            title.Clear();
        }

        return link;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;

        /// <summary>System.Title: the text a jump list shows for a link.</summary>
        public static PropertyKey Title => new() { FormatId = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), PropertyId = 2 };
    }

    /// <summary>A PROPVARIANT holding a VT_LPWSTR (24 bytes on 64-bit Windows; only the first fields are used).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        private const ushort VtLpwstr = 31;

        [FieldOffset(0)]
        private ushort _type;

        [FieldOffset(8)]
        private IntPtr _value;

        public static PropVariant FromString(string value) => new() { _type = VtLpwstr, _value = Marshal.StringToCoTaskMemUni(value) };

        public void Clear()
        {
            if (_value != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(_value);
                _value = IntPtr.Zero;
            }

            _type = 0;
        }
    }

    [ComImport]
    [Guid("77F10CF0-3DB5-4966-B520-B7C54FD35ED6")]
    [ClassInterface(ClassInterfaceType.None)]
    private class DestinationList;

    [ComImport]
    [Guid("2D3468C1-36A7-43B6-AC24-D3F02FD9607A")]
    [ClassInterface(ClassInterfaceType.None)]
    private class EnumerableObjectCollection;

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    [ClassInterface(ClassInterfaceType.None)]
    private class ShellLink;

    [ComImport]
    [Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);

        void BeginList(out uint minSlots, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);

        void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, IObjectArray items);

        void AppendKnownCategory(int category);

        void AddUserTasks(IObjectArray tasks);

        void CommitList();

        void GetRemovedDestinations(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);

        void DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? appId);

        void AbortList();
    }

    [ComImport]
    [Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);

        void GetAt(uint index, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object value);
    }

    [ComImport]
    [Guid("5632B1A4-E38A-400A-928A-D4CD63230295")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        void GetCount(out uint count);

        void GetAt(uint index, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object value);

        void AddObject([MarshalAs(UnmanagedType.Interface)] object value);

        void AddFromArray(IObjectArray source);

        void RemoveObjectAt(uint index);

        void Clear();
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int max, IntPtr findData, uint flags);

        void GetIDList(out IntPtr idList);

        void SetIDList(IntPtr idList);

        void GetDescription(IntPtr name, int max);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory(IntPtr dir, int max);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);

        void GetArguments(IntPtr args, int max);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);

        void GetHotkey(out ushort hotkey);

        void SetHotkey(ushort hotkey);

        void GetShowCmd(out int showCmd);

        void SetShowCmd(int showCmd);

        void GetIconLocation(IntPtr iconPath, int max, out int icon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);

        void Resolve(IntPtr hwnd, uint flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PropertyKey key);

        void GetValue(ref PropertyKey key, out PropVariant value);

        void SetValue(ref PropertyKey key, ref PropVariant value);

        void Commit();
    }
}
