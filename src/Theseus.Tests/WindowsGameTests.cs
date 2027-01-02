using System.Diagnostics;
using System.Runtime.Versioning;
using Theseus.Core.Games;
using Theseus.Core.Guarding;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>
/// Stage 3 on real Windows: files that are in use, folders that lead somewhere else, and a real Java program that behaves
/// like Minecraft. It holds its mods open the way the game does, and saves its world when its window is closed.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsGameTests
{
    private const string FakeGame = """
        package net.fabricmc.loader.impl.launch.knot;
        import java.io.*; import java.nio.file.*; import java.util.*;
        public class KnotClient {
          public static void main(String[] a) throws Exception {
            String game = "."; boolean stubborn = false;
            for (int i = 0; i < a.length; i++) { if (a[i].equals("--gameDir")) game = a[++i]; if (a[i].equals("--stubborn")) stubborn = true; }
            Path folder = Paths.get(game); boolean s = stubborn;
            Files.writeString(folder.resolve("started.txt"), "x");
            List<Object> open = new ArrayList<>(); StringBuilder names = new StringBuilder();
            for (File f : folder.resolve("mods").toFile().listFiles()) if (f.getName().endsWith(".jar")) { open.add(new RandomAccessFile(f, "r")); names.append(f.getName()).append(' '); }
            Files.writeString(folder.resolve("loaded.txt"), names.toString());
            java.awt.Frame w = new java.awt.Frame("Fake game");
            w.addWindowListener(new java.awt.event.WindowAdapter() { public void windowClosing(java.awt.event.WindowEvent e) {
              if (s) return;
              try { Files.writeString(folder.resolve("saved.txt"), "x"); } catch (IOException x) { }
              System.exit(0); } });
            w.setSize(300, 120); w.setVisible(true);
            Files.writeString(folder.resolve("window.txt"), "x");
            Thread.sleep(120000); System.out.print(open.size()); System.exit(1);
          }
        }
        """;

    private const string FakeLauncher = """
        package org.prismlauncher;
        public class EntryPoint { public static void main(String[] a) throws Exception { net.fabricmc.loader.impl.launch.knot.KnotClient.main(a); } }
        """;

    public static void Run(string work)
    {
        InUse(work);
        DownloadNotes(work);
        Elsewhere(work);
        RealGame(work);
    }

    private static void InUse(string work)
    {
        Checks.Section("Files that are in use");
        using var pc = new TestPc(work);
        string sha = TestPc.Sha("a mod");
        string path = pc.Put("x.jar", "a mod");
        pc.Run();
        pc.Keeper.MayStart(pc.Mods);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            pc.Engines[sha] = 9;
            pc.Keeper.FullScan();
            pc.Run();
            Checks.That("a dangerous mod in use is copied to Quarantine first, and can't be removed yet", File.Exists(path) && pc.InQuarantine is [{ Stage: QuarantineStage.Proved, Ran: true }], pc.State);
            Checks.That("the notice says it gets secured when Minecraft closes", pc.Notices is [{ Kind: NoticeKind.DangerousRan, WhenMinecraftCloses: true }], pc.State);
            pc.Start();
            Checks.That("a restart in the meantime changes nothing", File.Exists(path) && pc.InQuarantine is [{ Stage: QuarantineStage.Proved }], pc.State);
        }

        using (var kept = new TestPc(work))
        {
            string content = "a mod to keep", keep = kept.Put("keep.jar", content);
            kept.Run();
            kept.Keeper.MayStart(kept.Mods);
            using (new FileStream(keep, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                kept.Engines[TestPc.Sha(content)] = 9;
                kept.Keeper.FullScan();
                kept.Run();
                bool waiting = kept.InQuarantine is [{ Stage: QuarantineStage.Proved }];
                kept.Keeper.UseAnyway(TestPc.Sha(content));
                Checks.That("the user can still say no to that, and keep the mod", waiting && kept.InQuarantine.Length == 0 && kept.LockedCopies.Length == 0 && kept.Notices.Length == 0, kept.State);
            }

            kept.Keeper.GameClosed();
            kept.Run();
            Checks.That("then it stays when Minecraft closes", kept.Has(content, "keep.jar"), kept.State);

            using (new FileStream(kept.Put("locked.jar", "locked"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                kept.Run(3);
                Checks.That("a file that nobody may open yet is left alone", kept.InMods.Contains("locked.jar") && kept.Notices.Length == 0, kept.State);
            }

            kept.Clock.Now += TimeSpan.FromMinutes(6);
            kept.Run();
            Checks.That("and scanned later", kept.InMods.Contains("locked.jar") && kept.Keeper.Show((m, _, _) => m.Mods.ContainsKey(TestPc.Sha("locked"))), kept.State);
        }

        pc.Keeper.GameClosed();
        pc.Run(2);
        Checks.That("when Minecraft closes, it's secured", !File.Exists(path) && pc.InQuarantine is [{ Stage: QuarantineStage.Kept }] && pc.Notices is [{ WhenMinecraftCloses: false }] && pc.Told.Count(t => t.Kind == NoticeKind.DangerousRan) == 2, pc.State);

        path = pc.Put("readonly.jar", "another DANGEROUS");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        pc.Run();
        Checks.That("a read-only mod can be held and locked up too", !File.Exists(path) && pc.InMods.Length == 0 && pc.InQuarantine.Length == 2, pc.State);
    }

    private static void DownloadNotes(string work)
    {
        Checks.Section("Where a mod came from");
        foreach (var (site, kind, stays) in new (string, NoticeKind?, bool)[] { ("cdn.modrinth.com", null, false), ("mods.example.com", NoticeKind.UnfamiliarSite, false), ("modrlnth.com", NoticeKind.FakeSite, true) })
        {
            using var pc = new TestPc(work);
            string path = pc.Put("x.jar", "from " + site);
            File.WriteAllText(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://{site}/x.jar\r\n");
            pc.Run();
            Checks.That($"{site}: {(kind is null ? "no notice" : kind)}, and it {(stays ? "stays held although every scan passed" : "goes in after its scans")}",
                pc.InMods.SequenceEqual([stays ? "x.jar.disabled" : "x.jar"]) && pc.Notices.Select(n => (NoticeKind?)n.Kind).FirstOrDefault() == kind, pc.State);
            if (stays)
            {
                pc.Keeper.DeleteMod(pc.Held[0].Sha256);
                Checks.That("\"Delete the mod\" deletes it", pc.InMods.Length == 0 && pc.Held.Length == 0 && pc.Notices.Length == 0, pc.State);
            }
        }

        using (var pc = new TestPc(work))
        {
            string path = pc.Put("x.jar", "from a new site");
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://modrlnth.com/x.jar\r\n");
            pc.Run();
            pc.Settings = pc.Settings with { Scan = pc.Settings.Scan with { TrustedSites = ["modrlnth.com"] } };
            pc.Run(3);
            Checks.That("a site that the user trusts lets its held mods go on", pc.InMods.SequenceEqual(["x.jar"]), pc.State);
        }
    }

    private static void Elsewhere(string work)
    {
        Checks.Section("Folders that lead somewhere else");
        string windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "theseus-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(windows);
        try
        {
            File.WriteAllText(Path.Combine(windows, "x.jar"), "DANGEROUS");
            using var pc = new TestPc(work);
            Directory.Delete(pc.Mods);
            Link(pc.Mods, windows);
            pc.Run();
            Checks.That("a mods folder that suddenly leads into Windows: nothing there is touched", File.Exists(Path.Combine(windows, "x.jar")) && Directory.GetFiles(windows).Length == 1 && pc.InQuarantine.Length == 0, pc.State);
            Directory.Delete(pc.Mods);

            string other = Path.Combine(work, "on another disk");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "y.jar"), "DANGEROUS y");
            Link(pc.Mods, other);
            pc.Run();
            Checks.That("a mods folder that the user keeps somewhere else works normally", Directory.GetFiles(other).Length == 0 && pc.InQuarantine is [{ Name: "y.jar" }], pc.State);
            Checks.That("a game started through the other name is still recognized", pc.Keeper.ModsFolderOf(pc.Game) == pc.Mods);
            Directory.Delete(pc.Mods);
            Directory.CreateDirectory(pc.Mods);
        }
        finally
        {
            Directory.Delete(windows, true);
        }
    }

    private static void Link(string from, string to) =>
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{from}\" \"{to}\"") { CreateNoWindow = true })!.WaitForExit();

    internal static string? Java() => new[] { "JAVA_HOME_21_X64", "JAVA_HOME_17_X64", "JAVA_HOME_25_X64", "JAVA_HOME" }.Select(Environment.GetEnvironmentVariable)
        .FirstOrDefault(h => h is not null && File.Exists(Path.Combine(h, "bin", "javac.exe")));

    /// <summary>Builds the fake game into a folder, for the test of the installed program. Prints where Java is.</summary>
    public static int BuildInto(string folder)
    {
        if (Java() is not { } java || !Build(java, folder))
        {
            return 1;
        }

        Console.WriteLine(Path.Combine(java, "bin", "javaw.exe"));
        return 0;
    }

    internal static bool Build(string java, string classes)
    {
        Directory.CreateDirectory(classes);
        File.WriteAllText(Path.Combine(classes, "KnotClient.java"), FakeGame);
        File.WriteAllText(Path.Combine(classes, "EntryPoint.java"), FakeLauncher);
        using var made = Process.Start(new ProcessStartInfo(Path.Combine(java, "bin", "javac.exe"), ["-d", classes, Path.Combine(classes, "KnotClient.java"), Path.Combine(classes, "EntryPoint.java")]) { CreateNoWindow = true })!;
        made.WaitForExit();
        return made.ExitCode == 0;
    }

    private static void RealGame(string work)
    {
        Checks.Section("A real Java program that behaves like Minecraft");
        string? java = Java();
        if (java is null)
        {
            Checks.That("Java is on this computer", Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null);
            return;
        }

        string classes = Path.Combine(work, "fake game");
        if (!Checks.That("the fake game is built", Build(java, classes)))
        {
            return;
        }

        using var pc = new TestPc(work);
        var programs = new WindowsPrograms();
        List<double> late = [];
        var log = (string l) => { lock (pc.Log) { pc.Log.Add(l); } };
        using var guard = new GameGuard(pc.Keeper, programs, () => pc.Settings, pc.Data, MasterKey.Open(pc.Data), log, TimeSpan.FromSeconds(3));
        using var starts = new JavaStarts("Theseus-Test", id =>
        {
            guard.JavaStarted(id);
            using var program = programs.Open(id);
            lock (late)
            {
                late.Add(program is null ? 0 : (DateTime.UtcNow - program.Started).TotalMilliseconds);
            }
        }, log);

        Process Launch(string how, params string[] more)
        {
            foreach (string name in new[] { "started.txt", "loaded.txt", "window.txt", "saved.txt" })
            {
                File.Delete(Path.Combine(pc.Game, name));
            }

            List<string> words = how == "folder" ? ["-cp", classes, "org.prismlauncher.EntryPoint"] : ["-Xmx128m", "-cp", classes, "net.fabricmc.loader.impl.launch.knot.KnotClient", "--username", "Player", "--gameDir", pc.Game, .. more];
            if (how == "file")
            {
                string file = Path.Combine(work, "args.txt");
                File.WriteAllLines(file, words.Select(w => "\"" + w.Replace("\\", "\\\\") + "\""));
                words = ["@" + file];
            }

            return Process.Start(new ProcessStartInfo(Path.Combine(java, "bin", "javaw.exe"), words) { WorkingDirectory = pc.Game, UseShellExecute = false })!;
        }

        bool There(string name) => File.Exists(Path.Combine(pc.Game, name));

        // A new mod that Theseus hasn't noticed yet, and a game that starts at the same moment.
        pc.Reader.Go.Reset();
        int stopped = 0, beforeAnyMod = 0, beforeAnything = 0;
        const int tries = 10;
        for (int i = 0; i < tries; i++)
        {
            pc.Put($"new{i}.jar", "new mod " + i);
            using var game = Launch(i % 3 == 0 ? "file" : i % 3 == 1 ? "folder" : "plain");
            stopped += game.WaitForExit(15000) && game.ExitCode == 0 ? 1 : 0;
            beforeAnyMod += There("loaded.txt") ? 0 : 1;
            beforeAnything += There("started.txt") ? 0 : 1;
            if (!game.HasExited)
            {
                game.Kill();
            }
        }

        Checks.That($"started {tries} times during a scan, in three different ways: stopped {stopped} times, before any mod loaded {beforeAnyMod} times, before the game did anything at all {beforeAnything} times", stopped == tries && beforeAnyMod == tries, pc.State);
        Checks.That("the new mods are held", pc.InMods.Length == tries && pc.InMods.All(f => f.EndsWith(".disabled")), pc.State);
        pc.Reader.Go.Set();
        pc.Run(100);
        Checks.That("they all go in after their scans", pc.InMods.All(f => f.EndsWith(".jar")) && pc.Notices is [{ Kind: NoticeKind.ReadyToPlay }], pc.State);

        using (var game = Launch("plain"))
        {
            bool open = SpinWait.SpinUntil(() => There("window.txt") && guard.Playing, 30000);
            Checks.That("now the game starts, with every mod", open && File.ReadAllText(Path.Combine(pc.Game, "loaded.txt")).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == tries && guard.Playing, pc.State);
            pc.Engines[TestPc.Sha("new mod 3")] = 9;
            pc.Keeper.FullScan();
            for (int i = 0; i < 100 && !game.HasExited; i++)
            {
                pc.Run(1);
                Thread.Sleep(100);
            }

            Checks.That("a running mod turns out to be malware: the game saves its world and closes", game.HasExited && There("saved.txt"), pc.State);
            SpinWait.SpinUntil(() => !guard.Playing, 5000);
            pc.Run(3);
            Checks.That("and then the mod is secured", !pc.InMods.Contains("new3.jar") && pc.InQuarantine is [{ Stage: QuarantineStage.Kept, Ran: true }], pc.State);
        }

        using (var game = Launch("plain", "--stubborn"))
        {
            SpinWait.SpinUntil(() => There("window.txt") && guard.Playing, 30000);
            var clock = Stopwatch.StartNew();
            guard.CloseNow().Wait();
            Checks.That($"a game that doesn't close is forced to, after the time it gets ({clock.Elapsed.TotalSeconds:0.0} of 3 seconds)", game.WaitForExit(2000) && clock.Elapsed.TotalSeconds > 2.5 && !There("saved.txt"), pc.State);
        }

        using (var other = Process.Start(new ProcessStartInfo(Path.Combine(java, "bin", "java.exe"), "-version") { UseShellExecute = false, RedirectStandardError = true })!)
        {
            Checks.That("another Java program just runs", other.WaitForExit(15000) && other.ExitCode == 0);
        }

        // Theseus gets stopped while it has a game paused.
        guard.Dispose();
        using (var game = Launch("plain"))
        {
            using var paused = programs.Open(game.Id)!;
            paused.Pause();
            var table = new SealedTable<PausedList>(Path.Combine(pc.Data, "paused.txt"), MasterKey.Open(pc.Data).For("paused"));
            table.Data.Games.Add(new PausedGame(game.Id, paused.Started));
            table.Save();
            Thread.Sleep(1500);
            bool frozen = !There("window.txt");
            using var next = new GameGuard(pc.Keeper, programs, () => pc.Settings, pc.Data, MasterKey.Open(pc.Data), log, TimeSpan.FromSeconds(3));
            Checks.That("a game that was paused when Theseus got stopped goes on after the restart", frozen && SpinWait.SpinUntil(() => There("window.txt"), 30000) && next.Playing, pc.State);
            next.CloseNow().Wait();
        }

        lock (late)
        {
            late.Sort();
            Checks.That($"Windows reported all {late.Count} Java programs, and they were paused within {late[^1]:0} ms (usually {late[late.Count / 2]:0})", starts.Works && late.Count >= tries + 3 && late[late.Count / 2] < 100, string.Join(" ", late.Select(l => l.ToString("0"))));
        }
    }
}
