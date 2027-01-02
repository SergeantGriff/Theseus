using System.Text.Json.Serialization;

namespace Theseus.Core.Updating;

public enum UpdateStep
{
    /// <summary>There's a newer version.</summary>
    Offered,

    /// <summary>The new version is here, and it's being scanned.</summary>
    Scanning,

    /// <summary>It passed every scan, and waits until Minecraft is closed.</summary>
    Ready,

    /// <summary>Something was wrong with it, so the version that's there stays.</summary>
    Stopped
}

/// <summary>A newer version of one mod that's in a mods folder.</summary>
public sealed class ModUpdate
{
    /// <summary>The mod that's there now.</summary>
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Name { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    /// <summary>Null for a mod from CurseForge, which only has a page.</summary>
    public ModVersion? Version { get; set; }

    /// <summary>The mod's page on CurseForge.</summary>
    public string Page { get; set; } = "";

    public UpdateStep Step { get; set; }

    /// <summary>It gets installed: the user clicked "Update", or Theseus does it by itself.</summary>
    public bool Wanted { get; set; }
    public bool ByUser { get; set; }

    /// <summary>Why it was stopped, in plain words.</summary>
    public string Problem { get; set; } = "";

    /// <summary>The fingerprint of the new version, once it's here.</summary>
    public string NewSha256 { get; set; } = "";

    /// <summary>The name of the new version's file in Theseus's own folder.</summary>
    public string File { get; set; } = "";

    /// <summary>The paths of the mods that only go together with this one.</summary>
    public List<string> With { get; set; } = [];

    /// <summary>The user was told about it.</summary>
    public bool Told { get; set; }

    [JsonIgnore]
    public string NewPath => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, Version!.FileName);
}

/// <summary>The version of a mod from before its last update, with the settings it had.</summary>
public sealed class OldVersion
{
    public string Id { get; set; } = "";

    /// <summary>The name it had in its mods folder.</summary>
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public List<string> ModIds { get; set; } = [];
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";

    /// <summary>The Modrinth version that took its place.</summary>
    public string ReplacedBy { get; set; } = "";
    public DateTime When { get; set; }
}

/// <summary>One mod that gets swapped for another version.</summary>
public sealed class Swap
{
    public string Old { get; set; } = "";
    public string OldSha256 { get; set; } = "";
    public string New { get; set; } = "";
    public string NewSha256 { get; set; } = "";

    /// <summary>The new version in Theseus's own folder.</summary>
    public string From { get; set; } = "";

    /// <summary>Where the old version gets saved.</summary>
    public OldVersion Save { get; set; } = new();

    /// <summary>The saved settings that get put back with it, when going back.</summary>
    public string Settings { get; set; } = "";

    [JsonIgnore]
    public string Coming => New + ".theseus-new.disabled";

    [JsonIgnore]
    public string Going => Old + ".theseus-old.disabled";
}

public enum SwapStep
{
    /// <summary>The old ones get saved and the new ones copied. Nothing changed for Minecraft yet.</summary>
    Preparing,

    /// <summary>Everything is ready, so it gets finished whatever happens.</summary>
    Swapping,

    /// <summary>It couldn't be finished, so everything goes back to how it was.</summary>
    GoingBack,

    /// <summary>Only leftovers have to go.</summary>
    Cleaning
}

/// <summary>Mods that get swapped together. It's written down before anything moves.</summary>
public sealed class SwapJob
{
    public SwapStep Step { get; set; }
    public List<Swap> Mods { get; set; } = [];
    public bool IsGoingBack { get; set; }

    /// <summary>Since when its folder is gone.</summary>
    public DateTime? Away { get; set; }
}

public sealed class UpdateList
{
    public List<ModUpdate> Updates { get; set; } = [];
    public List<OldVersion> Old { get; set; } = [];
    public SwapJob? Job { get; set; }
    public DateTime? Checked { get; set; }

    /// <summary>Modrinth versions the user doesn't want. They never come by themselves again.</summary>
    public List<string> Skipped { get; set; } = [];
}
