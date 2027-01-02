using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Theseus.Core.Windows;

namespace Theseus.Core.Backups;

/// <summary>
/// One text file for an AI chatbot, with the crash report, the logs and the settings that changed. The user's name, logins and
/// server addresses are left out.
/// </summary>
public static partial class CrashPack
{
    private const int MostOfOne = 400_000;

    [GeneratedRegex(@"(?<=Setting user: )[^\r\n]+|(?<=--username[ ,]{1,9})[^\s,\]]+|(?<=\b(?:Player|LocalPlayer|ClientPlayerEntity|ServerPlayer|ServerPlayerEntity|EntityPlayerSP|class_\d+)\[')[^'\r\n]+(?=')|\b\w{3,16}(?= (?:joined the game|left the game|lost connection|logged in with entity))|(?<=UUID of player )\S+", RegexOptions.IgnoreCase)]
    private static partial Regex PlayerPlaces();

    [GeneratedRegex(@"\b[0-9a-f]{8}-?[0-9a-f]{4}-?[1-5][0-9a-f]{3}-?[0-9a-f]{4}-?[0-9a-f]{12}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Uuid();

    [GeneratedRegex(@"\beyJ[\w\-]{5,}(?:\.[\w\-]*){0,2}|\b(?:gh[pousr]_|github_pat_|mfa\.|xox[a-z]-|sk-)[\w\-]{10,}|\b[\w\-]{24,28}\.[\w\-]{6}\.[\w\-]{27,}")]
    private static partial Regex KnownKeys();

    [GeneratedRegex(@"(?<name>(?:access|refresh|session|client|auth|api|private|secret|login|bearer|discord|bot)?[ _\-.]{0,3}(?:token|password|passwd|secret|api[ _\-]?key|session[ _\-]?id|authorization|xuid|client[ _\-]?id))(?<between>[""']?\s*(?:[:=,]|\bis\b)\s*(?:Bearer\s+)?[""']?|\s{1,9}(?=\S{20,}))(?<value>[^\s""',;\]\)}]+)", RegexOptions.IgnoreCase)]
    private static partial Regex NamedSecrets();

    [GeneratedRegex(@"[\w.+\-]{1,64}@[\w\-]+(?:\.[\w\-]+)+")]
    private static partial Regex Mail();

    [GeneratedRegex(@"(?<![\w.\-])(?:\d{1,3}\.){3}\d{1,3}(?::\d{1,5})?(?![\w.\-])")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<![\w:.])(?:[0-9a-f]{1,4}:){4,7}[0-9a-f]{1,4}(?![\w:])|(?<![\w:.])(?:[0-9a-f]{1,4}:){1,6}:(?:[0-9a-f]{1,4}:?){1,6}(?![\w:])", RegexOptions.IgnoreCase)]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"(?<=Connecting to |Connected to |Server brand.{0,40}from |Pinging |ServerAddress\{?|lastServer:|server address[:=] ?|--server[ ,]{1,9}|--quickPlayMultiplayer[ ,]{1,9})[^\s,\]}]+", RegexOptions.IgnoreCase)]
    private static partial Regex ServerPlaces();

    [GeneratedRegex(@"(?<=[\\/](?:Users|home|Documents and Settings)[\\/]+)[^\\/\r\n""':*?<>|]+", RegexOptions.IgnoreCase)]
    private static partial Regex HomeFolder();

    /// <summary>What to look for besides what always looks the same.</summary>
    public sealed record Private
    {
        /// <summary>The user's names in Windows and in Minecraft, and the PC's.</summary>
        public IReadOnlyList<string> Names { get; init; } = [];
        public IReadOnlyList<string> Servers { get; init; } = [];
    }

    /// <summary>Puts the file together.</summary>
    /// <param name="changes">Settings that are different from the last saved copy.</param>
    public static string Make(string game, IReadOnlyList<ChangedSetting> changes, IReadOnlyList<string> mods, Private known, DateTime now)
    {
        string? report = Newest(Path.Combine(game, "crash-reports"), "crash-*.txt"), java = Newest(game, "hs_err_pid*.log");
        string log = Text(Path.Combine(game, "logs", "latest.log"));
        var found = known with { Names = [.. known.Names, .. PlayerPlaces().Matches(log).Select(m => m.Value)], Servers = [.. known.Servers, .. ServersIn(SettingsFiles.Read(game, SettingsFiles.Servers) ?? [])] };
        var all = new StringBuilder();
        void Part(string title, string text)
        {
            if (text.Trim().Length > 0)
            {
                all.Append("===== ").Append(title).Append(" =====\n\n").Append(Clean(text, found).Trim()).Append("\n\n");
            }
        }

        all.Append("This is a crash pack from a Minecraft player. Please find out why the game crashed and explain how to fix it, in plain words.\n");
        all.Append("Made by Theseus on ").Append(now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" UTC. The player's name, logins and server addresses were left out.\n\n");
        Part("Crash report", report is null ? "There's no crash report." : Text(report));
        Part("Java's own crash report", java is null ? "" : Text(java));
        Part("Settings that changed since the last saved copy", string.Join("\n", changes.Take(500).Select(c => $"{c.File}: {SettingsKeeper.InWords(c)}{(c.Setting.Length > 0 ? $" ({c.Setting})" : "")}")));
        Part("Mods", string.Join("\n", mods));
        Part("The game's log", log);
        return all.ToString();
    }

    /// <summary>When a game last crashed, as far as its files tell, or else when it was last played.</summary>
    public static (bool Crashed, DateTime When) LastCrash(string game) => UserRights.Run(() =>
    {
        var crashes = new[] { Newest(Path.Combine(game, "crash-reports"), "crash-*.txt"), Newest(game, "hs_err_pid*.log") }.OfType<string>().Select(File.GetLastWriteTimeUtc).ToList();
        return crashes.Count > 0 ? (true, crashes.Max()) : (false, File.GetLastWriteTimeUtc(Path.Combine(game, "logs", "latest.log")));
    });

    /// <summary>Takes everything personal out of a text.</summary>
    public static string Clean(string text, Private known)
    {
        text = HomeFolder().Replace(text, "user");
        text = KnownKeys().Replace(text, "[login]");
        text = NamedSecrets().Replace(text, m => m.Groups["value"].Value.Length < 4 || m.Groups["value"].Value is "null" or "true" or "false" or "none" ? m.Value : m.Groups["name"].Value + m.Groups["between"].Value + "[login]");
        text = Mail().Replace(text, "[mail address]");
        text = ServerPlaces().Replace(text, "[server]");
        foreach (string server in known.Servers.SelectMany(s => new[] { s, s.Split(':')[0] }).Where(s => s.Length > 3).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(s => s.Length))
        {
            text = Whole(server).Replace(text, "[server]");
        }

        text = Ipv4().Replace(text, m => LooksLikeVersion(text, m.Index) ? m.Value : "[address]");
        text = Ipv6().Replace(text, "[address]");
        text = PlayerPlaces().Replace(text, "[player]");
        foreach (string name in known.Names.Select(n => n.Trim()).Where(n => n.Length > 2 && !Common.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length))
        {
            text = Whole(name).Replace(text, "[name]");
        }

        return Uuid().Replace(text, "[id]");
    }

    // A name that's also a normal word in every log would make the file useless, and says nothing about anybody.
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase) { "user", "player", "admin", "administrator", "minecraft", "java", "main", "client", "server", "windows", "default", "public", "the", "[player]" };

