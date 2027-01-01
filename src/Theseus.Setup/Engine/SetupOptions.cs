using System;
using System.Linq;

namespace Theseus.Setup.Engine;

/// <summary>What the installer asks Theseus. A test compares these with the names that Theseus knows.</summary>
internal static class Questions
{
    public const string Stop = "stop", Setup = "setup", SelfTest = "test", FullScan = "scan.full", Status = "status", DeleteHeld = "held.delete";
}

/// <summary>What was chosen before an install.</summary>
internal sealed class SetupOptions
{
    /// <summary>A newer Theseus over an older one. The user's settings stay, so nothing in here is asked.</summary>
    public bool KeepSettings { get; set; }
    public string VirusTotalKey { get; set; } = "";
    public string CurseForgeKey { get; set; } = "";
    public bool StartWithWindows { get; set; } = true;
    public bool HoldNewMods { get; set; } = true;
    public bool Desktop { get; set; }
    public bool AntivirusException { get; set; }

    /// <summary>The user says that they added it in another antivirus.</summary>
    public bool ExceptionByHand { get; set; }

    public string Json => $"{{\"virusTotalKey\":{Quote(VirusTotalKey)},\"curseForgeKey\":{Quote(CurseForgeKey)},\"startWithWindows\":{(StartWithWindows ? "true" : "false")},\"holdNewMods\":{(HoldNewMods ? "true" : "false")}}}";

    internal static string Quote(string text) => "\"" + string.Concat(text.Select(c => c is '"' or '\\' ? "\\" + c : c is < ' ' or > '~' ? $"\\u{(int)c:x4}" : c.ToString())) + "\"";
}

/// <summary>What happens to the things Theseus was holding.</summary>
internal sealed class UninstallOptions
{
    public bool KeepQuarantine { get; set; }
    public bool DeleteHeld { get; set; }
    public bool KeepBackups { get; set; } = true;

    public string Arguments => $"/uninstall /quiet /quarantine {(KeepQuarantine ? "keep" : "delete")} /held {(DeleteHeld ? "delete" : "keep")} /backups {(KeepBackups ? "keep" : "delete")}";

    public static UninstallOptions From(string[] args)
    {
        string Value(string name) => Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at && at + 1 < args.Length ? args[at + 1].ToLowerInvariant() : "";
        return new UninstallOptions { KeepQuarantine = Value("/quarantine") == "keep", DeleteHeld = Value("/held") == "delete", KeepBackups = Value("/backups") != "delete" };
    }
}
