using Theseus.Core.Backups;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;

namespace Theseus.Core.Settings;

public enum Recheck
{
    Off, EveryDay, EveryWeek, EveryMonth
}

public enum OtherPacks
{
    Off, AskMe, ScanAll
}

public enum TextSize
{
    Small, Normal, Large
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

    /// <summary>"modrinth.com" or "curseforge.com", when the user took it off the list.</summary>
    public List<string> RemovedSites { get; init; } = [];

    // Scan
    public List<string> ModsFolders { get; init; } = [];
    public List<string> DownloadFolders { get; init; } = [];
    public Recheck Recheck { get; init; } = Recheck.EveryWeek;
    public OtherPacks FindPacks { get; init; } = OtherPacks.Off;

    /// <summary>Modpacks of other apps that the user doesn't want scanned.</summary>
    public List<string> IgnoredPacks { get; init; } = [];

    // Mods
    public WhenDangerous WhenDangerous { get; init; } = WhenDangerous.Automatic;
    public AutoUpdate AutoUpdate { get; init; } = AutoUpdate.AskMeFirst;

    /// <summary>In days: 0, 1, 3, 7 or 14.</summary>
    public int WaitBeforeUpdating { get; init => field = Math.Clamp(value, 0, 14); } = 3;
    public bool KeepOldVersions { get; init; } = true;

    // Backups
    public bool BackUpAutomatically { get; init; } = true;
    public IfSettingsChanged IfSettingsChanged { get; init; } = IfSettingsChanged.AskMeFirst;

    // Performance
    public bool AdjustByItself { get; init; } = true;
    public bool SaveUsage { get; init; } = true;

    // Settings
    public bool LightTheme { get; init; }
    public string Color { get; init; } = Gold;
    public TextSize TextSize { get; init; } = TextSize.Normal;

    /// <summary>A font file that the user picked. Empty is the built-in one.</summary>
    public string MainFont { get; init; } = "";
    public string CountFont { get; init; } = "";

    /// <summary>In seconds: 15, 30, 45 or 60. 0 is until closed.</summary>
    public int MildTimer { get; init => field = value is 0 or 15 or 30 or 45 or 60 ? value : 45; } = 45;
    public bool Sound { get; init; } = true;
    public bool TellModUpdates { get; init; } = true;
    public bool TellTheseusUpdates { get; init; } = true;
    public bool StartWithWindows { get; init; } = true;

    /// <summary>"Update Theseus": Automatic. Otherwise it's "Ask me first".</summary>
    public bool UpdatesItself { get; init; }
    public bool AskBeforeLowering { get; init; } = true;
    public bool KeepLogs { get; init; } = true;

    public const string Gold = "#FABA28";

    /// <summary>"Back to recommended" on the Protection page. Everything else stays.</summary>
    public AppSettings WithRecommendedProtection()
    {
        var first = new AppSettings();
        return this with
        {
            UseTheseusScanner = true, UseVirusTotal = true, UseModrinth = true, Strictness = first.Strictness, Hold = first.Hold, BlockDuringScan = true, CloseAt = first.CloseAt,
            SelfProtection = true, Firewall = true, TrustedSites = [], RemovedSites = [], WhenDangerous = first.WhenDangerous
        };
    }

    public GuardSettings ForGuarding() => new()
    {
        Scan = new ScanSettings { UseTheseusScanner = UseTheseusScanner, UseVirusTotal = UseVirusTotal, UseModrinth = UseModrinth, Strictness = Strictness, TrustedSites = TrustedSites, RemovedSites = RemovedSites },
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
            || Less(next.TrustedSites, TrustedSites) || Less(RemovedSites, next.RemovedSites)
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

    /// <summary>The day each trusted site was added.</summary>
    public Dictionary<string, DateTime> SiteDates { get; set; } = [];

    /// <summary>It's paused until the PC restarts, and this is the start it was paused in.</summary>
    public string PausedInBoot { get; set; } = "";
}
