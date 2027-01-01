using System.Diagnostics;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Updating;

namespace Theseus.Tests;

/// <summary>Stage 6: mod updates, and old versions. The first part is the 29 checks that the prototype passed.</summary>
internal static class UpdateTests
{
    private const string Old = "gives=lamp v=1.0 the old lamp", New = "gives=lamp v=2.0 the new lamp, which is brighter", Name = "lamp-1.0.jar", NewName = "lamp-2.0.jar";

    private static readonly GuardSettings Quick = new() { Scan = new ScanSettings { UseVirusTotal = false } };

    public static void Run(string work)
    {
        Prototype(work);
        Finding(work);
        Together(work);
        Automatic(work);
        GoingBack(work);
    }

    private static TestPc Pc(string work, GuardSettings? settings = null, string name = NewName, Func<PretendVersion, PretendVersion>? next = null, string old = Old, string newer = New)
    {
        var pc = new TestPc(work, installed: false, settings ?? Quick);
        Stock(pc, name, next, old, newer);
        pc.Put(Name, old);
        pc.Put("latest.log", "[12:00:00] [main/INFO]: Loading Minecraft 1.21.1 with Fabric Loader 0.16.9\n", Path.Combine(pc.Game, "logs"));
        pc.Put("lamp.json", "{\"brightness\": 5}", Path.Combine(pc.Game, "config"));
        pc.Start();
        pc.Run();
        return pc;
    }

    private static void Stock(TestPc pc, string name, Func<PretendVersion, PretendVersion>? next = null, string old = Old, string newer = New)
    {
        pc.Modrinth.Versions.Add(new PretendVersion("Lamp", "mc1.21.1-1.0-fabric", old, Name) { Published = new DateTime(2026, 1, 1) });
        var version = new PretendVersion("Lamp", "mc1.21.1-2.0-fabric", newer, name);
        pc.Modrinth.Versions.Add(next?.Invoke(version) ?? version);
    }

    private static void Update(TestPc pc, int rounds = 8)
    {
        pc.Keeper.UpdateMods([Path.Combine(pc.Mods, Name)]);
        pc.Run(rounds);
    }

    private static ModUpdate? The(TestPc pc) => pc.Keeper.ShowUpdates(u => u.Updates.Find(x => x.Path.EndsWith(Name, StringComparison.Ordinal)));

    private static bool Saved(TestPc pc, string content) => pc.Keeper.ShowUpdates(u => u.Old.ToList()) is [var old] && File.ReadAllText(Path.Combine(pc.Data, "old", old.Id + ".jar")) == content;

    private static bool Kept(TestPc pc, string why) => pc.InMods is [Name] && pc.Has(Old, Name) && The(pc) is { Step: UpdateStep.Stopped } u && u.Problem.Contains(why) && Leftovers(pc) == 0;

    private static int Leftovers(TestPc pc) => Directory.GetFiles(Path.Combine(pc.Data, "updates")).Length + Directory.GetFiles(Path.Combine(pc.Data, "work")).Length + pc.InMods.Count(f => !f.EndsWith(".jar", StringComparison.Ordinal));

    private static string About(TestPc pc) => pc.State + "; update: " + (The(pc) is { } u ? $"{u.Step} {u.Problem}" : "none");

