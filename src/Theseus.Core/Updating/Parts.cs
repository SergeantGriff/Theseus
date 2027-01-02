using System.Text.Json;
using Theseus.Core.Online;
using Theseus.Core.Storage;

namespace Theseus.Core.Updating;

/// <summary>A project that Theseus is built from.</summary>
/// <param name="Name">How the Built from page calls it.</param>
/// <param name="Use">What it's for, in a few words.</param>
/// <param name="License">The name of its license file.</param>
/// <param name="Repository">Where it is on GitHub.</param>
/// <param name="Version">The release or the commit that's in Theseus.</param>
/// <param name="IsCommit">Without releases, the newest commit counts.</param>
public sealed record Part(string Name, string Use, string License, string Repository, string Version, bool IsCommit);

/// <param name="Newest">What GitHub has now. Empty while nobody has looked.</param>
public sealed record PartView(Part Part, string Newest, bool HasUpdate);

public sealed class PartsList
{
    public DateTime? Checked { get; set; }

    /// <summary>By repository.</summary>
    public Dictionary<string, string> Newest { get; set; } = [];

    /// <summary>The user said "Later", or was already told about these.</summary>
    public DateTime? Later { get; set; }
    public List<string> Told { get; set; } = [];

    /// <summary>The last time that Theseus tried to update itself without being asked.</summary>
    public DateTime? Tried { get; set; }

    /// <summary>A version that was installed and didn't start here. It's only tried again when the user asks.</summary>
    public string CameBack { get; set; } = "";
}

/// <summary>Asks GitHub once a day whether Theseus and the projects it's built from have newer versions. It never installs anything.</summary>
public sealed class Parts(Web web, SealedTable<PartsList> table, TimeProvider? clock = null)
{
    public static readonly IReadOnlyList<Part> All =
    [
        new("Rempart", "The base of the program", "rempart-gpl3", "Mitras310/Rempart", "de787ed", true),
        new("Minecraft Mod Malware Checker", "Theseus scanner", "mod-checker", "Eabusham2/Minecraft-mod-malware-checker", "65a9871", true),
        new("jNeedle", "Known malware patterns", "jneedle", "KosmX/jneedle", "b8d3ed1", true),
        new("jSus", "What malware tries to steal", "jsus", "NeRdTheNed/jSus", "090cbef", true),
        new("nekodetector", "Known malware patterns", "nekodetector", "MCRcortex/nekodetector", "", true),
        new("simplewall", "Small parts of the code", "simplewall-gpl3", "henrypp/simplewall", "", false),
        new("Node.js", "Runs the scanner", "node", "nodejs/node", "v26.15.1", false),
        new("Minecraft Font", "The text in Theseus", "minecraft-font", "IdreesInc/Minecraft-Font", "", false)
    ];

    /// <summary>Theseus itself.</summary>
    public const string Own = "SergeantGriff/Theseus";

    private readonly SemaphoreSlim _one = new(1, 1);

    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public DateTime? Checked => table.Data.Checked;

    public bool IsDue => table.Data.Checked is not { } last || (Now - last).Duration() > TimeSpan.FromDays(1);

    /// <summary>The newest version of Theseus, when it's newer than this one.</summary>
    public string NewTheseus => table.Data.Newest.GetValueOrDefault(Own) is { Length: > 0 } tag && Version.TryParse(tag.TrimStart('v'), out var next) && Version.TryParse(Product.Version, out var now) && next > now ? tag.TrimStart('v') : "";

    /// <summary>The version that Theseus may install by itself now, or nothing: not one that didn't start here before, and one try a day.</summary>
    public string Next => NewTheseus is { Length: > 0 } next && next != table.Data.CameBack && (table.Data.Tried is not { } last || (Now - last).Duration() > TimeSpan.FromDays(1)) ? next : "";

    public void Tried()
    {
        table.Data.Tried = Now;
        table.Save();
    }

    public void CameBack(string version)
    {
        table.Data.CameBack = version;
        table.Save();
    }

