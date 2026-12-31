using System.Diagnostics;
using Theseus.Core.Guarding;
using Theseus.Core.Opening;

namespace Theseus.Tests;

/// <summary>Stage 3: Theseus running by itself, with Windows telling it when a folder changes.</summary>
internal static class RealTimeTests
{
    private static async Task While(TestPc pc, Func<Task> test)
    {
        pc.RealTime = true;
        pc.Start();
        using var stop = new CancellationTokenSource();
        using var watch = new FolderWatch(pc.Keeper.LookNow);
        pc.Keeper.Stepped += () => watch.Watch(pc.Settings.ModsFolders, pc.Settings.DownloadFolders);
        var running = Task.Run(() => pc.Keeper.Run(stop.Token));
        try
        {
            await Until(() => pc.Keeper.Show((m, _, _) => m.FirstScanDone), 10);
            await test();
        }
        finally
        {
            await stop.CancelAsync();
            await running;
        }
    }

    private static async Task<bool> Until(Func<bool> done, double seconds)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; await Task.Delay(25))
        {
            if (done())
            {
                return true;
            }
        }

        return done();
    }

    public static async Task Run(string work)
    {
        Checks.Section("Running by itself");
        using var pc = new TestPc(work, installed: false);
        await While(pc, async () =>
        {
            pc.Reader.Go.Reset();
            var clock = Stopwatch.StartNew();
            pc.Put("a.jar", "a good mod");
            bool held = await Until(() => pc.InMods.SequenceEqual(["a.jar.disabled"]), 10);
            var time = clock.Elapsed;
            Checks.That($"a new mod is held {time.TotalSeconds:0.0} seconds after it comes in", held && time.TotalSeconds < 5, pc.State);
            pc.Reader.Go.Set();
            Checks.That("and goes back by itself", await Until(() => pc.InMods.SequenceEqual(["a.jar"]), 10), pc.State);
            pc.Put("bad.jar", "DANGEROUS", pc.Downloads);
            Checks.That("a dangerous one in Downloads is locked up", await Until(() => pc.InDownloads.Length == 0 && pc.InQuarantine is [{ Stage: QuarantineStage.Kept }], 10), pc.State);

            await Task.Delay(3000);
            using var me = Process.GetCurrentProcess();
            var before = me.TotalProcessorTime;
            clock.Restart();
            await Task.Delay(10000);
            me.Refresh();
            double used = (me.TotalProcessorTime - before) / clock.Elapsed / Environment.ProcessorCount * 100;
            Checks.That($"doing nothing costs {used:0.00}% of the processor", used < 0.5);
        });
    }

    /// <summary>Real mods, with their real names and sizes, go through holding and back. The scan itself is a pretend one.</summary>
    public static void RealMods(string work, string folder)
    {
        Checks.Section("Holding real mods");
        var before = Directory.GetFiles(folder, "*.jar").ToDictionary(f => Path.GetFileName(f)!, ModFile.Sha256Of);
        using var pc = new TestPc(work);
        pc.Settings = pc.Settings with { Scan = pc.Settings.Scan with { UseVirusTotal = false } };
        foreach (string mod in Directory.GetFiles(folder, "*.jar"))
        {
            File.Copy(mod, Path.Combine(pc.Mods, Path.GetFileName(mod)));
            File.SetAttributes(Path.Combine(pc.Mods, Path.GetFileName(mod)), FileAttributes.Normal);
        }

        pc.VirusTotalCode = 503;
        pc.ModrinthCode = 503;
        pc.Run(4);
        Checks.That($"all {before.Count} are held", pc.Held.Length == before.Count && pc.InMods.All(f => f.EndsWith(".disabled", StringComparison.Ordinal)), pc.Held.Length.ToString());
        pc.ModrinthCode = 200;
        pc.Clock.Now += TimeSpan.FromMinutes(6);
        pc.Run((before.Count * 2) + 10);
        int same = before.Count(b => File.Exists(Path.Combine(pc.Mods, b.Key)) && ModFile.Sha256Of(Path.Combine(pc.Mods, b.Key)) == b.Value);
        Checks.That($"{same} of {before.Count} came back under their own names, unchanged", same == before.Count && pc.InMods.Length == before.Count, pc.InMods.Length.ToString());
        var clock = Stopwatch.StartNew();
        var answer = pc.Keeper.MayStart(pc.Mods);
        Checks.That($"making sure that none was changed takes {clock.Elapsed.TotalMilliseconds:0} ms when Minecraft starts", answer.Allowed && answer.Loaded.Count == before.Values.Distinct().Count());
    }

    /// <summary>The whole way, with the real mod opener in its locked box and the harmless fakes.</summary>
    public static async Task Fakes(string work, string fakes, ModOpener opener)
    {
        Checks.Section("The whole way, with the fake bad mods");
        var expected = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(fakes, "expected.json")))!;
        var chosen = expected.Where(e => e.Key.EndsWith(".jar", StringComparison.Ordinal)).GroupBy(e => e.Value).ToDictionary(g => g.Key, g => g.Take(2).Select(e => e.Key).ToList());
        using var pc = new TestPc(work, installed: false) { RealReader = opener };
        pc.Settings = pc.Settings with { Scan = pc.Settings.Scan with { UseVirusTotal = false } }; // its limit of 4 a minute would take a while
        await While(pc, async () =>
        {
            var clock = Stopwatch.StartNew();
            foreach (string name in chosen.Values.SelectMany(n => n))
            {
                File.Copy(Path.Combine(fakes, name), Path.Combine(pc.Mods, name));
            }

            string pack = expected.First(e => e.Key.EndsWith(".mrpack", StringComparison.Ordinal) && e.Value == "Quarantine").Key;
            File.Copy(Path.Combine(fakes, pack), Path.Combine(pc.Downloads, pack));
            int bad = chosen["Quarantine"].Count + 1, here = chosen.Values.Sum(n => n.Count) - bad + 1;
            bool done = await Until(() => pc.InQuarantine.Count(q => q.Stage == QuarantineStage.Kept) == bad && pc.Keeper.Show((m, _, _) => m.Mods.Values.Count(x => x.Scanned is not null)) == here + bad, 120);
            string[] left = [.. chosen.Where(c => c.Key != "Quarantine").SelectMany(c => c.Value.Select(n => n + (c.Key == "Hold" ? ".disabled" : "")))];
            Checks.That($"{bad} dangerous ones are locked up, and the others are where they belong, in {clock.Elapsed.TotalSeconds:0} seconds", done && pc.InMods.SequenceEqual(left.Order(StringComparer.Ordinal)) && pc.InDownloads.Length == 0, pc.State);
        });
    }
}
