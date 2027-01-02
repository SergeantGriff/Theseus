using Theseus.Core.Guarding;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Updating;

namespace Theseus.Tests;

/// <summary>Stage 7: what the service tells the window.</summary>
internal static class PageTests
{
    private static readonly GuardSettings Quick = new() { Scan = new ScanSettings { UseVirusTotal = false } };

    public static async Task Run(string work)
    {
        Mods(work);
        Scans(work);
        Asked(work);
        OtherPacks(work);
        Sites();
        await Parts(work);
    }

    private static void Mods(string work)
    {
        Checks.Section("What the Mods and History pages show");
        using var pc = new TestPc(work);
        pc.Put("good.jar", "gives=good v=1.2 a good mod");
        pc.Put("weak.jar", "gives=weak v=3 WEAK");
        pc.Engines[TestPc.Sha("gives=two v=5 WEAK")] = 1;
        pc.Put("two.jar", "gives=two v=5 WEAK");
        pc.Put("bad.jar", "gives=bad DANGEROUS");
        pc.Put("broken.jar", "BROKEN");
        pc.Put("needs-bad.jar", "gives=x needs=bad");
        pc.Run(40);
        var mods = pc.Keeper.Installed();
        ModView The(string file) => mods.First(m => m.File == file);
        Checks.That("held mods come first", mods[0].Held && mods[1].Held && !mods[2].Held && mods.Count == 5, string.Join(", ", mods.Select(m => m.File)));
        Checks.That("a clean one", The("good.jar") is { Rating: ModRating.Clean, Version: "1.2", Scanner.Text: "Nothing found", Modrinth.Text: "Official file", EnginesFlagged: 0, Engines: 70, Added: not null, LastScan: not null });
        Checks.That("one with a weak flag", The("weak.jar") is { Rating: ModRating.Suspicious, Held: false, Methods: 1, Scanner: { Flagged: true, Text: "Can download extra files" } });
        Checks.That("one that two Scan Methods flagged", The("two.jar") is { Rating: ModRating.Suspicious, Held: true, Methods: 2, EnginesFlagged: 1 });
        Checks.That("one that can't be read", The("broken.jar") is { Rating: ModRating.CannotScan, Held: true });
        Checks.That("Quarantine says what it was and who needs it", pc.Keeper.InQuarantine() is [{ Ran: false, Mod.Threat: "Password stealer", NeededBy: ["needs-bad.jar"] }], string.Join(", ", pc.Keeper.InQuarantine().Select(q => q.Mod.Threat)));
        pc.Keeper.UseAnyway(The("two.jar").Sha256);
        pc.Run(2);
        mods = pc.Keeper.Installed();
        Checks.That("a trusted one", The("two.jar") is { Rating: ModRating.Trusted, Held: false });
        var lines = pc.Keeper.History();
        string All() => string.Join(" | ", pc.Keeper.History().Select(l => l.Name + ": " + l.Text));
        Checks.That("History has one line for each thing that happened, the newest first", lines[0] is { Color: HistoryColor.Gold, Text: "You chose to trust it." } && lines.Count(l => l.Name == "good.jar") == 1
            && lines.Any(l => l is { Name: "good.jar", Text: "Scanned. Clean." }) && lines.Any(l => l is { Name: "bad.jar", Text: "Dangerous. Moved to Quarantine.", Color: HistoryColor.Red }) && lines.Any(l => l is { Name: "two.jar", Text: "Suspicious. Held until you choose." }), All());
        int count = lines.Count;
        pc.Start();
        pc.Run(4);
        Checks.That("starting again adds nothing", pc.Keeper.History().Count == count, All());
        pc.Clock.Now += TimeSpan.FromDays(91);
        pc.Put("later.jar", "gives=later");
        pc.Run(20);
        Checks.That("after 90 days a line is gone", pc.Keeper.History().All(l => l.Text != "You chose to trust it.") && pc.Keeper.History().Count > 0, All());
    }