    private static Regex Whole(string word) => new(@"(?<![\p{L}\p{N}])" + Regex.Escape(word) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // "version 31.0.15.4601" is a graphics driver, not an address.
    private static bool LooksLikeVersion(string text, int at)
    {
        string before = text[Math.Max(0, at - 24)..at];
        return before.Contains("version", StringComparison.OrdinalIgnoreCase) || before.Contains("driver", StringComparison.OrdinalIgnoreCase) || before.EndsWith("NVIDIA ", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Newest(string folder, string pattern) => UserRights.Run(() => new DirectoryInfo(folder) is { Exists: true } f ? f.EnumerateFiles(pattern).MaxBy(x => x.LastWriteTimeUtc)?.FullName : null);

    // The start and the end of a very long file say the most.
    private static string Text(string path)
    {
        try
        {
            return UserRights.Run(() =>
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                string Read(long at, int size)
                {
                    file.Position = at;
                    var data = new byte[size];
                    return Encoding.UTF8.GetString(data, 0, file.ReadAtLeast(data, size, false));
                }

                return file.Length <= MostOfOne ? Read(0, (int)file.Length) : $"{Read(0, MostOfOne / 4)}\n\n[{(file.Length - MostOfOne) / 1024} KB left out here]\n\n{Read(file.Length - (MostOfOne * 3 / 4), MostOfOne * 3 / 4)}";
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>The addresses and names in Minecraft's server list. It's a small file of Minecraft's own kind, and only its texts matter.</summary>
    public static List<string> ServersIn(byte[] list)
    {
        // Each text is: 8, how long its name is, its name, how long it is, and the text itself.
        var found = new List<string>();
        for (int at = 0; at + 5 < list.Length; at++)
        {
            foreach (string name in new[] { "ip", "name" })
            {
                int start = at + 3 + name.Length;
                if (list[at] == 8 && list[at + 1] == 0 && list[at + 2] == name.Length && start + 2 <= list.Length && Encoding.ASCII.GetString(list, at + 3, name.Length) == name)
                {
                    int length = (list[start] << 8) | list[start + 1];
                    if (length > 0 && start + 2 + length <= list.Length)
                    {
                        string text = Encoding.UTF8.GetString(list, start + 2, length);
                        if (name == "ip" || !text.Equals("Minecraft Server", StringComparison.OrdinalIgnoreCase))
                        {
                            found.Add(text);
                        }
                    }
                }
            }
        }

        return found;
    }
}
