using Theseus.Core.Scanning;

namespace Theseus.Core.Guarding;

/// <summary>One exact file that Theseus knows, wherever its copies are.</summary>
public sealed class KnownMod
{
    public required ScanRecord Record { get; set; }

    /// <summary>False for a normal program in Downloads. Null while nobody has looked.</summary>
    public bool? IsMod { get; set; }

    /// <summary>It was in the mods folder before Theseus was. Those are never held.</summary>
    public bool WasHereBefore { get; set; }

    /// <summary>It passed once, or the user trusts it. From then on only something serious takes it out again.</summary>
    public bool Accepted { get; set; }

    /// <summary>The user lets it in before its scans are done. Its scans still go on.</summary>
    public bool LetIn { get; set; }

    /// <summary>The user plays without it while it's being scanned.</summary>
    public bool PlayWithout { get; set; }

    /// <summary>When it came in, and whether it took the place of another version.</summary>
    public DateTime? Added { get; set; }
    public bool IsUpdate { get; set; }

    /// <summary>The last time Minecraft started with it.</summary>
    public DateTime? Ran { get; set; }

    /// <summary>When all its scans were last finished.</summary>
    public DateTime? Scanned { get; set; }

    /// <summary>What a re-check still has to do. The earlier answers count until the new ones come.</summary>
    public bool ReadAgain { get; set; }
    public bool AskVirusTotalAgain { get; set; }

    /// <summary>New scanning rules are being tried on it, before any new mod.</summary>
    public bool OnTrial { get; set; }
    public bool AskModrinthAgain { get; set; }

    /// <summary>What the History page last said about its result.</summary>
    public string Written { get; set; } = "";

    /// <summary>What the last notification about it said, so the same news never comes twice.</summary>
    public string Told { get; set; } = "";

    public bool Rechecking => ReadAgain || AskVirusTotalAgain || AskModrinthAgain;
}

/// <summary>A file as it was when its fingerprint was taken.</summary>
public sealed record SeenFile(string Sha256, long Size, long Changed);

/// <summary>Everything Theseus remembers about mods. It's saved and sealed.</summary>
public sealed class Memory
{
    /// <summary>By SHA-256.</summary>
    public Dictionary<string, KnownMod> Mods { get; set; } = [];

    /// <summary>By full path.</summary>
    public Dictionary<string, SeenFile> Files { get; set => field = new(value, StringComparer.OrdinalIgnoreCase); } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The folders that were looked through once. What was in them then was there before Theseus.</summary>
    public List<string> KnownFolders { get; set; } = [];

    /// <summary>Every mod that was there before Theseus was scanned.</summary>
    public bool FirstScanDone { get; set; }

    public List<Notice> Notices { get; set; } = [];

    /// <summary>New mods that can't be opened, and that the user plays with anyway. By full path.</summary>
    public List<string> PlayAnyway { get; set; } = [];

    public DateTime? LastFullScan { get; set; }

    /// <summary>The scanning rules that the mods were last read with.</summary>
    public string RulesVersion { get; set; } = "";

    /// <summary>Rules that can only warn, with the mods that were fine before and that the user still has to decide about.</summary>
    public Dictionary<string, List<string>> Trial { get; set; } = [];
}

public enum NoticeKind
{
    DangerousBlocked,
    DangerousRan,

    /// <summary>One Scan Method flagged it, and it's in.</summary>
    Suspicious,

    /// <summary>It's kept out until the user chooses.</summary>
    SuspiciousHeld,

    /// <summary>"Ask me first" or "Just tell me": it's dangerous and the user decides.</summary>
    DangerousFound,

    CannotScan,
    NewToVirusTotal,
    UnfamiliarSite,
    FakeSite,
    VirusTotalDown,
    KeyStopped,
    MinecraftStopped,
    ReadyToPlay,
    NoLongerFlagged,

    /// <summary>Another program stopped Theseus.</summary>
    TurnedOff,

    /// <summary>Theseus crashed and started again.</summary>
    Restarted,

    /// <summary>Another program changed something of Theseus, and Theseus put it back.</summary>
    Changed,

    /// <summary>Something blocks Theseus from the internet.</summary>
    InternetCutOff,

    /// <summary>The settings were damaged, and so was their copy, so these are the defaults.</summary>
    SettingsReset,

    /// <summary>An update can do something that the version before couldn't. It's kept out until the user chooses.</summary>
    NewAbility,

    /// <summary>Mods have newer versions.</summary>
    ModUpdates,

    /// <summary>Settings are different after a crash.</summary>
    SettingsChanged,

    /// <summary>Theseus, or a project it's built from, has a newer version.</summary>
    TheseusUpdates,

    /// <summary>Theseus installed its own new version by itself.</summary>
    TheseusUpdated
}

/// <summary>
/// Something the user has to hear about. A mod has one notice at most, which changes instead of a second one coming. The
/// notifications themselves are drawn by the window.
/// </summary>
public sealed class Notice
{
    /// <summary>What it's about: a mod's fingerprint, or a word for things that share one notice.</summary>
    public string Key { get; set; } = "";
    public NoticeKind Kind { get; set; }

    /// <summary>The fingerprints of the mods it's about.</summary>
    public List<string> Mods { get; set; } = [];
    public DateTime When { get; set; }

    /// <summary>The mod is still in use. It gets secured when Minecraft closes, and the user can close it right away.</summary>
    public bool WhenMinecraftCloses { get; set; }

    /// <summary>The mods folder of the game it's about, if it's about one.</summary>
    public string Folder { get; set; } = "";

    /// <summary>What else there is to say, such as which program turned Theseus off, and for how long.</summary>
    public Dictionary<string, string> Facts { get; set; } = [];
}
