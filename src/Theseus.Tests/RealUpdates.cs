using System.Buffers.Binary;
using System.Text.Json;
using Theseus.Opener;

namespace Theseus.Tests;

/// <summary>
/// The numbers from the research, measured again on real mods: the most downloaded ones on Modrinth, with their real updates.
/// Only GitHub's computers can download those.
/// </summary>
internal static class RealUpdates
{
    private sealed record Version(string Mod, string Name, HashSet<string> Minecraft, HashSet<Ability> Own, List<LibraryAbilities> Libraries, HashSet<ulong> Shapes, string Url);

    // What exactly gives a mod an ability, so a person can judge whether it's really new.
    private static async Task<string> Why(HttpClient web, Version version, List<Ability> gained)
    {
        using var data = new MemoryStream(await web.GetByteArrayAsync(version.Url));
        var why = new List<string>();
        new JarWalker(new Limits(), _ => { }, piece =>
        {
            if (piece.Kind != PieceKind.Code || piece.Jar.Parent is not null || ClassFile.Read(piece.Data) is not { } code)
            {
                return;
            }

            foreach (var (uses, texts, word) in code.Uses.Select(u => (new[] { u }, Array.Empty<string>(), u)).Concat(code.Texts.Select(t => (Array.Empty<string>(), new[] { t }, '"' + t + '"'))))
            {
                var found = new HashSet<Ability>();
                Abilities.Find(new ClassFile { Name = code.Name, Texts = texts, UsedClasses = [], Calls = [], Uses = uses }, found);
                if (found.Overlaps(gained))
                {
                    why.Add($"{string.Join(" ", found)}: {code.Name}: {(word.Length > 120 ? word[..120] : word)}");
                }
            }
        }).Walk(data, "mod.jar");
        return string.Join("\n        ", why.Distinct().Take(12));
    }

    public static async Task Run(int mods, int versions)
    {
        Checks.Section("Real updates of real mods");
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("SergeantGriff/Theseus-tests");
        using var found = JsonDocument.Parse(await web.GetStringAsync($"https://api.modrinth.com/v2/search?limit={mods}&index=downloads&facets=[[\"project_type:mod\"],[\"categories:fabric\"]]"));
        var all = new List<List<Version>>();
        foreach (string mod in found.RootElement.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("slug").GetString()!))
        {
            using var list = JsonDocument.Parse(await web.GetStringAsync($"https://api.modrinth.com/v2/project/{mod}/version?loaders=[\"fabric\"]"));
            var files = list.RootElement.EnumerateArray().Where(v => v.GetProperty("version_type").GetString() == "release").OrderBy(v => v.GetProperty("date_published").GetDateTime()).TakeLast(versions)
                .Select(v => (Name: v.GetProperty("version_number").GetString()!, Minecraft: v.GetProperty("game_versions").EnumerateArray().Select(g => g.GetString()!).ToHashSet(), File: v.GetProperty("files").EnumerateArray().OrderByDescending(f => f.GetProperty("primary").GetBoolean()).First()))
                .Where(v => v.File.GetProperty("size").GetInt64() < 40 << 20).Select(v => (v.Name, v.Minecraft, Url: v.File.GetProperty("url").GetString()!)).ToList();
            var history = new List<Version>();
            foreach (var (name, minecraft, url) in files)
            {
                using var data = new MemoryStream(await web.GetByteArrayAsync(url));
                var seen = Look.At(data, "mod.jar").Portrait;
                byte[] bytes = seen.Shapes;
                history.Add(new Version(mod, name, minecraft, [.. seen.Own], [.. seen.Libraries], [.. Enumerable.Range(0, bytes.Length / 8).Select(i => BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(i * 8)))], url));
            }

            all.Add(history);
            await Task.Delay(300); // Modrinth allows 300 questions a minute
        }

        var changes = new HashSet<string>(); // the same change for several versions of Minecraft is one change
        int updates = 0, own = 0, library = 0, compared = 0, recognized = 0, pairs = 0, wrong = 0;
        foreach (var history in all)
        {
            var others = all.Where(h => h != history).SelectMany(h => h).SelectMany(v => v.Libraries).Select(l => l.Print).ToHashSet();
            for (int i = 1; i < history.Count; i++)
            {
                // An update is for the same Minecraft. Mods often come out for several at once.
                var after = history[i];
                if (history.Take(i).LastOrDefault(v => v.Minecraft.Overlaps(after.Minecraft)) is not { } before)
                {
                    continue;
                }

                updates++;
                var gained = after.Own.Except(before.Own).ToList();
                var could = before.Own.Concat(before.Libraries.SelectMany(l => l.Abilities)).ToHashSet();
                var packed = after.Libraries.Where(l => !others.Contains(l.Print) && l.Abilities.Any(a => !could.Contains(a))).ToList();
                own += gained.Count > 0 ? 1 : 0;
                library += packed.Count > 0 ? 1 : 0;
                if (gained.Count + packed.Count > 0)
                {
                    Console.WriteLine($"      {after.Mod} {before.Name} to {after.Name}: {string.Join(", ", gained)} {string.Join(", ", packed.Select(l => l.Name + ": " + string.Join(" ", l.Abilities.Where(a => !could.Contains(a)))))}");
                    changes.Add(after.Mod + ":" + string.Join(",", gained.Concat(packed.SelectMany(l => l.Abilities)).Distinct().Order()));
                    if (gained.Count > 0)
                    {
                        Console.WriteLine("        " + await Why(web, after, gained));
                    }
                }

                if (before.Shapes.Count >= 8 && after.Shapes.Count >= 8)
                {
                    compared++;
                    recognized += before.Shapes.Count(after.Shapes.Contains) >= 0.3 * Math.Min(before.Shapes.Count, after.Shapes.Count) ? 1 : 0;
                }
            }
        }

        var latest = all.Where(h => h.Count > 0).Select(h => h[^1]).ToList();
        foreach (var bad in latest)
        {
            foreach (var other in latest.Where(o => o != bad))
            {
                var typical = bad.Shapes.ToHashSet();
                typical.ExceptWith(latest.Where(l => l != bad && l != other).SelectMany(l => l.Shapes));
                if (typical.Count >= 8)
                {
                    pairs++;
                    wrong += typical.Count(other.Shapes.Contains) >= 0.3 * typical.Count ? 1 : 0;
                }
            }
        }

        Checks.That($"{updates} real updates of {all.Count} mods: {own} got a new ability in their own code, {library} through a library, and that's {changes.Count} different changes", updates >= 100 && changes.Count <= updates / 50.0);
        Checks.That($"Mod DNA recognized the next version {recognized} out of {compared} times", compared >= 80 && recognized >= 0.97 * compared);
        Checks.That($"and matched the wrong mod {wrong} times out of {pairs}", pairs >= 100 && wrong <= 0.005 * pairs);
    }
}
