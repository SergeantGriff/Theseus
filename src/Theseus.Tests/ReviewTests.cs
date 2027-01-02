using Theseus.Core.Backups;
using Theseus.Core.Games;
using Theseus.Core.Guarding;
using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Updating;

namespace Theseus.Tests;

/// <summary>Stage 9: everything that the separate reviewers found, so that none of it comes back.</summary>
internal static class ReviewTests
{
    private const string Good = "a good mod";

    private sealed class Game(int id, string folder) : IProgram
    {
        private readonly TaskCompletionSource _ended = new();
        public List<string> Did { get; } = [];
        public int Id => id;
        public DateTime Started { get; init; } = DateTime.UtcNow;
        public string CommandLine => $"javaw -cp a.jar net.fabricmc.loader.impl.launch.knot.KnotClient --gameDir \"{folder}\" --assetsDir x";
        public string Folder => folder;
        public bool HasEnded => _ended.Task.IsCompleted;
        public Task Ended => _ended.Task;
        public int? ExitCode => HasEnded ? 0 : null;
        public string What => string.Join(", ", Did);

        public bool Pause()
        {
            Did.Add("paused");
            return true;
        }

        public void Resume() => Did.Add("resumed");

        public bool AskToClose()
        {
            Did.Add("asked");
            _ended.TrySetResult();
            return true;
        }

        public void End()
        {
            Did.Add("ended");
            _ended.TrySetResult();
        }

        public void Dispose() { }
    }

    private sealed class Programs : IPrograms
    {
        public Dictionary<int, Game> All { get; } = [];
        public IProgram? Open(int id) => All.GetValueOrDefault(id);
        public IReadOnlyList<int> RunningJava() => [.. All.Where(g => !g.Value.HasEnded).Select(g => g.Key)];
    }

    private sealed class NoReader : IModReader
    {
        public bool Works { get; set; }
        public string RulesVersion => "1";
        public bool IsMod(PrivateCopy copy, CancellationToken stop = default) => Works ? true : throw new System.ComponentModel.Win32Exception(5);
        public IReadOnlyDictionary<string, string> Language(PrivateCopy copy, CancellationToken stop = default) => new Dictionary<string, string>();
        public void Read(PrivateCopy copy, ScanRecord record, CancellationToken stop = default) => record.Read = Works ? ReadState.Read : throw new System.ComponentModel.Win32Exception(5);
    }

    private static GameGuard Guard(TestPc pc, Programs programs, double mostPause = 30) =>
        new(pc.Keeper, programs, () => pc.Settings, pc.Data, MasterKey.Open(pc.Data), l => { lock (pc.Log) { pc.Log.Add(l); } }, TimeSpan.FromMilliseconds(200)) { MostPause = TimeSpan.FromSeconds(mostPause) };

    public static async Task Run(string work)
    {
        Checks.Section("What the separate reviewers found: what ran");
        WhatRan(work);
        Checks.Section("What the separate reviewers found: starting Minecraft");
        Starting(work);
        Checks.Section("What the separate reviewers found: settings");
        Settings(work);
        Checks.Section("What the separate reviewers found: mods and scans");
        Mods(work);
        await Engines(work);
        Reading();
        Checks.Section("What the separate reviewers found: updates");
        Updates(work);
    }