    private static void Scans(string work)
    {
        Checks.Section("Following a scan");
        using var pc = new TestPc(work, installed: false, Quick);
        for (int i = 0; i < 6; i++)
        {
            pc.Put($"m{i}.jar", $"gives=m{i}" + (i == 3 ? " WEAK" : ""));
        }

        pc.Start();
        pc.Run(2);
        var first = pc.Keeper.Scan(true);
        pc.Run(20);
        Checks.That("the first scan is followed from the start", first is { Kind: "First scan", All: 6, Done: < 6 } && pc.Keeper.Scan(false).Kind == "" && pc.Keeper.History() is [{ Name: "First scan", Text: "6 mods scanned. None are dangerous." }, ..], string.Join(" | ", pc.Keeper.History().Select(l => l.Text)));
        pc.Keeper.FullScan();
        pc.Run(3);
        var part = pc.Keeper.Scan(true);
        pc.Keeper.FullScanPaused = true;
        pc.Run(6);
        var paused = pc.Keeper.Scan(true);
        pc.Keeper.FullScanPaused = false;
        pc.Run(20);
        var done = pc.Keeper.Scan(false);
        Checks.That("a full scan says how far it is, and pauses", part is { Kind: "Full scan", All: 6, Done: > 0 and < 6, Current.Length: > 0, SecondsLeft: not null } && paused.Paused && paused.Done <= part.Done + 1, $"{part.Done}, {paused.Done}");
        Checks.That("the results stay after it's done", done is { Kind: "", All: 6, Done: 6, Clean: 5, Suspicious: 1, Dangerous: 0, Results: [{ File: "m3.jar" }] } && pc.Keeper.Show((m, _, _) => m.LastFullScan) is not null);
        pc.Keeper.FullScan();
        pc.Keeper.Busy = () => true;
        pc.Run(6);
        int busy = pc.Keeper.Scan(true).Done;
        pc.Put("new.jar", "gives=new");
        pc.Run(6);
        Checks.That("while the PC is busy, only new mods are scanned", busy == 0 && pc.Keeper.Installed().Any(m => m is { File: "new.jar", Rating: ModRating.Clean }) && pc.Keeper.Scan(true).Done == 0, busy.ToString());
        pc.Keeper.StopFullScan();
        Checks.That("stopping it", pc.Keeper.Scan(true).Kind == "");
    }

    private static void Asked(string work)
    {
        Checks.Section("Scan a file");
        using var pc = new TestPc(work, settings: Quick);
        string here = Path.Combine(pc.Root, "elsewhere");
        string bad = pc.Put("bad.jar", "DANGEROUS", here), good = pc.Put(Path.Combine("sub", "good.jar"), "a good one", here), no = pc.Put("no.jar", "NOTAMOD", here);
        pc.Keeper.ScanFiles([here]);
        pc.Run(8);
        var all = pc.Keeper.AskedFiles();
        Checks.That("a folder: each file gets its result, and stays where it is", all.Count == 3 && all.First(a => a.Path == bad).Mod?.Rating == ModRating.Dangerous && all.First(a => a.Path == good).Mod?.Rating == ModRating.Clean && all.First(a => a.Path == no).Problem == "It isn't a mod" && File.Exists(bad) && pc.InQuarantine.Length == 0 && pc.Notices.Length == 0, string.Join(", ", all.Select(a => a.Path + " " + a.Mod?.Rating + a.Problem)) + pc.State);
        pc.Keeper.ScanFiles([Path.Combine(here, "gone.jar"), @"\\server\x.jar"]);
        Checks.That("files that aren't there say so", pc.Keeper.AskedFiles() is [{ Problem.Length: > 0 }, { Problem.Length: > 0 }]);
        var steps = SelfTest.Run(Path.Combine(pc.Data, "work"), MasterKey.Open(pc.Data), new FindsText("Login Data"), _ => { }, default);
        Checks.That("“Run test” makes a fake mod, recognizes it, secures it and deletes it", steps.Count == 5 && steps.All(s => s.Worked) && Directory.GetFileSystemEntries(Path.Combine(pc.Data, "work")).Length == 0, string.Join(", ", steps.Select(s => s.Text + " " + s.Worked)));
        steps = SelfTest.Run(Path.Combine(pc.Data, "work"), MasterKey.Open(pc.Data), new FindsText("something else"), _ => { }, default);
        Checks.That("when the scanner misses it, the test says so", steps is [_, _, { Worked: false }] && Directory.GetFileSystemEntries(Path.Combine(pc.Data, "work")).Length == 0);
    }

