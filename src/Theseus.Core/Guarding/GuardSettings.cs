using Theseus.Core.Scanning;

namespace Theseus.Core.Guarding;

public enum HoldNewMods
{
    Off,

    /// <summary>Waits for the Theseus scanner and Modrinth, but not for VirusTotal.</summary>
    UntilScanned,

    UntilAllScansFinish
}

public enum WhenDangerous
{
    /// <summary>Secures it, then tells the user.</summary>
    Automatic,

    /// <summary>Holds it so it can't load, and waits for an answer.</summary>
    AskMeFirst,

    /// <summary>Leaves it in place and warns the user.</summary>
    JustTellMe
}

/// <summary>What Theseus does with mods and with Minecraft. The defaults protect without any setup.</summary>
public sealed record GuardSettings
{
    public ScanSettings Scan { get; init; } = new();
    public HoldNewMods Hold { get; init; } = HoldNewMods.UntilAllScansFinish;
    public WhenDangerous WhenDangerous { get; init; } = WhenDangerous.Automatic;
    public bool BlockDuringScan { get; init; } = true;

    /// <summary>How many VirusTotal engines close a running game. Null means "Ask me first".</summary>
    public int? CloseAt { get; init; } = 5;

    /// <summary>How long after its last scan a mod is asked about again. Null means never.</summary>
    public TimeSpan? RecheckAfter { get; init; } = TimeSpan.FromDays(7);

    public IReadOnlyList<string> ModsFolders { get; init; } = [];
    public IReadOnlyList<string> DownloadFolders { get; init; } = [];
}
