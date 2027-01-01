using Theseus.Core.Games;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>Stage 3: finding Minecraft, blocking it during a scan, and closing it.</summary>
internal static class GameTests
{
    private const string Good = "a good mod", Fabric = "net.fabricmc.loader.impl.launch.knot.KnotClient";

    public static void Run(string work)
    {
        Finding(work);
        Blocking(work);
        Closing(work);
        Ending(work);
        if (OperatingSystem.IsWindows())
        {
            WindowsGameTests.Run(work);
        }
    }

    private sealed class PretendGame(int id, string commandLine, string folder) : IProgram
    {
        private readonly TaskCompletionSource _ended = new();

        public List<string> Did { get; } = [];
        public bool ClosesWhenAsked { get; init; } = true;
        public int Id => id;
        public DateTime Started { get; init; } = new(2027, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        public string CommandLine => commandLine;
        public string Folder => folder;
        public bool HasEnded => _ended.Task.IsCompleted;
        public Task Ended => _ended.Task;
        public int Code { get; set; }
        public int? ExitCode => HasEnded ? Code : null;

        public bool Pause()
        {
            Did.Add("paused");
            return true;
        }

        public void Resume() => Did.Add("resumed");

        public bool AskToClose()
        {
            Did.Add("asked");
            if (ClosesWhenAsked)
            {
                _ended.TrySetResult();
            }

            return true;
        }

        public void End()
        {
            Did.Add("ended");
            _ended.TrySetResult();
        }

        public void Quit() => _ended.TrySetResult();
        public void Dispose() { }
    }

    private sealed class PretendPrograms : IPrograms
    {
        public Dictionary<int, PretendGame> All { get; } = [];
        public List<int> Running { get; } = [];
        public IProgram? Open(int id) => All.GetValueOrDefault(id);
        public IReadOnlyList<int> RunningJava() => Running;
    }