    private static void Prototype(string work)
    {
        Checks.Section("The 29 update checks");
        using (var pc = Pc(work))
        {
            bool offered = The(pc) is { Step: UpdateStep.Offered, From: "1.0", To: "2.0" } && pc.InMods is [Name] && pc.Modrinth.Downloads == 0;
            Update(pc);
            Checks.That("1. a good update is scanned and goes in", offered && pc.InMods is [NewName] && pc.Has(New, NewName) && pc.Keeper.Show((m, _, _) => m.Mods[TestPc.Sha(New)].Record.Read == ReadState.Read), About(pc));
            Checks.That("2. the old version is saved, byte for byte", Saved(pc, Old));
            Checks.That("3. nothing is left over", Leftovers(pc) == 0 && The(pc) is null);
        }

        using (var pc = Pc(work, name: Name))
        {
            Update(pc);
            Checks.That("4. an update with the same file name", pc.InMods is [Name] && pc.Has(New, Name) && Saved(pc, Old) && Leftovers(pc) == 0, About(pc));
        }

        using (var pc = Pc(work, newer: "gives=lamp v=2.0 DANGEROUS"))
        {
            Update(pc);
            Checks.That("5. a malicious update is refused, and never touches the mods folder", Kept(pc, "dangerous") && pc.InQuarantine.Length == 0, About(pc));
        }

        using (var pc = Pc(work, next: v => v with { Sends = New[..20] }))
        {
            Update(pc, 60);
            Checks.That("6. a download that gets cut off", Kept(pc, "download"), About(pc));
        }

        using (var pc = Pc(work, next: v => v with { Sends = New.Replace("brighter", "brightes") }))
        {
            Update(pc);
            Checks.That("7. a download that was changed on the way", Kept(pc, "isn't the file"), About(pc));
        }

        using (var pc = Pc(work, newer: "gives=other v=2.0 another mod"))
        {
            Update(pc);
            Checks.That("8. a different mod under the same name", Kept(pc, "different mod"), About(pc));
        }

        var sneaky = new List<string>();
        foreach (string name in new[] { @"..\evil.jar", "../evil.jar", @"C:\evil.jar", "C:evil.jar", "evil.jar:x.jar", "evil.exe", "CON.jar", "com1.x.jar", "a\u202Eraj.jar", ".jar", "evil\n.jar", "a|b.jar" })
        {
            using var pc = Pc(work, name: name);
            Update(pc);
            if (!Kept(pc, "name") || pc.Modrinth.Downloads != 0)
            {
                sneaky.Add(name + ": " + About(pc));
            }
        }

        Checks.That("9. sneaky file names, such as ones that lead to another folder", sneaky.Count == 0, string.Join("\n", sneaky));
        using (var pc = Pc(work))
        {
            pc.Playing = true;
            Update(pc);
            bool waits = pc.InMods is [Name] && pc.Has(Old, Name) && The(pc) is { Step: UpdateStep.Ready };
            pc.Playing = false;
            pc.Run(2);
            Checks.That("10. it waits while Minecraft is open, and goes on when it closes", waits && pc.InMods is [NewName] && Saved(pc, Old), About(pc));
        }

        using (var pc = Pc(work))
        {
            pc.Playing = true;
            Update(pc);
            pc.Put(Name, "gives=lamp v=1.5 the user's own version");
            pc.Playing = false;
            pc.Run();
            Checks.That("11. a mod that the user changed meanwhile is left alone", pc.InMods is [Name] && pc.Has("gives=lamp v=1.5 the user's own version", Name) && Leftovers(pc) == 0, About(pc));
        }

        int number = 12;
        foreach (string file in new[] { NewName, Name })
        {
            foreach (string point in new[] { "u-downloading", "u-downloaded", "u-ready", "u-backup-half", "u-backed-up", "u-new-copied", "u-old-off", "u-new-on", "u-cleaned" })
            {
                string root = Prepare(work, file);
                bool died = Child(root, file, point), good = After(root, file, out string state);
                Checks.That($"{number++}. power cut at {point[2..]}, {(file == Name ? "the same" : "another")} file name", died && good, $"died: {died}; {state}");
            }
        }

        foreach (string file in new[] { NewName, Name })
        {
            int steps = 0;
            var wrong = new List<string>();
            for (bool died = true; died && steps < 300; steps++)
            {
                string root = Prepare(work, file);
                died = Child(root, file, (steps + 1).ToString());
                if (!After(root, file, out string state, mayStay: steps == 0)) // the first is before the click was written down
                {
                    wrong.Add($"step {steps + 1}: {state}");
                }

                Directory.Delete(root, true);
            }

            Checks.That($"all {steps - 1} steps of an update end safely, whichever one the power goes out at, {(file == Name ? "the same" : "another")} file name", wrong.Count == 0 && steps > 15, string.Join("\n", wrong.Take(3)));
        }
    }

    private static string Prepare(string work, string name)
    {
        using var pc = Pc(work, name: name);
        return pc.Root;
    }

