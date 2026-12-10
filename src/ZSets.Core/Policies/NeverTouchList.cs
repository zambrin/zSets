namespace ZSets.Core.Policies;

/// <summary>Why a process is on the built-in never-touch list.</summary>
public enum NeverTouchCategory
{
    /// <summary>Kernel and session-critical Windows processes.</summary>
    WindowsCore,
    /// <summary>Audio, compositor and input: steering them causes crackle, stutter or input lag.</summary>
    AudioVideoInput,
    /// <summary>User-mode driver hosts and peripheral software (mice, keyboards, headsets, RGB).</summary>
    DriversAndPeripherals,
    /// <summary>Anti-cheat processes and services (ADR-0005).</summary>
    AntiCheat,
    /// <summary>
    /// Game platform clients the game calls synchronously (Steam). Confining them to the E-cores stalls game frames
    /// (lab, 2026-12-10). They are never moved to the background; inside the game chain they may join the game's side
    /// (ADR-0014).
    /// </summary>
    GameClients,
    /// <summary>Measurement tools: steering them would skew the numbers.</summary>
    Measurement,
    /// <summary>zSets itself.</summary>
    Self,
}

/// <summary>One built-in never-touch rule.</summary>
/// <param name="Pattern">Process name pattern (see <see cref="ProcessNamePattern"/>).</param>
/// <param name="Category">Why it is protected.</param>
public sealed record NeverTouchEntry(string Pattern, NeverTouchCategory Category);

/// <summary>
/// Processes no policy ever steers, whatever a profile says (ADR-0004, ADR-0011). Profiles can add names to it but can
/// never remove one. The game's own executables may not appear here either.
/// </summary>
public static class NeverTouchList
{
    /// <summary>The built-in entries.</summary>
    public static IReadOnlyList<NeverTouchEntry> BuiltIn { get; } =
    [
        // Windows core. Most of them deny a limited handle anyway; listing them keeps the plan honest.
        new("System", NeverTouchCategory.WindowsCore),
        new("Idle", NeverTouchCategory.WindowsCore),
        new("Secure System", NeverTouchCategory.WindowsCore),
        new("Registry", NeverTouchCategory.WindowsCore),
        new("Memory Compression", NeverTouchCategory.WindowsCore),
        new("smss", NeverTouchCategory.WindowsCore),
        new("csrss", NeverTouchCategory.WindowsCore),
        new("wininit", NeverTouchCategory.WindowsCore),
        new("winlogon", NeverTouchCategory.WindowsCore),
        new("services", NeverTouchCategory.WindowsCore),
        new("lsass", NeverTouchCategory.WindowsCore),
        new("LsaIso", NeverTouchCategory.WindowsCore),
        new("svchost", NeverTouchCategory.WindowsCore), // hosts Windows Audio, input and many driver services
        new("fontdrvhost", NeverTouchCategory.WindowsCore),
        new("MsMpEng", NeverTouchCategory.WindowsCore),

        // Audio, compositor and input.
        new("audiodg", NeverTouchCategory.AudioVideoInput),
        new("dwm", NeverTouchCategory.AudioVideoInput),
        new("ctfmon", NeverTouchCategory.AudioVideoInput),
        new("TextInputHost", NeverTouchCategory.AudioVideoInput),
        new("GameInput*", NeverTouchCategory.AudioVideoInput), // GameInput service: controller and keyboard input for games
        new("nvsphelper64", NeverTouchCategory.AudioVideoInput), // NVIDIA overlay/capture helper (FPS overlay, Reflex analyzer)
        new("NVIDIA Overlay", NeverTouchCategory.AudioVideoInput),
        new("gameoverlayui*", NeverTouchCategory.AudioVideoInput), // Steam overlay, draws inside the game
        new("XboxGameBar*", NeverTouchCategory.AudioVideoInput), // Game Bar overlay and widgets
        new("GameBar*", NeverTouchCategory.AudioVideoInput),

        // Game platform clients. CS2 stalled 20-55 ms per hitch when Steam ran only on the E-cores
        // (docs/research/2026-12-09-cs2-zsets-policies.md, findings 5 and 9).
        new("steam*", NeverTouchCategory.GameClients), // steam, steamwebhelper, steamservice

        // Driver hosts and peripheral software.
        new("WUDFHost", NeverTouchCategory.DriversAndPeripherals),
        new("NVDisplay.Container", NeverTouchCategory.DriversAndPeripherals),
        new("atiesrxx", NeverTouchCategory.DriversAndPeripherals),
        new("atieclxx", NeverTouchCategory.DriversAndPeripherals),
        new("RtkAudUService64", NeverTouchCategory.DriversAndPeripherals),
        new("lghub*", NeverTouchCategory.DriversAndPeripherals),
        new("Razer*", NeverTouchCategory.DriversAndPeripherals),
        new("Rz*", NeverTouchCategory.DriversAndPeripherals), // Razer services such as RzEngineMon
        new("FanControl", NeverTouchCategory.DriversAndPeripherals), // fan curves must keep reacting to load
        new("iCUE*", NeverTouchCategory.DriversAndPeripherals),
        new("Corsair*", NeverTouchCategory.DriversAndPeripherals),
        new("SteelSeries*", NeverTouchCategory.DriversAndPeripherals),

        // Anti-cheat.
        new("EasyAntiCheat*", NeverTouchCategory.AntiCheat),
        new("BEService*", NeverTouchCategory.AntiCheat),
        new("EAAntiCheat*", NeverTouchCategory.AntiCheat),
        new("vgc", NeverTouchCategory.AntiCheat),
        new("vgtray", NeverTouchCategory.AntiCheat),
        new("FACEIT*", NeverTouchCategory.AntiCheat),

        // Measurement.
        new("PresentMon*", NeverTouchCategory.Measurement),

        // zSets.
        new("zsets*", NeverTouchCategory.Self),
    ];

    /// <summary>
    /// Tells whether an entry still lets a process join the game's side when it is in the game chain. Only game
    /// clients do: every other entry protects the process from both sides.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <returns>True for <see cref="NeverTouchCategory.GameClients"/>.</returns>
    public static bool AllowsGameChain(NeverTouchEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Category == NeverTouchCategory.GameClients;
    }

    /// <summary>Finds the built-in entry that protects a process.</summary>
    /// <param name="processName">Process name.</param>
    /// <returns>The entry, or null when the process is not protected by the built-in list.</returns>
    public static NeverTouchEntry? Find(string processName) =>
        BuiltIn.FirstOrDefault(e => ProcessNamePattern.Matches(e.Pattern, processName));
}
