using System.Globalization;

namespace ZSets.Core.Power;

/// <summary>One power setting: the subgroup it lives in and its own GUID, as <c>powercfg /query</c> shows them.</summary>
/// <param name="Subgroup">Subgroup GUID, for example <c>SUB_PROCESSOR</c>.</param>
/// <param name="Setting">Setting GUID.</param>
public readonly record struct PowerSettingId(Guid Subgroup, Guid Setting)
{
    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Subgroup}/{Setting}");
}

/// <summary>AC (plugged in) or DC (battery) value of a setting.</summary>
public enum PowerSource
{
    /// <summary>Plugged in.</summary>
    AC,
    /// <summary>On battery.</summary>
    DC,
}

/// <summary>A power setting zSets knows by its <c>powercfg</c> alias.</summary>
/// <param name="Alias">The <c>powercfg /aliases</c> name, for example <c>CPMINCORES1</c>.</param>
/// <param name="Id">Subgroup and setting GUIDs.</param>
/// <param name="Min">Smallest valid value.</param>
/// <param name="Max">Largest valid value.</param>
/// <param name="Description">What it does, in one line.</param>
public sealed record KnownPowerSetting(string Alias, PowerSettingId Id, uint Min, uint Max, string Description);

/// <summary>
/// The processor power settings a profile may change, by <c>powercfg</c> alias. On a hybrid CPU a setting without a
/// suffix applies to efficiency class 0 (E-cores) and the one ending in <c>1</c> to class 1 (P-cores). A profile may also
/// name any other setting as <c>subgroup-guid/setting-guid</c>.
/// </summary>
public static class PowerSettings
{
    /// <summary><c>SUB_PROCESSOR</c>: processor power management.</summary>
    public static readonly Guid ProcessorSubgroup = new("54533251-82be-4824-96c1-47b60b740d00");

    /// <summary>The stock Balanced plan (<c>SCHEME_BALANCED</c>), the fallback when the previous plan is gone.</summary>
    public static readonly Guid BalancedScheme = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    /// <summary>Settings known by alias.</summary>
    public static IReadOnlyList<KnownPowerSetting> Known { get; } =
    [
        Processor("CPMINCORES", "0cc5b647-c1df-4637-891a-dec35c318583", 0, 100, "Core parking: minimum % of class 0 (E) cores kept unparked"),
        Processor("CPMINCORES1", "0cc5b647-c1df-4637-891a-dec35c318584", 0, 100, "Core parking: minimum % of class 1 (P) cores kept unparked"),
        Processor("CPMAXCORES", "ea062031-0e34-4ff1-9b6d-eb1059334028", 0, 100, "Core parking: maximum % of class 0 (E) cores unparked"),
        Processor("CPMAXCORES1", "ea062031-0e34-4ff1-9b6d-eb1059334029", 0, 100, "Core parking: maximum % of class 1 (P) cores unparked"),
        Processor("PERFEPP", "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", 0, 100, "Energy performance preference, class 0 (0 = performance, 100 = efficiency)"),
        Processor("PERFEPP1", "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", 0, 100, "Energy performance preference, class 1"),
        Processor("PERFBOOSTMODE", "be337238-0d82-4146-a960-4f3749d470c7", 0, 6, "Turbo boost mode (0 disabled, 1 enabled, 2 aggressive, ...)"),
        Processor("PROCTHROTTLEMIN", "893dee8e-2bef-41e0-89c6-b55d0929964c", 0, 100, "Minimum processor state %, class 0"),
        Processor("PROCTHROTTLEMIN1", "893dee8e-2bef-41e0-89c6-b55d0929964d", 0, 100, "Minimum processor state %, class 1"),
        Processor("SCHEDPOLICY", "93b8b6dc-0698-4d1c-9ee4-0644e900c85d", 0, 5, "Heterogeneous thread scheduling policy (long-running threads)"),
        Processor("SHORTSCHEDPOLICY", "bae08b81-2d5e-4688-ad6a-13243356654b", 0, 5, "Heterogeneous short-running thread scheduling policy"),
        Processor("HETEROPOLICY", "7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5", 0, 4, "Heterogeneous policy in effect"),
        Processor("IDLEDISABLE", "5d76a2ca-e8c0-402f-a133-2158492d58ad", 0, 1, "Processor idle disable (1 = every logical processor stays in C0; experimental)"),
    ];

    /// <summary>
    /// Settings that may not help and have side effects (heat, power, lower boost clocks). A zSets power plan holds them
    /// only in its <c>experimental</c> block (ADR-0020).
    /// </summary>
    public static IReadOnlySet<PowerSettingId> Experimental { get; } =
        new HashSet<PowerSettingId>([Known.Single(k => k.Alias == "IDLEDISABLE").Id]);

    /// <summary>Finds a setting by alias (case ignored) or by <c>subgroup-guid/setting-guid</c>.</summary>
    /// <param name="key">Alias or GUID pair.</param>
    /// <param name="setting">The setting ID.</param>
    /// <param name="known">The known setting, when the key is an alias or matches one.</param>
    /// <returns>False when the key is neither.</returns>
    public static bool TryResolve(string key, out PowerSettingId setting, out KnownPowerSetting? known)
    {
        ArgumentNullException.ThrowIfNull(key);
        known = Known.FirstOrDefault(k => string.Equals(k.Alias, key.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known is not null)
        {
            setting = known.Id;
            return true;
        }

        var parts = key.Split('/');
        if (parts.Length == 2 && Guid.TryParse(parts[0], out var subgroup) && Guid.TryParse(parts[1], out var id))
        {
            setting = new PowerSettingId(subgroup, id);
            var found = setting;
            known = Known.FirstOrDefault(k => k.Id == found);
            return true;
        }

        setting = default;
        return false;
    }

    /// <summary>The alias of a setting, or its GUID pair when it has none.</summary>
    /// <param name="setting">The setting.</param>
    /// <returns>Text.</returns>
    public static string Name(PowerSettingId setting) => Known.FirstOrDefault(k => k.Id == setting)?.Alias ?? setting.ToString();

    private static KnownPowerSetting Processor(string alias, string guid, uint min, uint max, string description) =>
        new(alias, new PowerSettingId(ProcessorSubgroup, new Guid(guid)), min, max, description);
}