    // Right after the power cut there's one version at most. Then Theseus starts again and finishes it.
    private static bool After(string root, string name, out string state, bool mayStay = false)
    {
        string[] active = Directory.GetFiles(Path.Combine(root, "game", "mods"), "*.jar");
        bool whole = Array.TrueForAll(active, f => File.ReadAllText(f) is Old or New) && active.Length <= 1;
        using var pc = new TestPc("", installed: false, Quick, again: root);
        Stock(pc, name);
        pc.Start();
        pc.Run();
        state = $"right after: {string.Join(", ", active.Select(Path.GetFileName))}; then {About(pc)}";
        return whole && pc.InMods.Length == 1 && Leftovers(pc) == 0
            && ((pc.Has(New, name) && Saved(pc, Old)) || (mayStay && pc.Has(Old, Name) && The(pc) is { Wanted: false, Step: UpdateStep.Offered }));
    }

    private static bool Child(string root, string name, string stopAt)
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(UpdateTests).Assembly.Location, "--pretend-update", root, name, stopAt]) { UseShellExecute = false })!;
        child.WaitForExit();
        return child.ExitCode != 0;
    }

    public static int Inside(string root, string name, string stopAt)
    {
        int left = int.TryParse(stopAt, out int count) ? count : -1;
        using var pc = new TestPc("", installed: false, Quick, again: root);
        Stock(pc, name);
        pc.Start();
        pc.Run(2);
        StopPoint.Reached = point =>
        {
            if (point == stopAt || --left == 0)
            {
                Process.GetCurrentProcess().Kill();
                Thread.Sleep(Timeout.Infinite);
            }
        };
        Update(pc);
        return 0;
    }

    private static void Finding(string work)
    {
        Checks.Section("Finding mod updates");
        bool None(Func<PretendVersion, PretendVersion> next)
        {
            using var pc = Pc(work, next: next);
            pc.Modrinth.Careless = true;
            pc.Keeper.CheckForUpdates();
            pc.Run(3);
            return pc.Keeper.ShowUpdates(u => u.Updates.Count == 0 && u.Checked is not null);
        }

        Checks.That("betas and early versions are skipped", None(v => v with { Type = "beta" }) && None(v => v with { Type = "alpha" }));
        Checks.That("it has to match the Minecraft version and the mod loader", None(v => v with { Games = ["1.21.4"] }) && None(v => v with { Loaders = ["neoforge"] }));
        Checks.That("an older version is never an update", None(v => v with { Published = new DateTime(2025, 1, 1) }));
        Checks.That("the file has to be on Modrinth's own server", None(v => v with { Address = "https://example.com/lamp-2.0.jar" }) && None(v => v with { Address = "http://cdn.modrinth.com/lamp-2.0.jar" }));
        Checks.That("Fabric, Quilt, Forge and NeoForge are recognized from the game's log",
            GameInfo.Read("x\n[main/INFO]: Loading Minecraft 1.20.1 with Quilt Loader 0.26.0") == new GameInfo("1.20.1", "quilt")
            && GameInfo.Read("ModLauncher running: args [--launchTarget, forgeclient, --fml.forgeVersion, 47.2.0, --fml.mcVersion, 1.20.1, --x]") == new GameInfo("1.20.1", "forge")
            && GameInfo.Read("args [--fml.neoForgeVersion, 21.1.77, --fml.fmlVersion, 4, --fml.mcVersion, 1.21.1]") == new GameInfo("1.21.1", "neoforge") && GameInfo.Read("nothing") is null);
        var game = new GameInfo("1.21.1", "fabric");
        Checks.That("version numbers are shown without the Minecraft version and the loader", game.Short("mc1.21.1-0.6.5-fabric") == "0.6.5" && game.Short("0.116.0+1.21.1") == "0.116.0" && game.Short("1.21.1") == "1.21.1" && game.Short("v3.2-beta") == "v3.2-beta");
        using (var pc = Pc(work))
        {
            File.Delete(Path.Combine(pc.Game, "logs", "latest.log"));
            pc.Keeper.CheckForUpdates();
            pc.Run(3);
            Checks.That("without a log, the mods themselves say which Minecraft it is", The(pc) is not null);
            var told = pc.Notices.Where(n => n.Kind == NoticeKind.ModUpdates).ToList();
            Checks.That("one notification, once", told.Count == 1 && told[0].Facts["Mods"] == Name + ": 1.0 to 2.0" && pc.Told.Count(n => n.Kind == NoticeKind.ModUpdates) == 1, string.Join("; ", told.Select(t => t.Facts["Mods"])));
        }

        using (var pc = Pc(work, next: v => v with { Published = new DateTime(2027, 1, 14) }))
        {
            bool quiet = The(pc) is { Step: UpdateStep.Offered } && pc.Notices.Length == 0;
            Update(pc);
            Checks.That("an update from yesterday isn't brought up yet, but the Update button works right away", quiet && pc.InMods is [NewName], About(pc));
        }

        using (var pc = Pc(work, next: v => v with { Published = new DateTime(2027, 1, 14) }))
        {
            pc.Clock.Now += TimeSpan.FromDays(3);
            pc.Run(3);
            Checks.That("after 3 days it is", pc.Notices.Any(n => n.Kind == NoticeKind.ModUpdates), About(pc));
        }

        using (var pc = Pc(work, newer: "gives=lamp v=2.0 can=Clipboard the new lamp"))
        {
            Update(pc);
            bool held = Kept2(pc) && pc.Notices.Any(n => n.Kind == NoticeKind.NewAbility && n.Facts["New"] == "Clipboard");
            pc.Keeper.UseAnyway(TestPc.Sha("gives=lamp v=2.0 can=Clipboard the new lamp"));
            pc.Run(3);
            Checks.That("an update that can do something new waits for “Update anyway”", held && pc.InMods is [NewName] && pc.Notices.Length == 0, About(pc));
        }

        using (var pc = Pc(work, newer: "gives=lamp v=2.0 can=Clipboard the new lamp"))
        {
            Update(pc);
            pc.Keeper.KeepOut(TestPc.Sha("gives=lamp v=2.0 can=Clipboard the new lamp"));
            pc.Run(3);
            Checks.That("“Keep the old version” does, and it isn't brought up again", pc.InMods is [Name] && pc.Notices.Length == 0 && Leftovers(pc) == 0, About(pc));
        }

        using (var pc = Pc(work, newer: "gives=lamp needs=glass v=2.0 the new lamp"))
        {
            Update(pc);
            Checks.That("an update that needs a mod that isn't there", Kept(pc, "“glass”"), About(pc));
        }

        using (var pc = Pc(work, newer: "gives=lamp v=2.0 WEAK"))
        {
            Update(pc);
            Checks.That("an update with a flag that the old version didn't have", Kept(pc, "Can download"), About(pc));
        }

        using (var pc = Pc(work, old: "gives=lamp v=1.0 WEAK", newer: "gives=lamp v=2.0 WEAK"))
        {
            Update(pc);
            Checks.That("the same flag as before doesn't stop an update that the user clicks", pc.InMods is [NewName], About(pc));
        }

        using (var pc = Pc(work))
        {
            pc.Put(NewName, "gives=x something else with that name");
            pc.Run();
            Update(pc);
            Checks.That("a file that has the new name already is never written over", pc.Has(Old, Name) && pc.Has("gives=x something else with that name", NewName) && The(pc)?.Problem.Contains("already a file") == true, About(pc));
        }

        using (var pc = Pc(work))
        {
            pc.Modrinth.Code = 503;
            Update(pc, 3);
            bool waits = The(pc) is { Wanted: true, Step: UpdateStep.Offered };
            pc.Modrinth.Code = 200;
            pc.Run(12);
            Checks.That("Modrinth doesn't answer for a moment", waits && pc.InMods is [NewName], About(pc));
        }
    }

    private static bool Kept2(TestPc pc) => pc.InMods is [Name] && pc.Has(Old, Name) && The(pc) is { Step: UpdateStep.Stopped };

    private const string Shade = "gives=shade needs=lamp v=1 a shade", NewShade = "gives=shade needs=lamp v=2 a shade for the new lamp";

    private static TestPc Pair(string work, AutoUpdate auto, string newShade = NewShade, int others = 0)
    {
        var pc = new TestPc(work, installed: false, Quick with { AutoUpdate = auto });
        Stock(pc, NewName);
        pc.Modrinth.Versions.Add(new PretendVersion("Shade", "1", Shade, "shade-1.jar") { Published = new DateTime(2026, 1, 1) });
        pc.Modrinth.Versions.Add(new PretendVersion("Shade", "2", newShade, "shade-2.jar") { Needs = ["Lamp"] });
        pc.Put(Name, Old);
        pc.Put("shade-1.jar", Shade);
        for (int i = 0; i < others; i++)
        {
            pc.Put($"user{i}.jar", $"gives=user{i} needs=lamp");
        }

        pc.Put("latest.log", "Loading Minecraft 1.21.1 with Fabric Loader 0.16.9", Path.Combine(pc.Game, "logs"));
        pc.Start();
        pc.Run(20);
        return pc;
    }

    private static void Together(string work)
    {
        Checks.Section("Mods that need each other");
        using (var pc = Pair(work, AutoUpdate.AskMeFirst))
        {
            bool both = pc.Notices.Any(n => n.Kind == NoticeKind.ModUpdates && n.Facts["Mods"].Split('\n').Length == 2);
            Update(pc);
            Checks.That("both are shown, and updating one updates both", both && pc.InMods is [NewName, "shade-2.jar"], About(pc));
        }

        using (var pc = Pair(work, AutoUpdate.Automatic))
        {
            Checks.That("Automatic updates both", pc.InMods is [NewName, "shade-2.jar"] && pc.Notices.Length == 0, About(pc));
        }

        using (var pc = Pair(work, AutoUpdate.Automatic, "gives=shade needs=lamp v=2 DANGEROUS"))
        {
            Checks.That("or neither, when one fails", pc.InMods is [Name, "shade-1.jar"] && Leftovers(pc) == 0, About(pc));
        }

        using (var pc = Pair(work, AutoUpdate.Automatic, "gives=shade needs=lamp v=2 DANGEROUS", others: 6))
        {
            Checks.That("a mod that nearly every mod needs doesn't wait for them", pc.InMods.Contains(NewName) && pc.InMods.Contains("shade-1.jar"), About(pc));
        }

        using (var pc = Pair(work, AutoUpdate.Automatic, others: 6))
        {
            Checks.That("and the ones that need it follow", pc.InMods.Contains(NewName) && pc.InMods.Contains("shade-2.jar"), About(pc));
        }

        using (var pc = Pair(work, AutoUpdate.AskMeFirst))
        {
            pc.Put("shade-2.jar", "gives=z somebody else's");
            pc.Run();
            Update(pc);
            Checks.That("when one can't be swapped, the other stays too", pc.Has(Old, Name) && pc.Has(Shade, "shade-1.jar") && Leftovers(pc) == 0, About(pc));
        }
    }

    private static void Automatic(string work)
    {
        Checks.Section("Auto update");
        using (var pc = Pc(work, Quick with { AutoUpdate = AutoUpdate.Automatic }))
        {
            pc.Run(6);
            Checks.That("Automatic installs a clean update by itself", pc.InMods is [NewName] && Saved(pc, Old) && pc.Notices.Length == 0, About(pc));
        }

        using (var pc = Pc(work, Quick with { AutoUpdate = AutoUpdate.Automatic }, next: v => v with { Published = new DateTime(2027, 1, 14) }))
        {
            pc.Run(6);
            bool waited = pc.InMods is [Name] && pc.Modrinth.Downloads == 0;
            pc.Clock.Now += TimeSpan.FromDays(3);
            pc.Run(8);
            Checks.That("but it waits 3 days", waited && pc.InMods is [NewName], About(pc));
        }

        using (var pc = Pc(work, Quick with { AutoUpdate = AutoUpdate.Automatic }, old: "gives=lamp v=1.0 WEAK", newer: "gives=lamp v=2.0 WEAK"))
        {
            pc.Run(6);
            Checks.That("and asks when not every scan is clean", pc.InMods is [Name] && pc.Notices.Any(n => n.Kind == NoticeKind.ModUpdates) && Leftovers(pc) == 0, About(pc));
            Update(pc);
            Checks.That("then the user can still update it", pc.InMods is [NewName], About(pc));
        }

        using (var pc = new TestPc(work, installed: false, new GuardSettings { AutoUpdate = AutoUpdate.Automatic }))
        {
            Stock(pc, NewName);
            pc.Engines[TestPc.Sha(New)] = null;
            pc.Put(Name, Old);
            pc.Start();
            pc.Run(20);
            Checks.That("one that VirusTotal has never seen isn't clean enough for Automatic", pc.InMods is [Name] && pc.Notices.Any(n => n.Kind == NoticeKind.ModUpdates), About(pc));
        }

        using (var pc = Pc(work, Quick with { AutoUpdate = AutoUpdate.Off }))
        {
            Checks.That("Off only shows them", The(pc) is { Step: UpdateStep.Offered } && pc.Notices.Length == 0 && pc.Modrinth.Downloads == 0, About(pc));
        }
    }

    private static void GoingBack(string work)
    {
        Checks.Section("Going back to the last version");
        using (var pc = Pc(work))
        {
            Update(pc);
            string config = Path.Combine(pc.Game, "config", "lamp.json");
            File.WriteAllText(config, "{\"brightness\": 99, \"new\": true}");
            File.WriteAllText(Path.Combine(pc.Game, "config", "other.json"), "{\"x\": 1}");
            var old = pc.Keeper.ShowUpdates(u => u.Old[0]);
            pc.Keeper.GoBack(old.Id);
            bool back = pc.InMods is [Name] && pc.Has(Old, Name) && File.ReadAllText(config) == "{\"brightness\": 5}" && File.ReadAllText(Path.Combine(pc.Game, "config", "other.json")) == "{\"x\": 1}";
            pc.Keeper.CheckForUpdates();
            pc.Run(6);
            Checks.That("the old version comes back with its settings, and other settings stay", back && pc.InMods is [Name] && pc.Held.Length == 0 && Leftovers(pc) == 0, About(pc));
            Checks.That("that update isn't brought up again by itself", The(pc) is not null && pc.Notices.Length == 0 && Directory.GetFiles(Path.Combine(pc.Data, "old")).Length == 0, About(pc));
        }

        using (var pc = Pc(work, Quick with { KeepOldVersions = false }))
        {
            Update(pc);
            Checks.That("with “Keep old mod versions” off, nothing is kept", pc.InMods is [NewName] && Directory.GetFiles(Path.Combine(pc.Data, "old")).Length == 0, About(pc));
        }

        using (var pc = Pc(work))
        {
            Update(pc);
            pc.Modrinth.Versions.Add(new PretendVersion("Lamp", "3.0", "gives=lamp v=3.0 the third", "lamp-3.0.jar") { Published = new DateTime(2026, 9, 1) });
            pc.Keeper.CheckForUpdates();
            pc.Run(3);
            pc.Keeper.UpdateMods([Path.Combine(pc.Mods, NewName)]);
            pc.Run(6);
            Checks.That("only one old version is kept: the last one", pc.InMods is ["lamp-3.0.jar"] && Saved(pc, New), About(pc));
            pc.Playing = true;
            Checks.That("it doesn't go back while Minecraft is open", Fails(() => pc.Keeper.GoBack(pc.Keeper.ShowUpdates(u => u.Old[0].Id))) && pc.InMods is ["lamp-3.0.jar"]);
        }

        using (var pc = Pc(work))
        {
            // The user's launcher puts a third version in, and that one is still being scanned when Minecraft starts.
            Update(pc);
            const string third = "gives=lamp v=3.0 from the launcher";
            pc.Modrinth.Versions.Clear();
            pc.Settings = pc.Settings with { Scan = new ScanSettings() };
            pc.VirusTotalCode = 503;
            File.Delete(Path.Combine(pc.Mods, NewName));
            pc.Put("lamp-3.0.jar", third);
            pc.Run(3);
            bool stopped = !pc.Keeper.MayStart(pc.Mods).Allowed && pc.Keeper.OldOf(TestPc.Sha(third)) is { Version: "1.0" };
            pc.Keeper.UseOld(pc.Mods);
            bool plays = pc.Keeper.MayStart(pc.Mods).Allowed;
            Checks.That("“Use my old version” when Minecraft was stopped for a new one", stopped && plays && pc.Has(Old, Name) && pc.InMods.Count(f => f.EndsWith(".jar", StringComparison.Ordinal)) == 1 && pc.Held is [{ KeptOut: true }], About(pc));
        }
    }

    /// <summary>A real update of real mods: the real Modrinth, the real scanner, and a real swap. Sodium and Iris need each other.</summary>
    public static async Task Live(string work, Theseus.Core.Opening.IModReader opener)
    {
        Checks.Section("A real update from Modrinth");
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("SergeantGriff/Theseus-tests");
        using var pc = new TestPc(work, installed: false, Quick) { RealReader = opener, RealTime = true, RealInternet = true };
        try
        {
            // The oldest finished versions of each for Minecraft 1.21.1.
            foreach (string mod in new[] { "sodium", "iris" })
            {
                using var list = System.Text.Json.JsonDocument.Parse(await web.GetStringAsync($"https://api.modrinth.com/v2/project/{mod}/version?loaders=[\"fabric\"]&game_versions=[\"1.21.1\"]"));
                var oldest = list.RootElement.EnumerateArray().Where(v => v.GetProperty("version_type").GetString() == "release").MinBy(v => v.GetProperty("date_published").GetDateTime()).GetProperty("files")[0];
                await File.WriteAllBytesAsync(Path.Combine(pc.Mods, oldest.GetProperty("filename").GetString()!), await web.GetByteArrayAsync(oldest.GetProperty("url").GetString()));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Console.WriteLine("NOTE  Modrinth doesn't answer today, so this wasn't tested: " + ex.Message);
            return;
        }

        string[] before = pc.InMods;
        pc.Put("latest.log", "Loading Minecraft 1.21.1 with Fabric Loader 0.16.9", Path.Combine(pc.Game, "logs"));
        pc.Put("sodium-options.json", "{\"quality\": {\"weather_quality\": \"DEFAULT\"}}", Path.Combine(pc.Game, "config"));
        pc.Start();
        using var stop = new CancellationTokenSource();
        var running = Task.Run(() => pc.Keeper.Run(stop.Token));
        async Task<bool> Until(Func<bool> done)
        {
            for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromMinutes(4); await Task.Delay(200))
            {
                if (done())
                {
                    return true;
                }
            }

            return false;
        }

        List<ModUpdate> All() => pc.Keeper.ShowUpdates(u => u.Updates.ToList());
        bool found = await Until(() => All().Count == 2);
        string offered = string.Join(", ", All().Select(u => $"{u.Name} {u.From} to {u.To}"));
        Checks.That("updates for both are found: " + offered, found && All().TrueForAll(u => u.With.Count == 1), string.Join(" | ", pc.Log.TakeLast(6)));
        if (found)
        {
            pc.Keeper.UpdateMods([All()[0].Path]);
            bool done = await Until(() => All().Count == 0 || All().Exists(u => u.Step == UpdateStep.Stopped));
            var ability = All().Where(u => u.NewSha256.Length > 0 && u.Problem.Contains("something new")).ToList();
            Console.WriteLine("      " + string.Join("; ", All().Select(u => $"{u.Name}: {u.Problem}")));
            foreach (var update in ability)
            {
                pc.Keeper.UseAnyway(update.NewSha256); // the update check can find something, and that's right
                pc.Keeper.UpdateMods([update.Path]);
            }

            done &= await Until(() => All().Count == 0);
            string[] now = pc.InMods;
            Checks.That("both were downloaded, scanned in the locked box and swapped: " + string.Join(", ", now), done && now.Length == 2 && !now.Intersect(before).Any() && pc.Held.Length == 0, string.Join(" | ", pc.Log.TakeLast(10)));
            Checks.That("both old versions are saved", pc.Keeper.ShowUpdates(u => u.Old.Count) == 2);
            string sodium = now.First(n => n.Contains("sodium"));
            var names = pc.Keeper.LanguageOf(Path.Combine(pc.Mods, sodium), ModFile.Sha256Of(Path.Combine(pc.Mods, sodium)));
            string name = Theseus.Core.Backups.SettingNames.Find("sodium", "quality.weather_quality", names);
            Checks.That($"Sodium's own language file has {names.Count} names for settings. “weather_quality” is shown as “{name}”", names.Count > 20);
            foreach (string id in pc.Keeper.ShowUpdates(u => u.Old.Select(o => o.Id).ToList()))
            {
                pc.Keeper.GoBack(id);
            }

            Checks.That("and both go back", pc.InMods.SequenceEqual(before), string.Join(", ", pc.InMods));
        }

        await stop.CancelAsync();
        await running;
    }

    private static bool Fails(Action work)
    {
        try
        {
            work();
            return false;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
