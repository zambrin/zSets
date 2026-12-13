using System.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.System.Registry;
using ZSets.Core.Applying;
using ZSets.Core.Power;

namespace ZSets.Win32;

/// <summary>
/// <see cref="IPowerControl"/> on real Windows, through <c>powrprof.dll</c>. Every call works on the current user's view
/// of the power plans (no root power key). It never enables a privilege: access denied is reported, not worked around.
/// </summary>
public sealed unsafe class Win32PowerControl : IPowerControl
{
    private const int ErrorFileNotFound = 2;
    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorMoreData = 234;

    /// <inheritdoc />
    public ControlResult<Guid> GetActiveScheme()
    {
        Guid* active = null;
        var error = PInvoke.PowerGetActiveScheme(default, &active);
        if (error != WIN32_ERROR.ERROR_SUCCESS)
        {
            return new(Status((int)error), default, (int)error);
        }

        try
        {
            return new(ControlStatus.Ok, *active);
        }
        finally
        {
            PInvoke.LocalFree(new HLOCAL(active));
        }
    }

    /// <inheritdoc />
    public ControlResult SetActiveScheme(Guid scheme)
    {
        var error = (int)PInvoke.PowerSetActiveScheme(default, &scheme);

        // Windows answers either code for a plan that does not exist.
        return error == ErrorInvalidParameter ? new(ControlStatus.Gone, error) : Result(error);
    }

    /// <inheritdoc />
    public ControlResult DuplicateScheme(Guid source, Guid destination)
    {
        // A non-null destination pointer makes Windows use that GUID instead of allocating a new one.
        var target = &destination;
        return Result((int)PInvoke.PowerDuplicateScheme(default, &source, &target));
    }

    /// <inheritdoc />
    public ControlResult DeleteScheme(Guid scheme) => Result((int)PInvoke.PowerDeleteScheme(default, &scheme));

    /// <inheritdoc />
    public ControlResult<string> GetSchemeName(Guid scheme)
    {
        uint size = 0;
        var error = (int)PInvoke.PowerReadFriendlyName(default, &scheme, null, null, null, &size);
        if (error is not (0 or ErrorMoreData))
        {
            return new(Status(error), null, error);
        }

        var buffer = new byte[size];
        fixed (byte* bytes = buffer)
        {
            error = (int)PInvoke.PowerReadFriendlyName(default, &scheme, null, null, bytes, &size);
        }

        return error == 0
            ? new(ControlStatus.Ok, Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0'))
            : new(Status(error), null, error);
    }

    /// <inheritdoc />
    public ControlResult SetSchemeName(Guid scheme, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var buffer = Encoding.Unicode.GetBytes(name + "\0");
        fixed (byte* bytes = buffer)
        {
            return Result((int)PInvoke.PowerWriteFriendlyName(default, &scheme, null, null, bytes, (uint)buffer.Length));
        }
    }

    /// <inheritdoc />
    public ControlResult<uint> ReadValue(Guid scheme, PowerSettingId setting, PowerSource source)
    {
        var subgroup = setting.Subgroup;
        var id = setting.Setting;
        uint value = 0;
        var error = source == PowerSource.AC
            ? (int)PInvoke.PowerReadACValueIndex(default, &scheme, &subgroup, &id, &value)
            : (int)PInvoke.PowerReadDCValueIndex(default, &scheme, &subgroup, &id, &value);
        return error == 0 ? new(ControlStatus.Ok, value) : new(Status(error), default, error);
    }

    /// <inheritdoc />
    public ControlResult WriteValue(Guid scheme, PowerSettingId setting, PowerSource source, uint value)
    {
        var subgroup = setting.Subgroup;
        var id = setting.Setting;
        var error = source == PowerSource.AC
            ? (int)PInvoke.PowerWriteACValueIndex(default, &scheme, &subgroup, &id, value)
            : (int)PInvoke.PowerWriteDCValueIndex(default, &scheme, &subgroup, &id, value);
        return Result(error);
    }

    /// <inheritdoc />
    public ControlResult ImportScheme(string path, Guid destination)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // A non-null destination pointer makes Windows use that GUID, as with PowerDuplicateScheme.
        var target = &destination;
        fixed (char* file = path)
        {
            return Result((int)PInvoke.PowerImportPowerScheme(default, file, &target));
        }
    }

    /// <inheritdoc />
    public ControlResult<IReadOnlyList<PowerSettingId>> ListSettings(Guid scheme)
    {
        var settings = new List<PowerSettingId>();
        var subgroups = Enumerate(scheme, null, POWER_DATA_ACCESSOR.ACCESS_SUBGROUP, out var error);
        if (error != 0)
        {
            return new(Status(error), null, error);
        }

        foreach (var subgroup in subgroups)
        {
            var group = subgroup;
            foreach (var setting in Enumerate(scheme, &group, POWER_DATA_ACCESSOR.ACCESS_INDIVIDUAL_SETTING, out error))
            {
                settings.Add(new PowerSettingId(subgroup, setting));
            }

            if (error != 0)
            {
                return new(Status(error), null, error);
            }
        }

        return new(ControlStatus.Ok, settings);
    }

    private static List<Guid> Enumerate(Guid scheme, Guid* subgroup, POWER_DATA_ACCESSOR access, out int error)
    {
        const int ErrorNoMoreItems = 259;
        var found = new List<Guid>();
        for (uint index = 0; ; index++)
        {
            Guid item;
            var size = (uint)sizeof(Guid);
            error = (int)PInvoke.PowerEnumerate(default, &scheme, subgroup, access, index, (byte*)&item, &size);
            if (error == ErrorNoMoreItems)
            {
                error = 0;
                return found;
            }

            if (error != 0)
            {
                return found;
            }

            found.Add(item);
        }
    }

    private static ControlResult Result(int error) => error == 0 ? ControlResult.Ok : new(Status(error), error);

    private static ControlStatus Status(int error) => error switch
    {
        0 => ControlStatus.Ok,
        ErrorFileNotFound => ControlStatus.Gone,
        ErrorAccessDenied => ControlStatus.AccessDenied,
        _ => ControlStatus.Failed,
    };
}