    private static void WhatRan(string work)
    {
        const string bad = "x KNOWN";
        using (var pc = new TestPc(work))
        {
            var programs = new Programs();
            using var guard = Guard(pc, programs);
            pc.Keeper.Paused = true;
            pc.Engines[TestPc.Sha(bad)] = 30;
            pc.Put("x.jar", bad);
            var game = programs.All[5] = new Game(5, pc.Game);
            guard.JavaStarted(5).Wait();
            Checks.That("while protection is paused, a game isn't stopped, but Theseus knows that it runs", game.Did.Count == 0 && guard.Playing && File.Exists(Path.Combine(pc.Mods, "x.jar")), game.What);
            pc.Keeper.Paused = false;
            pc.Run();
            SpinWait.SpinUntil(() => game.HasEnded, 3000);
            pc.Run(3);
            Checks.That("after the pause, a dangerous mod in that game closes it, and the user hears that it ran", game.What == "asked" && pc.InQuarantine is [{ Ran: true }] && pc.Notices.Any(n => n.Kind == NoticeKind.DangerousRan), game.What + " " + pc.State);
        }

        foreach (bool restarted in new[] { false, true })
        {
            using var pc = new TestPc(work);
            if (restarted)
            {
                pc.Keeper.Dispose();
            }
            else
            {
                pc.Keeper.Paused = true;
                pc.Run(2);
            }

            pc.Put("x.jar", bad);
            Thread.Sleep(50);
            pc.Put("latest.log", "played", Path.Combine(pc.Game, "logs")); // Minecraft ran with it, and closed again
            if (restarted)
            {
                pc.Start();
            }

            pc.Keeper.Paused = false;
            pc.Run();
            Checks.That($"a mod that came and ran while Theseus was {(restarted ? "off" : "paused")} isn't called one that never ran", pc.InQuarantine is [{ Ran: true }] && pc.Notices is [{ Kind: NoticeKind.DangerousRan }], pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.Put("latest.log", "played", Path.Combine(pc.Game, "logs"));
            Thread.Sleep(50);
            pc.Put("x.jar", bad);
            pc.Run();
            Checks.That("and one that came later still is", pc.InQuarantine is [{ Ran: false }] && pc.Notices is [{ Kind: NoticeKind.DangerousBlocked }], pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.Put("x.jar", Good);
            pc.Run();
            pc.Keeper.Dispose();
            pc.Put("latest.log", "played", Path.Combine(pc.Game, "logs"));
            File.SetLastWriteTimeUtc(Path.Combine(pc.Game, "logs", "latest.log"), pc.Clock.Now.UtcDateTime.AddMinutes(5)); // Minecraft ran while Theseus was off
            pc.Start();
            pc.Run();
            pc.Engines[TestPc.Sha(Good)] = 30;
            pc.Clock.Now += TimeSpan.FromDays(8);
            pc.Run(20);
            Checks.That("a mod that Theseus knew, and that was played with while it was off, counts as one that ran", pc.InQuarantine is [{ Ran: true }], pc.State);
        }

        // "Ask me first": the user played with a mod that Theseus had called dangerous. Then Theseus starts again.
        using (var pc = new TestPc(work, settings: new GuardSettings { WhenDangerous = WhenDangerous.AskMeFirst }))
        {
            pc.Engines[TestPc.Sha(Good)] = 30;
            pc.Put("x.jar", Good);
            pc.Run();
            pc.Keeper.UseAnyway(TestPc.Sha(Good));
            pc.Run();
            var programs = new Programs();
            var game = programs.All[5] = new Game(5, pc.Game) { Started = pc.Clock.Now.UtcDateTime.AddMinutes(5) };
            pc.Clock.Now += TimeSpan.FromMinutes(10);
            using var guard = Guard(pc, programs);
            pc.Run();
            Thread.Sleep(300);
            Checks.That("a game with a mod that the user chose to play with isn't closed after a restart of Theseus", guard.Playing && game.Did.Count == 0, game.What + " " + pc.State);
        }
    }

    private static void Starting(string work)
    {
        using (var pc = new TestPc(work))
        {
            var programs = new Programs();
            using var guard = Guard(pc, programs);
            string path = pc.Put("x.jar", "x DANGEROUS");
            StartAnswer? answer = null;
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                bool allowed = false;
                for (int i = 0; i < 8; i++)
                {
                    pc.Clock.Now += TimeSpan.FromSeconds(20);
                    pc.Keeper.Step();
                    answer = pc.Keeper.MayStart(pc.Mods);
                    allowed |= answer.Allowed;
                }

                Checks.That("Minecraft doesn't start with a new mod that another program keeps closed", !allowed && pc.Notices is [{ Kind: NoticeKind.MinecraftStopped }], pc.State);
                Checks.That("the notification can say which one, and that there's no old version to play with", pc.Keeper.Waiting(pc.Mods) is { Mods.Count: 0, Closed: ["x.jar"], HasOld: false, SecondsLeft: null });
                pc.Keeper.PlayWith(pc.Mods);
                bool now = pc.Keeper.MayStart(pc.Mods).Allowed;
                pc.Keeper.Dispose();
                pc.Start();
                for (int i = 0; i < 8; i++)
                {
                    pc.Clock.Now += TimeSpan.FromSeconds(20);
                    pc.Keeper.Step();
                }

                Checks.That("unless the user says so, also after a restart of Theseus", now && pc.Keeper.MayStart(pc.Mods).Allowed && pc.Keeper.Waiting(pc.Mods) is null, pc.State);
            }

            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run();
            Checks.That("as soon as it can be read, it's scanned like any other", pc.InQuarantine is [{ Name: "x.jar" }], pc.State);
        }

        using (var pc = new TestPc(work))
        {
            var programs = new Programs();
            using var guard = Guard(pc, programs);
            pc.Put("x.jar", "x DANGEROUS");
            StopPoint.Reached = _ => throw new IOException("There is not enough space on the disk");
            var game = programs.All[5] = new Game(5, pc.Game);
            guard.JavaStarted(5).Wait();
            StopPoint.Reached = null;
            Checks.That("with a full disk, Minecraft is still stopped while a new mod isn't scanned", game.What == "paused, ended", game.What + " " + pc.State);
            pc.Run();
            Checks.That("and everything goes on when there's room again", pc.InQuarantine is [{ Name: "x.jar" }], pc.State);
        }

        using (var pc = new TestPc(work))
        {
            var programs = new Programs();
            using var guard = Guard(pc, programs, mostPause: 0.2);
            pc.Reader.Go.Reset();
            pc.Put("x.jar", "x KNOWN");
            using var started = new ManualResetEventSlim();
            var busy = Task.Run(() => pc.Keeper.Show((_, _, _) =>
            {
                started.Set();
                Thread.Sleep(900);
                return 1;
            })); // stands for a very slow disk
            started.Wait();
            var game = programs.All[5] = new Game(5, pc.Game);
            guard.JavaStarted(5).Wait();
            SpinWait.SpinUntil(() => game.HasEnded, 3000);
            busy.Wait();
            Checks.That("a game that went on because deciding took too long gets to save before it closes", game.What == "paused, resumed, asked", game.What);
            pc.Reader.Go.Set();
            pc.Run(20);
            Checks.That("and a mod that it loaded in the meantime counts as one that ran", pc.InQuarantine is [{ Ran: true }] && pc.Notices.Any(n => n.Kind == NoticeKind.DangerousRan), pc.State);
        }
    }

    private static (string Game, string Data, SettingsKeeper Keeper, PretendClock Clock) SettingsPc(string work, string name)
    {
        string game = Path.Combine(work, name, "game"), data = Path.Combine(work, name, "data");
        Directory.CreateDirectory(Path.Combine(game, "config"));
        Directory.CreateDirectory(data);
        var clock = new PretendClock(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));
        return (game, data, new SettingsKeeper(Path.Combine(data, "backups"), MasterKey.Open(data), (_, _) => null, _ => { }, clock), clock);
    }