    private static string Command(string main, string? game) => $"\"C:\\Program Files\\Java\\bin\\javaw.exe\" -Xmx4G -cp \"a.jar;b.jar\" {main} --username Player{(game is null ? "" : $" --gameDir \"{game}\"")} --assetsDir x";

    private static void Finding(string work)
    {
        Checks.Section("Recognizing Minecraft");
        string at = Path.GetFullPath(Path.Combine(work, "some game")), start = Path.GetFullPath(work);
        foreach (string main in new[] { "net.minecraft.client.main.Main", Fabric, "cpw.mods.bootstraplauncher.BootstrapLauncher", "net.neoforged.fml.startup.Client", "net.minecraft.launchwrapper.Launch", "org.quiltmc.loader.impl.launch.knot.KnotClient" })
        {
            Checks.That(main, GameCommand.GameFolder(Command(main, at), start) == at);
        }

        Checks.That("Prism Launcher only gives the folder it starts in", GameCommand.GameFolder("javaw -Xms512m -cp NewLaunch.jar org.prismlauncher.EntryPoint", at) == at);
        Checks.That("another Java program isn't Minecraft", GameCommand.GameFolder("javaw.exe -jar C:\\tool.jar --gameDir x", start) is null && GameCommand.GameFolder("java.exe -cp x com.example.Main", start) is null);
        Checks.That("a Minecraft server isn't the game", GameCommand.GameFolder("java -Xmx2G -jar server.jar nogui", at) is null && GameCommand.GameFolder("java -cp x net.fabricmc.loader.impl.launch.knot.KnotServer", at) is null);
        Checks.That("a name in another place doesn't count", GameCommand.GameFolder($"java -cp x com.example.Main {Fabric}", at) is null);

        string file = Path.Combine(work, "launch args.txt");
        File.WriteAllText(file, $"# made by a launcher\n-Xmx2G \"-Dname=a b\"\n-cp \"one.jar;\\\n   two.jar\"\n{Fabric}\n--gameDir \"{at.Replace("\\", "\\\\")}\"\n");
        Checks.That("everything hidden in an argument file", GameCommand.GameFolder($"java.exe \"@{file}\"", start) == at, GameCommand.GameFolder($"java.exe \"@{file}\"", start) ?? "nothing");
        Checks.That("quotes and backslashes in an argument file", GameCommand.SplitArgumentFile("a \"b \\\"c\\\\d\" 'e f' # note\ng").SequenceEqual(["a", "b \"c\\d", "e f", "g"]));
        Checks.That("quotes and backslashes in a command line", GameCommand.Split("\"C:\\a b\\java.exe\" \"x\\\\\" y\\\"z \"\"").SequenceEqual(["C:\\a b\\java.exe", "x\\", "y\"z", ""]));
    }

    private static GameGuard Guard(TestPc pc, PretendPrograms programs) =>
        new(pc.Keeper, programs, () => pc.Settings, pc.Data, MasterKey.Open(pc.Data), l => { lock (pc.Log) { pc.Log.Add(l); } }, TimeSpan.FromMilliseconds(200));

    private static PretendGame Launch(GameGuard guard, PretendPrograms programs, string folder, bool closes = true)
    {
        int id = programs.All.Count + 100;
        var game = programs.All[id] = new PretendGame(id, Command(Fabric, folder), folder) { ClosesWhenAsked = closes };
        guard.JavaStarted(id).Wait();
        return game;
    }

    private static void Blocking(string work)
    {
        Checks.Section("Blocking Minecraft during a scan");
        using (var pc = new TestPc(work))
        {
            var programs = new PretendPrograms();
            using var guard = Guard(pc, programs);
            pc.Put("old.jar", Good);
            pc.Run();
            var game = Launch(guard, programs, pc.Game);
            Checks.That("every mod is scanned: it's paused for a moment and goes on", game.Did.SequenceEqual(["paused", "resumed"]) && guard.Playing, string.Join(", ", game.Did));
            Checks.That("the mods it loads are remembered as having run", pc.Keeper.Show((m, _, _) => m.Mods[TestPc.Sha(Good)].Ran is not null));
            game.Quit();
            SpinWait.SpinUntil(() => !guard.Playing, 2000);
            Checks.That("Theseus notices when it closes", !guard.Playing);

            pc.Reader.Go.Reset();
            pc.Put("new.jar", "new");
            game = Launch(guard, programs, pc.Game);
            Checks.That("a new mod that Theseus hadn't even noticed yet: held and stopped before any mod loads", game.Did.SequenceEqual(["paused", "ended"]) && pc.InMods.SequenceEqual(["new.jar.disabled", "old.jar"]), pc.State);
            Checks.That("the notice is about that mod and that game", pc.Notices is [{ Kind: NoticeKind.MinecraftStopped } n] && n.Folder == pc.Mods && n.Mods.SequenceEqual([TestPc.Sha("new")]), pc.State);
            var answer = pc.Keeper.MayStart(pc.Mods);
            Checks.That("the time left is a few seconds for one mod", answer.TimeLeft is { TotalSeconds: > 1 and < 60 }, answer.TimeLeft.ToString() ?? "");
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("when the scan is done, the user hears that they can play", pc.Notices is [{ Kind: NoticeKind.ReadyToPlay }] && pc.InMods.SequenceEqual(["new.jar", "old.jar"]), pc.State);
            game = Launch(guard, programs, pc.Game);
            Checks.That("and then it starts", game.Did.SequenceEqual(["paused", "resumed"]) && pc.Notices.Length == 0, pc.State);
            game.Quit();

            foreach (bool with in new[] { true, false })
            {
                string content = with ? "with" : "without", name = content + ".jar";
                pc.Reader.Go.Reset();
                pc.Put(name, content);
                Launch(guard, programs, pc.Game);
                if (with)
                {
                    pc.Keeper.PlayWith(pc.Mods);
                }
                else
                {
                    pc.Keeper.PlayWithout(pc.Mods);
                }

                game = Launch(guard, programs, pc.Game);
                Checks.That(with ? "\"Play with this mod\" lets it in before its scan is done" : "\"Play without this mod\" keeps it held and lets Minecraft start",
                    game.Did.SequenceEqual(["paused", "resumed"]) && pc.InMods.Contains(with ? name : name + ".disabled") && pc.Notices.Length == 0, pc.State);
                game.Quit();
                pc.Reader.Go.Set();
                pc.Run();
                Checks.That("  its scan still finishes, and it's in", pc.InMods.Contains(name) && !pc.Told.Skip(3).Any(t => t.Kind == NoticeKind.ReadyToPlay), pc.State);
            }

            pc.Reader.Go.Reset();
            pc.Put("again.jar", "again");
            pc.Settings = pc.Settings with { BlockDuringScan = false };
            game = Launch(guard, programs, pc.Game);
            Checks.That("switched off, it never stops the game, and the new mod is still held", game.Did.SequenceEqual(["paused", "resumed"]) && pc.InMods.Contains("again.jar.disabled"), pc.State);
            game.Quit();
            pc.Settings = pc.Settings with { BlockDuringScan = true };
            game = Launch(guard, programs, Path.Combine(work, "somewhere else"));
            Checks.That("a game in a folder that Theseus doesn't scan is left alone", game.Did.SequenceEqual(["paused", "resumed"]) && !guard.Playing, string.Join(", ", game.Did));
            var other = programs.All[999] = new PretendGame(999, "java.exe -jar tool.jar", work);
            guard.JavaStarted(999).Wait();
            Checks.That("another Java program goes right on", other.Did.SequenceEqual(["paused", "resumed"]));
            pc.Reader.Go.Set();
        }

        using (var pc = new TestPc(work, installed: false))
        {
            for (int i = 0; i < 9; i++)
            {
                pc.Put($"old{i}.jar", "old " + i);
            }

            pc.Start();
            pc.Run(2);
            var programs = new PretendPrograms();
            using var guard = Guard(pc, programs);
            var game = Launch(guard, programs, pc.Game);
            var answer = pc.Keeper.MayStart(pc.Mods);
            Checks.That("the first scan after installing says to wait", game.Did.SequenceEqual(["paused", "ended"]) && answer is { FirstScan: true, TimeLeft.TotalMinutes: > 0.5 and < 4 } && !pc.InMods.Any(f => f.EndsWith(".disabled")), $"{answer.TimeLeft}; {pc.State}");
            pc.Run(80);
            pc.Keeper.FullScan();
            pc.Keeper.Step();
            game = Launch(guard, programs, pc.Game);
            Checks.That("during a later full scan the user can keep playing", game.Did.SequenceEqual(["paused", "resumed"]), string.Join(", ", game.Did));
        }

        using (var pc = new TestPc(work))
        {
            var key = MasterKey.Open(pc.Data);
            var table = new SealedTable<PausedList>(Path.Combine(pc.Data, "paused.txt"), key.For("paused"));
            var programs = new PretendPrograms();
            var game = programs.All[7] = new PretendGame(7, Command(Fabric, pc.Game), pc.Game);
            var stranger = programs.All[8] = new PretendGame(8, "java x", pc.Game) { Started = DateTime.UtcNow };
            table.Data.Games.AddRange([new PausedGame(7, game.Started), new PausedGame(8, game.Started)]);
            table.Save();
            programs.Running.Add(7);
            using var guard = Guard(pc, programs);
            Checks.That("Theseus was stopped while a game was paused: it goes on after the restart", game.Did.SequenceEqual(["resumed"]) && stranger.Did.Count == 0, string.Join(", ", game.Did));
            Checks.That("and a game that was already running is recognized", guard.Playing);
        }
    }

    private static void Ending(string work)
    {
        Checks.Section("How Minecraft ended");
        using var pc = new TestPc(work);
        pc.Put("good.jar", Good);
        pc.Run();
        var programs = new PretendPrograms();
        var ends = new List<GameEnd>();
        int next = 100;
        GameGuard Guard(string boot)
        {
            var guard = new GameGuard(pc.Keeper, programs, () => pc.Settings, pc.Data, MasterKey.Open(pc.Data), _ => { }, TimeSpan.FromMilliseconds(50), boot);
            guard.Ended += ends.Add;
            return guard;
        }

        PretendGame Play(GameGuard guard, bool closes = true)
        {
            var game = new PretendGame(++next, Command(Fabric, pc.Game), pc.Root) { ClosesWhenAsked = closes, Started = DateTime.UtcNow };
            programs.All[game.Id] = game;
            guard.JavaStarted(game.Id).Wait();
            return game;
        }

        bool Last(bool crashed) => SpinWait.SpinUntil(() => ends.Count > 0, 5000) && ends is [var end] && end.Crashed == crashed && end.Folder == pc.Mods;
        using (var guard = Guard("one"))
        {
            Play(guard).Quit();
            Checks.That("closed normally", Last(false));
            ends.Clear();
            var bad = Play(guard);
            bad.Code = 1;
            bad.Quit();
            Checks.That("it ended with an error number", Last(true));
            ends.Clear();
            var report = Play(guard);
            string file = pc.Put("crash-2027.txt", "x", Path.Combine(pc.Game, "crash-reports"));
            report.Quit();
            Checks.That("it left a crash report", Last(true));
            File.Delete(file);
            ends.Clear();
            var java = Play(guard);
            file = pc.Put("hs_err_pid1.log", "x", pc.Game);
            java.Quit();
            Checks.That("Java itself crashed", Last(true));
            File.Delete(file);
            ends.Clear();
            Play(guard, closes: false);
            guard.CloseNow().Wait();
            Checks.That("it was forced to close", Last(true));
            ends.Clear();
            Play(guard);
            Checks.That("nothing ended while it's running", guard.EndedBefore.Count == 0 && ends.Count == 0);
        }

        programs.All.Clear();
        using (var guard = Guard("one"))
        {
            Checks.That("it closed while Theseus was off", guard.EndedBefore is [{ Crashed: false }]);
            Play(guard);
        }

        programs.All.Clear();
        using (var guard = Guard("two"))
        {
            Checks.That("the PC went down while it was running", guard.EndedBefore is [{ Crashed: true }]);
        }

        using (var guard = Guard("two"))
        {
            Checks.That("and that's only said once", guard.EndedBefore.Count == 0);
        }
    }

    private static void Closing(string work)
    {
        Checks.Section("Closing Minecraft");
        bool Closes(int engines, bool known, int? at, int strictness = 4) => GameGuard.ClosesTheGame(
            new ScanRecord { Sha256 = "", EnginesFlagged = engines, KnownMalware = known }, new GuardSettings { CloseAt = at, Scan = new ScanSettings { Strictness = strictness } });
        Checks.That("5 flags by default: 5 close the game, 4 don't", Closes(5, false, 5) && !Closes(4, false, 5));
        Checks.That("3 and 7 flags", Closes(4, false, 3) && !Closes(6, false, 7) && Closes(7, false, 7));
        Checks.That("never lower than the number that quarantines", !Closes(3, false, 3, strictness: 6) && Closes(6, false, 3, strictness: 6));
        Checks.That("an exact match with known malware always counts", Closes(0, true, 7));
        Checks.That("only the Theseus scanner: the user is asked", !Closes(0, false, 3));
        Checks.That("Ask me first: always", !Closes(60, true, null));

        foreach (var (what, content, engines, closes, does) in new (string, string, int, bool, string[])[]
        {
            ("enough engines flag a running mod: Minecraft is asked to close", "running", 8, true, ["paused", "resumed", "asked"]),
            ("if it doesn't close in time, it's forced to", "running", 8, false, ["paused", "resumed", "asked", "ended"]),
            ("known malware: it's closed too", "running KNOWN", 0, true, ["paused", "resumed", "asked"])
        })
        {
            using var pc = new TestPc(work);
            var programs = new PretendPrograms();
            using var guard = Guard(pc, programs);
            pc.Reader.Go.Reset();
            pc.VirusTotalCode = 503;
            pc.Put("x.jar", content);
            Launch(guard, programs, pc.Game);
            pc.Keeper.PlayWith(pc.Mods);
            var game = Launch(guard, programs, pc.Game, closes);
            pc.Engines[TestPc.Sha(content)] = engines;
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Reader.Go.Set();
            pc.Run();
            SpinWait.SpinUntil(() => !guard.Playing, 5000);
            pc.Run(2);
            Checks.That(what, game.Did.SequenceEqual(does) && pc.InMods.Length == 0 && pc.InQuarantine is [{ Ran: true, Stage: QuarantineStage.Kept }] && pc.Notices is [{ Kind: NoticeKind.DangerousRan }], $"{string.Join(", ", game.Did)}; {pc.State}");
        }

        using (var pc = new TestPc(work))
        {
            var programs = new PretendPrograms();
            using var guard = Guard(pc, programs);
            pc.Reader.Go.Reset();
            pc.Put("x.jar", "running DANGEROUS");
            Launch(guard, programs, pc.Game);
            pc.Keeper.PlayWith(pc.Mods);
            var game = Launch(guard, programs, pc.Game);
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("only the Theseus scanner calls it dangerous: the game stays open and the user decides", game.Did.SequenceEqual(["paused", "resumed"]) && guard.Playing && pc.Notices is [{ Kind: NoticeKind.DangerousRan }], $"{string.Join(", ", game.Did)}; {pc.State}");
            guard.CloseNow().Wait();
            Checks.That("\"Close Minecraft\" on the notice closes it", game.Did is [.., "asked"] && !guard.Playing);
        }
    }
}
