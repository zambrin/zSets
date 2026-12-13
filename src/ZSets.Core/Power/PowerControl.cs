using ZSets.Core.Applying;

namespace ZSets.Core.Power;

/// <summary>
/// The power plan calls zSets needs (<c>powrprof.dll</c>). <c>ZSets.Win32.Win32PowerControl</c> implements it; tests use a
/// fake. <see cref="ControlStatus.Gone"/> means the plan or setting does not exist.
/// </summary>
public interface IPowerControl
{
    /// <summary>Reads the active plan (<c>PowerGetActiveScheme</c>).</summary>
    /// <returns>Its GUID.</returns>
    ControlResult<Guid> GetActiveScheme();

    /// <summary>Activates a plan (<c>PowerSetActiveScheme</c>).</summary>
    /// <param name="scheme">The plan.</param>
    /// <returns>The result.</returns>
    ControlResult SetActiveScheme(Guid scheme);

    /// <summary>Copies a plan to a new plan with the given GUID (<c>PowerDuplicateScheme</c>).</summary>
    /// <param name="source">The plan to copy.</param>
    /// <param name="destination">GUID of the new plan.</param>
    /// <returns>The result.</returns>
    ControlResult DuplicateScheme(Guid source, Guid destination);

    /// <summary>Deletes a plan (<c>PowerDeleteScheme</c>). Windows refuses to delete the active plan.</summary>
    /// <param name="scheme">The plan.</param>
    /// <returns>The result; <see cref="ControlStatus.Gone"/> when there is no such plan.</returns>
    ControlResult DeleteScheme(Guid scheme);

    /// <summary>Reads a plan's name (<c>PowerReadFriendlyName</c>).</summary>
    /// <param name="scheme">The plan.</param>
    /// <returns>The name; <see cref="ControlStatus.Gone"/> when there is no such plan.</returns>
    ControlResult<string> GetSchemeName(Guid scheme);

    /// <summary>Names a plan (<c>PowerWriteFriendlyName</c>).</summary>
    /// <param name="scheme">The plan.</param>
    /// <param name="name">The name.</param>
    /// <returns>The result.</returns>
    ControlResult SetSchemeName(Guid scheme, string name);

    /// <summary>Reads a setting of a plan (<c>PowerReadACValueIndex</c> / <c>PowerReadDCValueIndex</c>).</summary>
    /// <param name="scheme">The plan.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="source">AC or DC.</param>
    /// <returns>The value; <see cref="ControlStatus.Gone"/> when the setting does not exist on this machine.</returns>
    ControlResult<uint> ReadValue(Guid scheme, PowerSettingId setting, PowerSource source);

    /// <summary>Writes a setting of a plan (<c>PowerWriteACValueIndex</c> / <c>PowerWriteDCValueIndex</c>).</summary>
    /// <param name="scheme">The plan.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="source">AC or DC.</param>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    ControlResult WriteValue(Guid scheme, PowerSettingId setting, PowerSource source, uint value);

    /// <summary>Imports a <c>.pow</c> file (what <c>powercfg /export</c> writes) as a new plan (<c>PowerImportPowerScheme</c>).</summary>
    /// <param name="path">The file.</param>
    /// <param name="destination">GUID of the new plan.</param>
    /// <returns>The result; Failed with the Windows error when the file is not a plan.</returns>
    ControlResult ImportScheme(string path, Guid destination);

    /// <summary>Lists every setting a plan holds values for (<c>PowerEnumerate</c> over its subgroups).</summary>
    /// <param name="scheme">The plan.</param>
    /// <returns>The settings; <see cref="ControlStatus.Gone"/> when there is no such plan.</returns>
    ControlResult<IReadOnlyList<PowerSettingId>> ListSettings(Guid scheme);
}
