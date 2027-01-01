using Theseus.Core.Backups;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;

namespace Theseus.Core.Settings;

public enum Recheck
{
    Off, EveryDay, EveryWeek, EveryMonth
}

/// <summary>Every setting that the service follows. The defaults protect without any setup.</summary>
public sealed record AppSettings
{
    // Protection
    public bool UseTheseusScanner { get; init; } = true;
    public bool UseVirusTotal { get; init; } = true;
    public bool UseModrinth { get; init; } = true;
    public int Strictness { get; init => field = Math.Clamp(value, 1, 7); } = 4;
    public HoldNewMods Hold { get; init; } = HoldNewMods.UntilAllScansFinish;
    public bool BlockDuringScan { get; init; } = true;

    /// <summary>3, 5 or 7 flags. Null is "Ask me first".</summary>
    public int? CloseAt { get; init; } = 5;
    public bool SelfProtection { get; init; } = true;
    public bool Firewall { get; init; } = true;
    public List<string> TrustedSites { get; init; } = [];

    // Scan
    public List<string> ModsFolders { get; init; } = [];
    public List<string> DownloadFolders { get; init; } = [];
    public Recheck Recheck { get; init; } = Recheck.EveryWeek;

    // Mods
    public WhenDangerous WhenDangerous { get; init; } = WhenDangerous.Automatic;
    public AutoUpdate AutoUpdate { get; init; } = AutoUpdate.AskMeFirst;

    /// <summary>In days: 0, 1, 3, 7 or 14.</summary>
    public int WaitBeforeUpdating { get; init => field = Math.Clamp(value, 0, 14); } = 3;
    public bool KeepOldVersions { get; init; } = true;

    // Backups
    public bool BackUpAutomatically { get; init; } = true;
    public IfSettingsChanged IfSettingsChanged { get; init; } = IfSettingsChanged.AskMeFirst;

    // Settings
    public bool StartWithWindows { get; init; } = true;
    public bool AskBeforeLowering { get; init; } = true;
    public bool KeepLogs { get; init; } = true;

    public GuardSettings ForGuarding() => new()
    {
        Scan = new ScanSettings { UseTheseusScanner = UseTheseusScanner, UseVirusTotal = UseVirusTotal, UseModrinth = UseModrinth, Strictness = Strictness, TrustedSites = TrustedSites },
        Hold = Hold,
        WhenDangerous = WhenDangerous,
        BlockDuringScan = BlockDuringScan,
        CloseAt = CloseAt,
        RecheckAfter = Recheck switch { Recheck.EveryDay => TimeSpan.FromDays(1), Recheck.EveryWeek => TimeSpan.FromDays(7), Recheck.EveryMonth => TimeSpan.FromDays(30), _ => null },
        AutoUpdate = AutoUpdate,
        WaitBeforeUpdating = TimeSpan.FromDays(WaitBeforeUpdating),
        KeepOldVersions = KeepOldVersions,
        ModsFolders = ModsFolders,
        DownloadFolders = DownloadFolders
    };

    /// <summary>
    /// Whether changing to these settings protects less than now. Then Windows asks the user first. This is the "Approval"
    /// column of the blueprint's table.
    /// </summary>
    public bool Lowers(AppSettings next)
    {
        bool Off(bool now, bool then) => now && !then;
        bool Less(IEnumerable<string> now, IEnumerable<string> then) => now.Except(then, StringComparer.OrdinalIgnoreCase).Any();
        return Off(UseTheseusScanner, next.UseTheseusScanner) || Off(UseVirusTotal, next.UseVirusTotal) || Off(UseModrinth, next.UseModrinth)
            || next.Strictness > Strictness
            || next.Hold < Hold
            || Off(BlockDuringScan, next.BlockDuringScan)
            || (next.CloseAt ?? int.MaxValue) > (CloseAt ?? int.MaxValue)
            || Off(SelfProtection, next.SelfProtection) || Off(Firewall, next.Firewall)
            || Less(next.TrustedSites, TrustedSites)
            || Less(ModsFolders, next.ModsFolders) || Less(DownloadFolders, next.DownloadFolders)
            || (Recheck != Recheck.Off && next.Recheck == Recheck.Off)
            || next.WhenDangerous > WhenDangerous
            || Off(StartWithWindows, next.StartWithWindows) || Off(AskBeforeLowering, next.AskBeforeLowering);
    }
}

/// <summary>What Theseus has to remember besides the settings that the user sees.</summary>
public sealed class SavedState
{
    /// <summary>The Windows number (SID) of the user it works for.</summary>
    public string Owner { get; set; } = "";

    /// <summary>The folders to scan were found once. From then on the user decides, also when they remove every one.</summary>
    public bool FoldersChosen { get; set; }

    /// <summary>The keys for VirusTotal and CurseForge, locked with this PC's own key.</summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    /// <summary>Protection is paused until then.</summary>
    public DateTime? PausedUntil { get; set; }

    /// <summary>It's paused until the PC restarts, and this is the start it was paused in.</summary>
    public string PausedInBoot { get; set; } = "";
}