    /// <summary>Reads like the real scanner, as far as the self test needs it.</summary>
    internal sealed class FindsText(string text) : IModReader
    {
        public string RulesVersion => "1";

        public bool IsMod(PrivateCopy copy, CancellationToken stop = default) => true;

        public IReadOnlyDictionary<string, string> Language(PrivateCopy copy, CancellationToken stop = default) => new Dictionary<string, string>();

        public void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default)
        {
            using var file = File.OpenRead(copy.File);
            var report = Theseus.Opener.Look.At(file, "mod.jar");
            record.Read = ReadState.Read;
            record.OwnFlags = [.. report.Findings.Where(_ => text == "Login Data").Select(f => new Flag(ScanMethod.TheseusScanner, f.Weight == Theseus.Opener.Weight.Serious, false, f.Topic, f.Text))];
        }
    }

    private static void OtherPacks(string work)
    {
        Checks.Section("Modpacks of other apps");
        string user = Path.Combine(work, "someone"), roaming = Path.Combine(user, "Roaming"), local = Path.Combine(user, "Local");
        string Pack(params string[] parts)
        {
            string mods = Path.Combine([.. parts, "mods"]);
            Directory.CreateDirectory(mods);
            File.WriteAllText(Path.Combine(mods, "a.jar"), "x");
            return mods;
        }

        Pack(user, "curseforge", "minecraft", "Instances", "All the blocks");
        Pack(roaming, "ModrinthApp", "profiles", "Fast one");
        string prism = Pack(roaming, "PrismLauncher", "instances", "1.21", ".minecraft");
        File.WriteAllText(Path.Combine(roaming, "PrismLauncher", "instances", "1.21", "instance.cfg"), "[General]\nname=My prism pack\n");
        Pack(roaming, "ATLauncher", "instances", "AT");
        Pack(roaming, "gdlauncher_carbon", "data", "instances", "GD", "instance");
        Pack(local, ".ftba", "instances", "0a1b");
        File.WriteAllText(Path.Combine(local, ".ftba", "instances", "0a1b", "instance.json"), "{\"name\": \"FTB pack\"}");
        Pack(roaming, ".technic", "modpacks", "tekkit");
        Directory.CreateDirectory(Path.Combine(roaming, "ModrinthApp", "profiles", "Empty", "mods"));
        var found = OtherApps.Find(user, roaming, local);
        string all = string.Join("; ", found.Select(f => f.App + ": " + f.Name));
        Checks.That("all seven apps, with the names their packs have there", all == "ATLauncher: AT; CurseForge: All the blocks; FTB App: FTB pack; GDLauncher: GD; Modrinth App: Fast one; Prism Launcher: My prism pack; Technic: tekkit", all);
        Checks.That("the mods folder itself is given", found.Any(f => f.Mods == prism));
        Checks.That("nothing there, nothing found", OtherApps.Find(Path.Combine(work, "nobody"), Path.Combine(work, "nobody"), Path.Combine(work, "nobody")).Count == 0);
    }

    private static void Sites()
    {
        Checks.Section("Trusted sites");
        string Is(string site, params string[] removed) => Theseus.Core.Scanning.Sites.Look(site, [], out _, removed).ToString();
        Checks.That("a built-in site that the user took off the list gets a warning", Is("cdn.modrinth.com") == "Trusted" && Is("cdn.modrinth.com", "modrinth.com") == "Unfamiliar" && Is("curseforge.com", "modrinth.com") == "Trusted" && Is("edge.forgecdn.net", "curseforge.com") == "Unfamiliar" && Is("modrlnth.com", "modrinth.com") == "Imitates");
        Checks.That("what the user types becomes a site, or is refused", Theseus.Core.Scanning.Sites.FromUser(" https://www.Example.com/mods?x=1 ") == "example.com" && Theseus.Core.Scanning.Sites.FromUser("example.com") == "example.com"
            && new[] { "", "example", "a b.com", "file:///c:/x", "-", "http://", "1" }.All(t => Theseus.Core.Scanning.Sites.FromUser(t) is null));
    }

    private static async Task Parts(string work)
    {
        Checks.Section("New versions of Theseus's parts");
        int code = 200;
        string own = "v0.0.1", commit = "de787ed000";
        var web = new Theseus.Core.Online.Web(new PretendInternet(q => (code, q.RequestUri!.AbsolutePath.EndsWith("latest", StringComparison.Ordinal) ? $"{{\"tag_name\":\"{(q.RequestUri.AbsolutePath.Contains("SergeantGriff") ? own : q.RequestUri.AbsolutePath.Contains("nodejs") ? "v26.15.1" : "v1")}\"}}"
            : $"[{{\"sha\":\"{(q.RequestUri.AbsolutePath.Contains("Rempart") ? commit : Theseus.Core.Updating.Parts.All.First(p => q.RequestUri.AbsolutePath.Contains(p.Repository)).Version + "0000")}\"}}]")));
        var clock = new PretendClock(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var parts = new Parts(web, new SealedTable<PartsList>(Path.Combine(work, "parts.txt"), new byte[32]), clock);
        bool looked = parts.IsDue && await parts.Look(default);
        Checks.That("everything is up to date", looked && !parts.IsDue && parts.Views().All(v => !v.HasUpdate && v.Newest.Length > 0) && parts.News().Count == 0 && parts.NewTheseus == "", string.Join(", ", parts.Views().Where(v => v.HasUpdate).Select(v => v.Part.Name)));
        (own, commit) = ("v9.9", "fffffff000");
        await parts.Look(default);
        Checks.That("two have updates", parts.News().SequenceEqual(["Theseus", "Rempart"]) && parts.NewTheseus == "9.9" && parts.Details().Contains("compare/de787ed...fffffff000"), string.Join(", ", parts.News()));
        parts.Told();
        bool once = parts.News().Count == 0;
        parts.Wait(3);
        bool quiet = parts.News().Count == 0;
        clock.Now += TimeSpan.FromDays(3.1);
        Checks.That("it's said once, and “Later” brings it up again", once && quiet && parts.News().Count == 2 && parts.IsDue);

        // "Update Theseus": Automatic.
        bool may = parts.Next == "9.9", silent = parts.News(updatesItself: true).SequenceEqual(["Rempart"]);
        parts.Tried();
        bool waits = parts.Next == "";
        clock.Now += TimeSpan.FromDays(1.1);
        Checks.That("Theseus may install its own new version, once a day, and then that's no news", may && silent && waits && parts.Next == "9.9");
        parts.Told(updatesItself: true);
        bool nothing = parts.News(updatesItself: true).Count == 0, asks = parts.News().Contains("Theseus");
        parts.CameBack("9.9");
        bool never = parts.Next == "" && parts.News(updatesItself: true).SequenceEqual(["Theseus", "Rempart"]);
        own = "v9.10";
        await parts.Look(default);
        Checks.That("a version that didn't start here isn't tried again, but the user hears of it, and the one after it is", nothing && asks && never && parts.Next == "9.10");
        code = 0;
        Checks.That("no internet", !await parts.Look(default) && parts.Views().Any(v => v.HasUpdate));
    }
}