    public IReadOnlyList<PartView> Views() => [.. All.Select(p =>
    {
        string newest = table.Data.Newest.GetValueOrDefault(p.Repository, "");
        string mine = p.Version.Length > 0 ? p.Version : table.Data.Newest.GetValueOrDefault("first:" + p.Repository, newest);
        return new PartView(p, newest, newest.Length > 0 && !(p.IsCommit ? newest.StartsWith(mine, StringComparison.Ordinal) : newest == mine));
    })];

    /// <summary>False when GitHub didn't answer.</summary>
    public async Task<bool> Look(CancellationToken stop)
    {
        await _one.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            bool any = false;
            foreach (var (repository, commit) in All.Select(p => (p.Repository, p.IsCommit)).Append((Own, false)))
            {
                var answer = await web.Ask(new Uri($"https://api.github.com/repos/{repository}/{(commit ? "commits?per_page=1" : "releases/latest")}"), stop: stop).ConfigureAwait(false);
                any |= answer.Code is 200 or 404;
                if (answer.Code == 200 && Newest(answer.Body, commit) is { } newest)
                {
                    table.Data.Newest[repository] = newest;
                    table.Data.Newest.TryAdd("first:" + repository, newest); // for a part without a version of its own in Theseus
                }
            }

            if (any)
            {
                table.Data.Checked = Now;
                table.Save();
            }

            return any;
        }
        finally
        {
            _one.Release();
        }
    }

    private static string? Newest(string body, bool commit)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            string? found = commit ? json.RootElement[0].GetProperty("sha").GetString() : json.RootElement.GetProperty("tag_name").GetString();
            return found is { Length: > 0 and <= 60 } && found.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? found : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    // While Theseus updates itself, its own new version is no news, unless that didn't work.
    private List<(string Name, string Key)> Open(bool updatesItself)
    {
        var open = Views().Where(v => v.HasUpdate).Select(v => (v.Part.Name, v.Part.Repository + " " + v.Newest)).ToList();
        if (NewTheseus.Length > 0 && (!updatesItself || NewTheseus == table.Data.CameBack))
        {
            open.Insert(0, ("Theseus", Own + " " + NewTheseus));
        }

        return open;
    }

    /// <summary>The names of what has an update and wasn't brought up yet. Empty while the user said "Later".</summary>
    public IReadOnlyList<string> News(bool updatesItself = false)
    {
        if (table.Data.Later is { } later && Now < later)
        {
            return [];
        }

        var open = Open(updatesItself);
        return open.Exists(o => !table.Data.Told.Contains(o.Key)) ? [.. open.Select(o => o.Name)] : [];
    }

    /// <summary>The user was told about everything that's open now.</summary>
    public void Told(bool updatesItself = false)
    {
        table.Data.Later = null;
        table.Data.Told = [.. Open(updatesItself).Select(o => o.Key)];
        table.Save();
    }

    /// <summary>"Later": brings it up again after 1, 3 or 7 days.</summary>
    public void Wait(int days)
    {
        table.Data.Later = Now.AddDays(Math.Clamp(days, 1, 7));
        table.Data.Told = [];
        table.Save();
    }

    /// <summary>"Save update details": a file for whoever updates the borrowed code.</summary>
    public string Details() => $"Theseus {Product.Version} is built from these projects. Checked {Checked:yyyy-MM-dd} (UTC).\n\n" + string.Join("\n", Views().Select(v =>
        $"{v.Part.Name}: {(v.HasUpdate ? "update ready" : "up to date")}\n  In Theseus: {(v.Part.Version.Length > 0 ? v.Part.Version : "no version of its own")}\n  Newest: {(v.Newest.Length > 0 ? v.Newest : "not known")}\n  https://github.com/{v.Part.Repository}{(v is { HasUpdate: true, Part.Version.Length: > 0 } ? $"/compare/{v.Part.Version}...{v.Newest}" : "")}\n"));
}
