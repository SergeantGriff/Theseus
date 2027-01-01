namespace Theseus.Core.Scanning;

/// <summary>The settings that decide how a mod is judged. The defaults protect without any setup.</summary>
public sealed record ScanSettings
{
    public bool UseTheseusScanner { get; init; } = true;
    public bool UseVirusTotal { get; init; } = true;
    public bool UseModrinth { get; init; } = true;

    /// <summary>How many VirusTotal engines have to flag a mod before it's quarantined, from 1 to 7.</summary>
    public int Strictness { get; init => field = Math.Clamp(value, 1, 7); } = 4;

    /// <summary>Sites the user trusts, on top of Modrinth and CurseForge.</summary>
    public IReadOnlyList<string> TrustedSites { get; init; } = [];

    /// <summary>"modrinth.com" or "curseforge.com", when the user doesn't trust one of those any more.</summary>
    public IReadOnlyList<string> RemovedSites { get; init; } = [];
}
