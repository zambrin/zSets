using System.Security;
using Microsoft.Win32;
using ZSets.Core.Applying;
using ZSets.Core.Display;

namespace ZSets.Win32;

/// <summary><see cref="IMpoRegistry"/> on the real 64-bit registry. Writes need an elevated process.</summary>
public sealed class Win32MpoRegistry : IMpoRegistry
{
    private const int ErrorAccessDenied = 5;

    /// <inheritdoc />
    public ControlResult<uint?> Read(MpoValue value)
    {
        try
        {
            using var key = Open(value, writable: false);
            return key?.GetValue(MpoSettings.Name(value)) switch
            {
                int dword => new(ControlStatus.Ok, unchecked((uint)dword)),
                null => new(ControlStatus.Ok, null),
                _ => new(ControlStatus.Failed, null, 13), // ERROR_INVALID_DATA: not a DWORD
            };
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return new(ControlStatus.AccessDenied, null, ErrorAccessDenied);
        }
    }

    /// <inheritdoc />
    public ControlResult Write(MpoValue value, uint data) => Change(value, key =>
        key.SetValue(MpoSettings.Name(value), unchecked((int)data), RegistryValueKind.DWord));

    /// <inheritdoc />
    public ControlResult Delete(MpoValue value) => Change(value, key =>
        key.DeleteValue(MpoSettings.Name(value), throwOnMissingValue: false));

    private static ControlResult Change(MpoValue value, Action<RegistryKey> change)
    {
        try
        {
            using var key = Open(value, writable: true);
            if (key is null)
            {
                return new(ControlStatus.Gone, 2);
            }

            change(key);
            return ControlResult.Ok;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return new(ControlStatus.AccessDenied, ErrorAccessDenied);
        }
        catch (IOException ex)
        {
            return new(ControlStatus.Failed, ex.HResult & 0xFFFF);
        }
    }

    private static RegistryKey? Open(MpoValue value, bool writable)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return hklm.OpenSubKey(MpoSettings.KeyPath(value), writable);
    }
}
