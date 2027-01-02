using System.Security.Cryptography;
using System.Text.Json;
using Theseus.Core.Online;
using Theseus.Core.Storage;

namespace Theseus.Core.Updating;

/// <summary>What was asked for, so the next start can see whether it worked.</summary>
public sealed class UpdateNote
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    /// <summary>Nobody asked for it, so the user hears about it afterwards.</summary>
    public bool ByItself { get; set; }
}

/// <summary>
/// Updates Theseus itself: gets the installer of the newest version from its own GitHub page, compares its fingerprint, and lets
/// it do the rest. The installer keeps the old version until the new one runs and has passed its test.
/// </summary>
public sealed class SelfUpdate(Web web, string folder, byte[] key, Action<string> log, string? version = null)
{
    private const long Most = 400L << 20;

    private readonly string _now = version ?? Product.Version;

    private SealedTable<UpdateNote> Note => new(Path.Combine(folder, "note.txt"), key);

    /// <summary>The update that ended with this start, once <see cref="HowItWent"/> looked. Null when there wasn't one.</summary>
    public UpdateNote? Ended { get; private set; }

    public string Installer => Path.Combine(folder, "Theseus-Setup.exe");

    public string Log => Path.Combine(folder, "setup.log");

    /// <summary>How the file is called on the page of a version.</summary>
    public static string FileOf(string version) => $"Theseus-Setup-{version}.exe";

    /// <summary>Downloads and checks the newest installer. Returns its version, or throws with what to tell the user.</summary>
    /// <param name="versionOf">The version that's written in a program file.</param>
    public async Task<string> Get(Func<string, string> versionOf, CancellationToken stop, bool byItself = false)
    {
        var page = await web.Ask(new Uri($"https://api.github.com/repos/{Parts.Own}/releases/latest"), stop: stop).ConfigureAwait(false);
        if (page.Code != 200)
        {
            throw new InvalidOperationException("GitHub isn't responding. Try again later.");
        }

        var (tag, size, print) = Read(page.Body) ?? throw new InvalidOperationException("The new version's page isn't complete, so Theseus didn't install it.");
        string next = tag.TrimStart('v');
        if (!Version.TryParse(next, out var to) || !Version.TryParse(_now, out var from) || to <= from)
        {
            throw new InvalidOperationException("Theseus is up to date.");
        }

        Directory.CreateDirectory(folder);
        string half = Installer + ".part";
        try
        {
            log($"downloading Theseus {next}");
            if (!await web.Download(new Uri($"https://github.com/{Parts.Own}/releases/download/{tag}/{FileOf(next)}"), half, size, stop).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The download didn't finish. Nothing was changed. Try again later.");
            }

            string real;
            using (var file = File.OpenRead(half))
            {
                real = Convert.ToHexStringLower(SHA256.HashData(file));
            }

            // The fingerprint is the one that GitHub worked out. The version inside must be the promised one, so an old installer
            // under a new name is no use to anyone.
            if (real != print || !Version.TryParse(versionOf(half), out var inside) || inside != to)
            {
                throw new InvalidOperationException("The download isn't the real file, so Theseus didn't install it. Nothing was changed.");
            }

            File.Move(half, Installer, overwrite: true);
        }
        finally
        {
            File.Delete(half);
        }

        Note.Change(new UpdateNote { From = _now, To = next, ByItself = byItself });
        return next;
    }

    // Everything on the page is checked. The address isn't taken from it at all.
    private static (string Tag, long Size, string Print)? Read(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            string tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
            if (tag.Length is 0 or > 20 || !tag.TrimStart('v').All(c => char.IsAsciiDigit(c) || c == '.') || json.RootElement.GetProperty("draft").GetBoolean() || json.RootElement.GetProperty("prerelease").GetBoolean())
            {
                return null;
            }

            foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() == FileOf(tag.TrimStart('v')))
                {
                    long size = asset.GetProperty("size").GetInt64();
                    string print = asset.GetProperty("digest").GetString() ?? "";
                    return size is > 0 and <= Most && print.Length == 71 && print.StartsWith("sha256:", StringComparison.Ordinal) && print[7..].All(char.IsAsciiHexDigit) ? (tag, size, print[7..].ToLowerInvariant()) : null;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // Not a page that Theseus can read.
        }

        return null;
    }

    /// <summary>At the start: what became of the update that was asked for. Empty when it worked or when there wasn't one.</summary>
    public string HowItWent()
    {
        if (!File.Exists(Path.Combine(folder, "note.txt")))
        {
            return "";
        }

        var note = Note.Data;
        Ended = note.To.Length > 0 ? note : null;
        if (note.To.Length == 0 || (Version.TryParse(note.To, out var to) && Version.TryParse(_now, out var now) && to == now))
        {
            log($"updated from {note.From} to {_now}");
            return "";
        }

        log($"the update to {note.To} didn't work, and {_now} came back. {(File.Exists(Log) ? File.ReadAllText(Log) : "There's no log of it.")}");
        return $"Theseus {note.To} didn't start, so your old version came back. Everything works like before.";
    }

    /// <summary>The installer is still running for a moment after it started the new version. Says whether everything is gone.</summary>
    public bool CleanUp()
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
