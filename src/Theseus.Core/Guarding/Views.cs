using Theseus.Core.Updating;

namespace Theseus.Core.Guarding;

public enum ModRating
{
    Scanning, Clean, NewToVirusTotal, Trusted, Suspicious, CannotScan, Dangerous
}

/// <summary>What one Scan Method says about a mod.</summary>
/// <param name="Flagged">It found something.</param>
public sealed record MethodView(string Text, bool Flagged);

/// <summary>Everything the window shows about one mod.</summary>
public sealed record ModView
{
    public string Sha256 { get; init; } = "";
    public string Name { get; init; } = "";
    public string File { get; init; } = "";
    public string Path { get; init; } = "";

    /// <summary>The scanned folder it's in.</summary>
    public string Folder { get; init; } = "";
    public string Version { get; init; } = "";
    public ModRating Rating { get; init; }

    /// <summary>It can't load, and it waits for the user.</summary>
    public bool Held { get; init; }
    public bool KeptOut { get; init; }
    public Scanning.HoldReason Why { get; init; }

    /// <summary>The reasons, the heaviest first.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];
    public string Threat { get; init; } = "";
    public string ThreatDoes { get; init; } = "";
    public string ThreatMayHaveDone { get; init; } = "";

    /// <summary>How many of the Scan Methods flagged it.</summary>
    public int Methods { get; init; }
    public MethodView Scanner { get; init; } = new("", false);
    public MethodView Modrinth { get; init; } = new("", false);
    public int EnginesFlagged { get; init; }

    /// <summary>0 when VirusTotal hasn't seen it. Null while it wasn't asked.</summary>
    public int? Engines { get; init; }
    public string CameFrom { get; init; } = "";
    public string ImitatedSite { get; init; } = "";
    public DateTime? Added { get; init; }
    public bool IsUpdate { get; init; }
    public bool Ran { get; init; }
    public DateTime? LastScan { get; init; }
    public ModUpdate? Update { get; init; }
    public string OldId { get; init; } = "";
    public string OldVersion { get; init; } = "";
    public string ModId { get; init; } = "";
}

/// <summary>A mod in Quarantine, for the window.</summary>
public sealed record QuarantineView(string Id, string Name, DateTime When, bool Ran, bool NoLongerFlagged, ModView Mod, IReadOnlyList<string> NeededBy);

/// <summary>A scan that the user can follow.</summary>
public sealed record ScanView
{
    /// <summary>Empty when nothing is being scanned.</summary>
    public string Kind { get; init; } = "";
    public bool Paused { get; init; }
    public int All { get; init; }
    public int Done { get; init; }
    public string Current { get; init; } = "";
    public int? SecondsLeft { get; init; }
    public int Clean { get; init; }
    public int Suspicious { get; init; }
    public int Dangerous { get; init; }

    /// <summary>The ones that were flagged, or all of them.</summary>
    public IReadOnlyList<ModView> Results { get; init; } = [];
}

/// <summary>A file that the user asked Theseus to scan.</summary>
/// <param name="Problem">Why it can't be scanned, in plain words.</param>
/// <param name="Mod">Null while nobody has read it.</param>
public sealed record AskedView(string Path, string Problem, ModView? Mod);

/// <summary>What the window needs while Minecraft waits for a scan.</summary>
/// <param name="Mods">The new mods that aren't done.</param>
/// <param name="HasOld">Theseus has the old version of every one of them.</param>
/// <param name="Closed">The names of new mods that can't be opened, because another program uses them.</param>
public sealed record WaitView(IReadOnlyList<ModView> Mods, int? SecondsLeft, double Progress, bool HasOld, bool FirstScan, IReadOnlyList<string>? Closed = null);
