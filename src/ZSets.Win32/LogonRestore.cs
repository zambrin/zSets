using Microsoft.Win32;

namespace ZSets.Win32;

/// <summary>
/// A safety net for a session power plan left behind by a reboot or a killed zsets (ADR-0015): while a power plan entry
/// is in the journal, the current user's <c>RunOnce</c> key runs <c>zsets restore</c> at the next logon. Windows removes a
/// <c>RunOnce</c> value before running it; zsets removes it itself once the journal is empty.
/// </summary>
public static class LogonRestore
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";

    /// <summary>The <c>RunOnce</c> value name.</summary>
    public const string ValueName = "zSets restore";

    /// <summary>Registers <c>zsets restore</c> for the next logon. Failures are returned, not thrown.</summary>
    /// <returns>Null on success, otherwise the reason.</returns>
    public static string? Register()
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            return "the path of zsets.exe is unknown";
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
            key.SetValue(ValueName, $"\"{exe}\" restore", RegistryValueKind.String);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return ex.Message;
        }
    }

    /// <summary>Removes the registration, if any. Failures are ignored: a stray run of <c>zsets restore</c> is harmless.</summary>
    public static void Unregister()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // Nothing to do: the value runs zsets restore once, which finds nothing to undo.
        }
    }

    /// <summary>True when the registration exists.</summary>
    /// <returns>True or false.</returns>
    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return key?.GetValue(ValueName) is not null;
    }
}
