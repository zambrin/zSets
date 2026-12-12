using ZSets.Core.Applying;

namespace ZSets.Core.Display;

/// <summary>The registry values that control multiplane overlays (ADR-0018).</summary>
public enum MpoValue
{
    /// <summary><c>HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\DisableOverlays</c>: 1 turns MPO off on current builds. Read when the display driver starts.</summary>
    DisableOverlays,

    /// <summary><c>HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayTestMode</c>: 5 turned MPO off on older builds. Read when DWM starts.</summary>
    OverlayTestMode,

    /// <summary><c>HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayMinFPS</c>: 0 keeps low frame rate swap chains on overlay planes (documented by Microsoft).</summary>
    OverlayMinFps,
}

/// <summary>The MPO switch positions zSets offers.</summary>
public enum MpoMode
{
    /// <summary>None of the values set: Windows decides.</summary>
    Default,

    /// <summary>MPO on, and DWM keeps overlays at low frame rates (<c>OverlayMinFPS = 0</c>).</summary>
    LowFps,

    /// <summary>MPO off on old and new builds (<c>DisableOverlays = 1</c> and <c>OverlayTestMode = 5</c>).</summary>
    Off,
}

/// <summary>What the three values add up to.</summary>
public enum MpoState
{
    /// <summary>None set.</summary>
    Default,

    /// <summary>Only <c>OverlayMinFPS = 0</c>.</summary>
    LowFps,

    /// <summary>Exactly what <see cref="MpoMode.Off"/> writes.</summary>
    Off,

    /// <summary>Any other combination, such as a value set by another tool.</summary>
    Custom,
}

/// <summary>Where each value lives, and what each mode writes.</summary>
public static class MpoSettings
{
    /// <summary><c>OverlayTestMode</c> data that turns MPO off.</summary>
    public const uint OverlayTestModeOff = 5;

    /// <summary>All values, in the order they are written.</summary>
    public static IReadOnlyList<MpoValue> All { get; } = [MpoValue.DisableOverlays, MpoValue.OverlayTestMode, MpoValue.OverlayMinFps];

    /// <summary>The key under <c>HKEY_LOCAL_MACHINE</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Key path.</returns>
    public static string KeyPath(MpoValue value) => value switch
    {
        MpoValue.DisableOverlays => @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
        _ => @"SOFTWARE\Microsoft\Windows\Dwm",
    };

    /// <summary>The value name in the registry.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Name.</returns>
    public static string Name(MpoValue value) => value switch
    {
        MpoValue.DisableOverlays => "DisableOverlays",
        MpoValue.OverlayTestMode => "OverlayTestMode",
        _ => "OverlayMinFPS",
    };

    /// <summary>Full path for people: <c>HKLM\...\Name</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Text.</returns>
    public static string FullName(MpoValue value) => $@"HKLM\{KeyPath(value)}\{Name(value)}";

    /// <summary>What a mode writes: data per value, null = value deleted.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>One entry per value in <see cref="All"/>.</returns>
    public static IReadOnlyDictionary<MpoValue, uint?> Target(MpoMode mode) => mode switch
    {
        MpoMode.Off => new Dictionary<MpoValue, uint?>
        {
            [MpoValue.DisableOverlays] = 1,
            [MpoValue.OverlayTestMode] = OverlayTestModeOff,
            [MpoValue.OverlayMinFps] = null,
        },
        MpoMode.LowFps => new Dictionary<MpoValue, uint?>
        {
            [MpoValue.DisableOverlays] = null,
            [MpoValue.OverlayTestMode] = null,
            [MpoValue.OverlayMinFps] = 0,
        },
        _ => new Dictionary<MpoValue, uint?>
        {
            [MpoValue.DisableOverlays] = null,
            [MpoValue.OverlayTestMode] = null,
            [MpoValue.OverlayMinFps] = null,
        },
    };

    /// <summary>Names the state the values are in.</summary>
    /// <param name="current">Current data per value (null = absent; a missing key counts as absent).</param>
    /// <returns>The state.</returns>
    public static MpoState Classify(IReadOnlyDictionary<MpoValue, uint?> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        foreach (var (mode, state) in new[] { (MpoMode.Default, MpoState.Default), (MpoMode.LowFps, MpoState.LowFps), (MpoMode.Off, MpoState.Off) })
        {
            if (Target(mode).All(t => (current.TryGetValue(t.Key, out var v) ? v : null) == t.Value))
            {
                return state;
            }
        }

        return MpoState.Custom;
    }

    /// <summary>True when the values ask Windows to turn MPO off (either disable value, as Special K's launcher reads them).</summary>
    /// <param name="current">Current data per value.</param>
    /// <returns>True when MPO is asked off.</returns>
    public static bool AsksMpoOff(IReadOnlyDictionary<MpoValue, uint?> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return (current.TryGetValue(MpoValue.DisableOverlays, out var d) && d is not null and not 0)
            || (current.TryGetValue(MpoValue.OverlayTestMode, out var t) && t == OverlayTestModeOff);
    }

    /// <summary>Parses a mode name from the command line.</summary>
    /// <param name="text">default, lowfps or off (any case).</param>
    /// <param name="mode">The mode.</param>
    /// <returns>True when known.</returns>
    public static bool TryParseMode(string text, out MpoMode mode)
    {
        switch (text?.ToUpperInvariant())
        {
            case "DEFAULT":
                mode = MpoMode.Default;
                return true;
            case "LOWFPS" or "LOW-FPS":
                mode = MpoMode.LowFps;
                return true;
            case "OFF":
                mode = MpoMode.Off;
                return true;
            default:
                mode = MpoMode.Default;
                return false;
        }
    }
}

/// <summary>Reads and writes the MPO registry values. Writing needs an elevated process.</summary>
public interface IMpoRegistry
{
    /// <summary>Reads a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Its DWORD data, or null when the value (or its key) does not exist.</returns>
    ControlResult<uint?> Read(MpoValue value);

    /// <summary>Writes a DWORD.</summary>
    /// <param name="value">The value.</param>
    /// <param name="data">Data.</param>
    /// <returns>The result.</returns>
    ControlResult Write(MpoValue value, uint data);

    /// <summary>Deletes a value; deleting one that does not exist succeeds.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    ControlResult Delete(MpoValue value);
}
