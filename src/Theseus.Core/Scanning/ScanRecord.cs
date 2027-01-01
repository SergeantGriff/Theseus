using System.Text.Json.Serialization;

namespace Theseus.Core.Scanning;

/// <summary>How far a question to a website or to the mod opener got.</summary>
public enum Answer
{
    /// <summary>Not asked yet.</summary>
    None,

    /// <summary>It knows the file.</summary>
    Known,

    /// <summary>It works, and it has never seen the file.</summary>
    NeverSeen,

    /// <summary>It didn't answer.</summary>
    Down,

    /// <summary>The daily limit is used up.</summary>
    LimitReached,

    /// <summary>It didn't accept the key.</summary>
    BadKey
}

public enum ReadState { NotYet, Read, FailedOnce, CannotRead }

/// <summary>
/// Everything Theseus knows about one exact file. It belongs to the file's fingerprint, not to its name, so a changed file
/// always starts over with an empty record.
/// </summary>
public sealed class ScanRecord
{
    public required string Sha256 { get; init; }
    public string Sha512 { get; set; } = "";
    public uint CurseForgePrint { get; set; }
    public long Size { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public List<string> ModIds { get; set; } = [];

    /// <summary>Every mod ID that this file brings along, with the ones packed inside it.</summary>
    public List<string> Gives { get; set; } = [];

    /// <summary>The mod IDs it can't work without.</summary>
    public List<string> Needs { get; set; } = [];

    // Theseus scanner
    public ReadState Read { get; set; }
    public string ReadProblem { get; set; } = "";
    public string CheckerLevel { get; set; } = "";
    public string CheckerLabel { get; set; } = "";
    public string CheckerWhy { get; set; } = "";
    public int CheckerScore { get; set; }
    public List<string> CheckerFound { get; set; } = [];
    public List<Flag> OwnFlags { get; set; } = [];

    /// <summary>It matches malware that's already known, by its own servers, names or files.</summary>
    public bool KnownMalware { get; set; }

    /// <summary>Its name, as the mod itself says.</summary>
    public string Title { get; set; } = "";

    /// <summary>Its version, as the mod itself says.</summary>
    public string Version { get; set; } = "";

    /// <summary>What its own code can do. Null when nobody has looked.</summary>
    public List<string>? Abilities { get; set; }

    /// <summary>What the libraries packed inside it can do.</summary>
    public List<Library> Libraries { get; set; } = [];

    /// <summary>The websites its own code names.</summary>
    public List<string> Hosts { get; set; } = [];

    /// <summary>What it can do that no earlier version the user had could do. Set when it's an update of a mod that's here.</summary>
    public NewAbilities? New { get; set; }

    /// <summary>The name of a mod from Quarantine whose code looks the same.</summary>
    public string LooksLike { get; set; } = "";

    /// <summary>The shape of its code, 8 bytes for each method. Kept in a file of its own.</summary>
    [JsonIgnore]
    public byte[] Shapes { get; set; } = [];

    // VirusTotal
    public Answer VirusTotal { get; set; }
    public int EnginesFlagged { get; set; }
    public int Engines { get; set; }

    // Modrinth records
    public Answer Modrinth { get; set; }
    public Answer CurseForge { get; set; }
    public string ModrinthNote { get; set; } = "";
    public bool Imposter { get; set; }

    // Where it came from, from the note Windows attaches to downloads
    public string SiteName { get; set; } = "";
    public SiteStanding Site { get; set; }
    public string ImitatedSite { get; set; } = "";

    /// <summary>Set when the user trusted this exact file: the flags it had that day.</summary>
    public Trust? Trusted { get; set; }

    /// <summary>A copy to work on while something else may read this one.</summary>
    public ScanRecord Copy() => (ScanRecord)MemberwiseClone();

    [JsonIgnore]
    public bool CameFromCurseForge => CurseForge == Answer.Known || Sites.IsCurseForge(SiteName);
}

/// <summary>A library packed inside a mod that has any of the abilities.</summary>
/// <param name="Name">Its ID or its file name.</param>
/// <param name="Print">The fingerprint of its code.</param>
public sealed record Library(string Name, string Print, IReadOnlyList<string> Abilities);

/// <summary>What an update can do and the version before it couldn't.</summary>
/// <param name="Abilities">In its own code.</param>
/// <param name="Hosts">The websites that are new too.</param>
/// <param name="Before">The version the user had.</param>
public sealed record NewAbilities(IReadOnlyList<string> Abilities, IReadOnlyList<string> Hosts, string Before)
{
    /// <summary>Came with a library packed inside it.</summary>
    public IReadOnlyList<Library> Libraries { get; init; } = [];
}

/// <summary>What the user accepted by trusting a mod. Only something new can bring it up again.</summary>
/// <param name="When">The day it was trusted.</param>
/// <param name="Accepted">What was flagged that day, and how heavily.</param>
/// <param name="EnginesFlagged">How many VirusTotal engines flagged it that day.</param>
public sealed record Trust(DateTime When, IReadOnlyDictionary<string, int> Accepted, int EnginesFlagged);
