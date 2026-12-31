using System.Diagnostics;
using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>
/// Stage 3: Theseus gets killed in the middle of its work, the way a power cut would, and then starts again. The killed one is
/// a real separate program on a pretend PC.
/// </summary>
internal static class CrashTests
{
    private const string Bad = "a bad mod DANGEROUS";

    // Without VirusTotal the pretend PC doesn't have to wait for its limit of 4 a minute.
    private static readonly GuardSettings Quick = new() { Scan = new ScanSettings { UseVirusTotal = false } };

    public static void Run(string work)
    {
        Checks.Section("Power cuts at every step");
        foreach (string point in new[] { "q-noted", "q-copied", "q-proved", "q-removed", "save-written", "save-swapped", "h-noted", "h-moved", "h-released" })
        {
            bool holding = point[0] == 'h';
            string pc = Prepare(work, holding ? [("x.jar", "good 1")] : [("x.jar", Bad)]);
            bool died = Child(pc, "run", point, null);
            Checks.That($"power cut at {point}", died & After(pc, holding ? ["good 1"] : [], !holding, out string state), state);
        }

        foreach (string point in new[] { "r-written", "r-placed" })
        {
            string pc = Prepare(work, [("x.jar", Bad)]);
            Child(pc, "run", "", null);
            bool died = Child(pc, "restore", point, null);
            Checks.That($"power cut at {point}, during a restore", died & After(pc, [Bad], false, out string state), state);
        }

        // Every single step on the way, one after the other, until one gets through without a power cut.
        foreach (string job in new[] { "run", "restore" })
        {
            int steps = 0;
            var wrong = new List<string>();
            for (bool died = true; died && steps < 400; steps++)
            {
                string pc = Prepare(work, [("a.jar", "good 1"), ("b.jar", Bad), ("c.jar", "good 2")]);
                if (job == "restore")
                {
                    Child(pc, "run", "", null);
                }

                died = Child(pc, job, (steps + 1).ToString(), null);

                // During a restore it's either still in Quarantine or back, but never lost.
                if (!After(pc, ["good 1", "good 2"], true, out string state) && (job == "run" || !After(pc, ["good 1", "good 2", Bad], false, out state)))
                {
                    wrong.Add($"step {steps + 1}: {state}");
                }

                Directory.Delete(pc, true);
            }

            Checks.That($"{(job == "run" ? "holding, scanning and locking up" : "restoring")}: all {steps - 1} steps end safely, whichever one the power goes out at", wrong.Count == 0 && steps > 5, string.Join("\n", wrong.Take(3)));
        }

        var random = new Random(5);
        string many = Prepare(work, [.. Enumerable.Range(1, 8).Select(i => ($"m{i}.jar", "good " + i)), ("x.jar", Bad)]);
        int cuts = 0;
        for (int i = 0; i < 25; i++)
        {
            cuts += Child(many, "slowly", "", TimeSpan.FromMilliseconds(random.Next(120, 900))) ? 1 : 0;
        }

        Checks.That($"25 random power cuts ({cuts} in the middle of the work), with 8 good mods and a bad one", After(many, [.. Enumerable.Range(1, 8).Select(i => "good " + i)], true, out string end), end);
    }

    private static string Prepare(string work, (string Name, string Content)[] mods)
    {
        using var pc = new TestPc(work, settings: Quick);
        foreach (var (name, content) in mods)
        {
            pc.Put(name, content);
        }

        return pc.Root;
    }

    /// <summary>Starts Theseus again on that PC, lets it finish, and looks whether everything is where it belongs.</summary>
    private static bool After(string root, string[] there, bool locked, out string state)
    {
        using var pc = new TestPc("", settings: Quick, again: root);
        pc.Run(8);
        state = pc.State + "; locked copies: " + pc.LockedCopies;
        var found = pc.InMods.Select(f => File.ReadAllText(Path.Combine(pc.Mods, f))).Order(StringComparer.Ordinal);
        return found.SequenceEqual(there.Order(StringComparer.Ordinal)) && pc.InMods.All(f => f.EndsWith(".jar", StringComparison.Ordinal)) && pc.Held.Length == 0
            && (locked ? pc.InQuarantine is [{ Stage: QuarantineStage.Kept, Told: true }] && pc.LockedCopies == pc.InQuarantine[0].Id + ".locked" && pc.Notices.Any(n => n.Key == "dangerous")
                       : pc.InQuarantine.Length == 0 && pc.LockedCopies.Length == 0);
    }

    // True when it was killed before it was done.
    private static bool Child(string root, string job, string stopAt, TimeSpan? killAfter)
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(CrashTests).Assembly.Location, "--pretend-pc", root, job, stopAt]) { UseShellExecute = false })!;
        if (killAfter is { } time && !child.WaitForExit(time))
        {
            child.Kill();
        }

        child.WaitForExit();
        return child.ExitCode != 0;
    }

    /// <summary>What the killed program does. <paramref name="stopAt"/> is the name of a step, or how many steps to do first.</summary>
    public static int Inside(string root, string job, string stopAt)
    {
        int left = int.TryParse(stopAt, out int count) ? count : -1;
        StopPoint.Reached = name =>
        {
            if (name == stopAt || --left == 0)
            {
                Process.GetCurrentProcess().Kill();
                Thread.Sleep(Timeout.Infinite);
            }

            if (job == "slowly")
            {
                Thread.Sleep(15);
            }
        };
        using var pc = new TestPc("", settings: Quick, again: root);
        if (job == "restore")
        {
            pc.Keeper.Restore(pc.InQuarantine[0].Id);
        }

        pc.Run(8);
        return 0;
    }
}