    private static void Settings(string work)
    {
        {
            var (game, _, keeper, clock) = SettingsPc(work, "crashes");
            string options = Path.Combine(game, "options.txt");
            const string good = "fov:90\nrenderDistance:24\n", broken = "fov:70\nrenderDistance:12\n";
            File.WriteAllText(options, good);
            keeper.Save(game);
            bool always = true;
            for (int crash = 0; crash < 8; crash++)
            {
                clock.Now += TimeSpan.FromMinutes(5);
                File.WriteAllText(options, broken); // each crash resets them
                keeper.Restore(keeper.Last(game)!.Id);
                always &= File.ReadAllText(options) == good;
            }

            Checks.That("eight crashes in a row: the good settings come back every time", always && keeper.Of(game).Count <= SettingsKeeper.Keep && keeper.Changes(keeper.Last(game)!.Id).Count == 0, File.ReadAllText(options));

            File.WriteAllText(options, "fov:50\n");
            clock.Now += TimeSpan.FromMinutes(5);
            var chosen = keeper.Save(game)!;
            File.WriteAllText(options, "fov:60\n");
            clock.Now += TimeSpan.FromMinutes(5);
            keeper.Save(game);
            keeper.Restore(chosen.Id);
            Checks.That("when the user goes back to an older copy, that's the one it's compared with", keeper.Last(game)!.Id == chosen.Id && File.ReadAllText(options) == "fov:50\n");
        }

        var odd1 = SettingsReader.Read("a.yml", System.Text.Encoding.UTF8.GetBytes("""
            path: "C:\\new \"x\" and\\n"
            """));
        Checks.That("a backslash in a settings file is shown the way it is", odd1?["path"] == @"C:\new ""x"" and\n", odd1?["path"] ?? "");

        {
            var (game, _, keeper, _) = SettingsPc(work, "stuck");
            string one = Path.Combine(game, "config", "a.json"), odd = Path.Combine(game, "config", "b");
            File.WriteAllText(one, "{\"x\":1}");
            File.WriteAllText(odd, "1");
            var copy = keeper.Save(game)!;
            File.WriteAllText(one, "{\"x\":2}");
            File.Delete(odd);
            Directory.CreateDirectory(odd); // the mod's new version uses a folder with that name
            string told = "";
            try
            {
                keeper.Restore(copy.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                told = ex.Message;
            }

            bool asBefore = File.ReadAllText(one) == "{\"x\":2}";
            File.WriteAllText(one, "{\"x\":3}");
            Checks.That("a restore that can't be finished changes nothing, says so, and isn't tried over and over", told.Length > 0 && asBefore && !keeper.FinishRestore() && Directory.GetFiles(Path.Combine(game, "config")).Length == 1 && File.ReadAllText(one) == "{\"x\":3}", told + File.ReadAllText(one));
        }

        {
            var (game, data, keeper, clock) = SettingsPc(work, "power cut");
            string one = Path.Combine(game, "config", "a.json"), two = Path.Combine(game, "config", "b.json");
            File.WriteAllText(one, "{\"x\":1}");
            File.WriteAllText(two, "{\"x\":1}");
            var copy = keeper.Save(game)!;
            File.WriteAllText(one, "{\"x\":2}");
            File.WriteAllText(two, "{\"x\":2}");
            StopPoint.Reached = n => { if (n == "b-put-one") { throw new InvalidOperationException("power cut"); } };
            try
            {
                keeper.Restore(copy.Id);
            }
            catch (InvalidOperationException)
            {
                // The power is gone.
            }

            StopPoint.Reached = null;
            var next = new SettingsKeeper(Path.Combine(data, "backups"), MasterKey.Open(data), (_, _) => null, _ => { }, clock);
            bool finished = next.FinishRestore();
            Checks.That("one that a power cut stopped is still finished", finished && File.ReadAllText(one) == "{\"x\":1}" && File.ReadAllText(two) == "{\"x\":1}" && next.Last(game)!.Id == copy.Id);
        }
    }

    private static void Mods(string work)
    {
        using (var pc = new TestPc(work))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Run(4);
            bool held = pc.InMods is ["a.jar.disabled"];
            Directory.Move(pc.Mods, pc.Mods + "-away"); // a USB drive that's unplugged
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run(8);
            Directory.Move(pc.Mods + "-away", pc.Mods);
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run(20);
            Checks.That("a held mod that passed while its drive was away comes back with the drive", held && pc.Has(Good, "a.jar") && pc.Held.Length == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string other = Path.Combine(pc.Root, "game2", "mods");
            pc.Settings = pc.Settings with { ModsFolders = [pc.Mods, other] };
            pc.Put("a.jar", Good, other);
            pc.Run();
            pc.Settings = pc.Settings with { ModsFolders = [pc.Mods] };
            pc.Run();
            pc.Engines[TestPc.Sha(Good)] = 5;
            pc.Clock.Now += TimeSpan.FromDays(8);
            pc.Run(20);
            Checks.That("nothing is taken out of a folder that the user removed from scanning", File.Exists(Path.Combine(other, "a.jar")) && pc.InQuarantine.Length == 0, pc.State);
            pc.Settings = pc.Settings with { ModsFolders = [pc.Mods, other] };
            pc.Run(20);
            Checks.That("until the user adds it again", pc.InQuarantine is [{ Name: "a.jar" }], pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Run(4);
            pc.Clock.Now -= TimeSpan.FromHours(8);
            pc.VirusTotalCode = 200;
            pc.Run(200); // less than 7 minutes
            Checks.That("when the clock goes back 8 hours, a mod doesn't wait 8 hours longer", pc.Has(Good, "a.jar"), pc.State);
        }

        using (var pc = new TestPc(work, settings: new GuardSettings { Scan = new ScanSettings { UseVirusTotal = false, UseModrinth = false } }))
        {
            pc.Put("a.jar", Good);
            pc.Run();
            int before = pc.Keeper.History().Count;
            pc.Clock.Now += TimeSpan.FromDays(8);
            pc.Run(30);
            Checks.That("without VirusTotal and Modrinth there's nothing to re-check, so History doesn't fill up", pc.Keeper.History().Count == before, pc.Keeper.History()[0].Text);
        }

        var reader = new NoReader();
        using (var pc = new TestPc(work, installed: false) { RealReader = reader })
        {
            pc.Start();
            pc.Run();
            pc.Put("a.jar", Good);
            pc.Run(4);
            bool down = pc.Keeper.Troubles.Scanner;
            reader.Works = true;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run();
            Checks.That("when the scanner can't start, the Dashboard can say so, until it works again", down && !pc.Keeper.Troubles.Scanner && pc.Has(Good, "a.jar"), pc.State);
        }
    }

    private static async Task Engines(string work)
    {
        string folder = Path.Combine(work, "no engines");
        Directory.CreateDirectory(folder);
        using var web = new Web(new PretendInternet(_ => (200, "{\"data\":{\"attributes\":{\"last_analysis_stats\":{\"malicious\":0,\"suspicious\":0,\"undetected\":0,\"harmless\":0,\"timeout\":0}}}}")));
        var record = new ScanRecord { Sha256 = "x", Read = ReadState.Read, Modrinth = Answer.Known };
        await new VirusTotal(web, new SealedTable<VirusTotalUse>(Path.Combine(folder, "vt.txt"), new byte[32]), () => "k").Ask(record);
        Checks.That("\"0 of 0 engines\" is no pass: no antivirus program has seen the file yet", record.VirusTotal == Answer.NeverSeen && Judge.Decide(record, new ScanSettings()).Outcome == Outcome.CleanButNew);
    }

    private static void Reading()
    {
        static Opener.ModId? Info(string file, string text) => Opener.ModIds.Read(file, System.Text.Encoding.UTF8.GetBytes(text));
        var forge = Info("META-INF/mods.toml", "# like [[mods]]\n[[mods]] # the mod\n# see [[docs]]\nmodId=\"lamp\"\nversion='1.2'\ndisplayName=\"Joe's Lamp\"\n[[dependencies.lamp]]\nmodId=\"shade\"\nmandatory=true\n");
        Checks.That("brackets in a comment and an apostrophe in a name don't confuse it", forge is { Id: "lamp", Version: "1.2", Name: "Joe's Lamp", Needs: ["shade"] }, forge?.ToString() ?? "");
        Checks.That("the name of a Quilt mod is found", Info("quilt.mod.json", "{\"quilt_loader\":{\"id\":\"lamp\",\"version\":\"1\",\"metadata\":{\"name\":\"Lamp\"}}}") is { Id: "lamp", Name: "Lamp" });

        // A piece of Java code with three texts: a class called Lamp, "a", an empty letter and "b", and an emoji in two halves.
        byte[] code = [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 65, 0, 7, 1, 0, 4, .. "Lamp"u8, 7, 0, 1, 1, 0, 4, 0x61, 0xC0, 0x80, 0x62, 8, 0, 3, 1, 0, 6, 0xED, 0xA0, 0xBD, 0xED, 0xB8, 0x80, 8, 0, 5, 0, 0, 0, 2, 0, 0];
        var read = Opener.ClassFile.Read(code);
        Checks.That("names and texts are read the way Java writes them", read is not null && read.UsedClasses is ["Lamp"] && read.Name == "Lamp" && read.Texts.SequenceEqual(["a\0b", "\U0001F600"]), string.Join(", ", read?.Texts ?? []));
    }

    private static TestPc WithUpdate(string work, out string path)
    {
        var pc = new TestPc(work);
        pc.Put("latest.log", "[main/INFO]: Loading Minecraft 1.21.1 with Fabric Loader 0.16.9\n", Path.Combine(pc.Game, "logs"));
        pc.Modrinth.Versions.AddRange([new("lamp", "1.0", "gives=lamp v=1.0", "lamp-1.jar") { Published = new(2026, 1, 1) }, new("lamp", "2.0", "gives=lamp v=2.0", "lamp-2.jar")]);
        path = pc.Put("lamp-1.jar", "gives=lamp v=1.0");
        pc.Run();
        pc.Keeper.CheckForUpdates();
        pc.Run();
        return pc;
    }

    private static void Updates(string work)
    {
        using (var pc = WithUpdate(work, out string path))
        {
            StopPoint.Reached = n =>
            {
                if (n == "u-downloaded")
                {
                    Array.ForEach(Directory.GetFiles(Path.Combine(pc.Data, "updates")), File.Delete); // another antivirus program
                }
            };
            pc.Keeper.UpdateMods([path]);
            pc.Run(200);
            StopPoint.Reached = null;
            Checks.That($"a download that something else keeps removing is given up after {pc.Modrinth.Downloads} tries", pc.Modrinth.Downloads is > 1 and < 10 && pc.InMods is ["lamp-1.jar"], pc.State);
        }

        string root;
        using (var pc = WithUpdate(work, out string path))
        {
            root = pc.Root;
            pc.Keeper.UpdateMods([path]);
            StopPoint.Reached = n => { if (n == "u-old-off") { throw new InvalidOperationException("power cut"); } };
            try
            {
                pc.Run();
            }
            catch (InvalidOperationException)
            {
                // The power is gone.
            }

            StopPoint.Reached = null;
        }

        HalfUpdateOfADeletedGame(work);
        string game = Path.Combine(root, "game"), away = Path.Combine(root, "unplugged");
        Directory.Move(game, away);
        using (var pc = new TestPc(work, installed: false, again: root))
        {
            Directory.Delete(pc.Game, true); // the test made it
            pc.Start();
            pc.Run();
            Directory.Move(away, pc.Game);
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run(40);
            Checks.That("a power cut in the middle of an update, and the drive is away at the next start: one version is there in the end", pc.InMods is ["lamp-2.jar"] or ["lamp-1.jar"], pc.State);
        }
    }

    private static void HalfUpdateOfADeletedGame(string work)
    {
        string root;
        using (var pc = WithUpdate(work, out string path))
        {
            root = pc.Root;
            pc.Keeper.UpdateMods([path]);
            StopPoint.Reached = n => { if (n == "u-old-off") { throw new InvalidOperationException("power cut"); } };
            try
            {
                pc.Run();
            }
            catch (InvalidOperationException)
            {
                // The power is gone.
            }

            StopPoint.Reached = null;
        }

        using (var pc = new TestPc(work, installed: false, again: root))
        {
            Directory.Delete(pc.Game, true); // the user deleted that game, and plays another one
            string other = Path.Combine(root, "game2", "mods");
            pc.Settings = pc.Settings with { ModsFolders = [pc.Mods, other] };
            pc.Modrinth.Versions.AddRange([new("lamp", "1.0", "gives=lamp v=1.0", "lamp-1.jar") { Published = new(2026, 1, 1) }, new("lamp", "2.0", "gives=lamp v=2.0", "lamp-2.jar")]);
            pc.Put("latest.log", "[main/INFO]: Loading Minecraft 1.21.1 with Fabric Loader 0.16.9\n", Path.Combine(root, "game2", "logs"));
            string mine = pc.Put("lamp-1.jar", "gives=lamp v=1.0", other);
            pc.Start();
            pc.Run();
            for (int i = 0; i < 9; i++)
            {
                pc.Clock.Now += TimeSpan.FromDays(1);
                pc.Run(4);
            }

            pc.Keeper.CheckForUpdates();
            pc.Run();
            pc.Keeper.UpdateMods([mine]);
            pc.Run(20);
            Checks.That("a half update of a game that was deleted doesn't keep other games from being updated", Directory.GetFiles(other) is [var one] && Path.GetFileName(one) == "lamp-2.jar", string.Join(", ", Directory.GetFiles(other).Select(Path.GetFileName)) + " " + string.Join(" | ", pc.Log.TakeLast(6)));
        }
    }
}
