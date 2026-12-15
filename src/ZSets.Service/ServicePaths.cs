using System.Security.AccessControl;
using System.Security.Principal;

namespace ZSets.Service;

/// <summary>
/// Where the service keeps its state: <c>%ProgramData%\zSets</c>. Only SYSTEM and administrators can write there, so
/// a standard user cannot change what the LocalSystem service applies except through its pipe (ADR-0016).
/// </summary>
public static class ServicePaths
{
    /// <summary>Name of the Windows service.</summary>
    public const string ServiceName = "zSets";

    /// <summary>The state folder.</summary>
    public static string Home { get; } = Environment.GetEnvironmentVariable("ZSETS_SERVICE_HOME") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "zSets");

    /// <summary>The settings file.</summary>
    public static string Config => Path.Combine(Home, "service.json");

    /// <summary>The service's undo journal (separate from the CLI's, which lives in the user's profile).</summary>
    public static string Journal => Path.Combine(Home, "journal.json");

    /// <summary>Undo journal of the Process Sets rules (ADR-0019), kept apart from the game session's.</summary>
    public static string ProcessSetsJournal => Path.Combine(Home, "process-sets.journal.json");

    /// <summary>Log files, one per day.</summary>
    public static string Logs => Path.Combine(Home, "logs");

    /// <summary>Journal of the shared session power plan (ADR-0020).</summary>
    public static string PowerJournal => Path.Combine(Home, "power.journal.json");

    /// <summary>The activity the app shows (ADR-0017), JSON lines.</summary>
    public static string Activity => Path.Combine(Home, "activity.jsonl");

    /// <summary>Saved zSets power plans, written only by the service (ADR-0020).</summary>
    public static string PowerPlans => Path.Combine(Home, "power-plans");

    /// <summary>Extra profile files the service may use, by file name without <c>.json</c>.</summary>
    public static string Profiles => Path.Combine(Home, "profiles");

    /// <summary>Where <c>zsets service install</c> copies zsets.exe: under Program Files, not writable by users.</summary>
    public static string InstallFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "zSets");

    /// <summary>
    /// Creates the state folders and gives them a protected ACL: SYSTEM and Administrators full control, Users read.
    /// Safe to call again; needs SYSTEM or an elevated administrator.
    /// </summary>
    public static void EnsureHome()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));

        var home = new DirectoryInfo(Home);
        if (!home.Exists)
        {
            home.Create(security);
        }
        else
        {
            home.SetAccessControl(security);
        }

        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Profiles);
    }
}
