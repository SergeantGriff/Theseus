using Theseus.Core.Guarding;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>Stage 3: holding new mods, Quarantine, restoring, and every choice the user has.</summary>
internal static class HoldTests
{
    private const string Good = "a good mod", Bad = "a bad mod DANGEROUS";

    public static void Run(string work)
    {
        Holding(work);
        Oddities(work);
        Settings(work);
        Websites(work);
        InQuarantine(work);
        Rechecks(work);
        Needs(work);
        Damage(work);
    }

    private static bool Only(TestPc pc, params string[] names) => pc.InMods.SequenceEqual(names);

    private static void Holding(string work)
    {
        Checks.Section("Holding new mods");
        using (var pc = new TestPc(work, installed: false))
        {
            pc.Put("old.jar", "an old mod");
            pc.Put("old-weak.jar", "an old mod WEAK");
            pc.NotOnModrinth.Add(Sha512("an old mod WEAK"));
            pc.Put("old-bad.jar", "an old mod DANGEROUS");
            pc.Start();
            pc.Keeper.Step();
            Checks.That("mods that were there before Theseus are never held", !pc.InMods.Any(f => f.EndsWith(".disabled")) && pc.InMods.Length == 3, pc.State);
            Checks.That("the first scan isn't done yet", !pc.Keeper.Show((m, _, _) => m.FirstScanDone));
            pc.Run(40);
            Checks.That("not even with weak flags from two methods, only a notice", pc.Has("an old mod WEAK", "old-weak.jar") && pc.Told.Any(n => n.Kind == NoticeKind.Suspicious), pc.State);
            Checks.That("a dangerous one that was there before goes to Quarantine", !pc.InMods.Contains("old-bad.jar") && pc.InQuarantine is [{ Stage: QuarantineStage.Kept, Ran: false }], pc.State);
            Checks.That("the first scan is done", pc.Keeper.Show((m, _, _) => m.FirstScanDone), pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.Reader.Go.Reset();
            pc.Put("new.jar", Good);
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
            Checks.That("a file that just appeared is left alone until it's finished", Only(pc, "new.jar"));
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.Step();
            Checks.That("a second later it's held, before any scan", Only(pc, "new.jar.disabled"), pc.State);
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("when it passes, it gets its own name back", Only(pc, "new.jar") && pc.Has(Good, "new.jar") && pc.Held.Length == 0, pc.State);
            Checks.That("a clean mod causes no notice", pc.Told.Count == 0, pc.State);

            pc.Put("bad.jar", Bad);
            pc.Run();
            Checks.That("a dangerous mod is locked up and never loaded", Only(pc, "new.jar") && pc.InQuarantine is [{ Name: "bad.jar", Stage: QuarantineStage.Kept, Ran: false }], pc.State);
            Checks.That("the user is told once", pc.Told.Count(n => n.Kind == NoticeKind.DangerousBlocked) == 1 && pc.Notices is [{ Key: "dangerous" }], pc.State);

            pc.Put("bad2.jar", Bad + " two");
            pc.Put("bad3.jar", Bad + " three", pc.Downloads);
            pc.Run();
            Checks.That("several dangerous mods share one notice", pc.Notices is [{ Key: "dangerous", Mods.Count: 3 }], pc.State);

            pc.Put("sub/inside.jar", Good + " inside");
            pc.Put(".hidden/cache.jar", Bad + " four");
            pc.Run();
            Checks.That("a mod in a folder inside the mods folder is scanned too, but the game's own hidden folders are left alone", pc.InMods.SequenceEqual([".hidden/cache.jar", "new.jar", "sub/inside.jar"]) && pc.InQuarantine.Length == 3, pc.State);
        }

        foreach (var (what, content, change, kind) in new (string, string, Action<TestPc, string>, NoticeKind)[]
        {
            ("weak flags from two methods", "a mod WEAK", (p, c) => p.NotOnModrinth.Add(Sha512(c)), NoticeKind.SuspiciousHeld),
            ("\"Needs review\" and VirusTotal has never seen it", "a mod REVIEW", (p, c) => p.Engines[TestPc.Sha(c)] = null, NoticeKind.SuspiciousHeld),
            ("a file that can't be read", "a mod BROKEN", (_, _) => { }, NoticeKind.CannotScan)
        })
        {
            using var pc = new TestPc(work);
            change(pc, content);
            pc.Put("x.jar", content);
            pc.Run();
            Checks.That($"{what}: held until the user chooses", Only(pc, "x.jar.disabled") && pc.Notices is [{ } n] && n.Kind == kind, pc.State);
            string sha = TestPc.Sha(content);
            pc.Keeper.KeepOut(sha);
            pc.Run(3);
            Checks.That("  \"Keep it out\" keeps it held and stops asking", Only(pc, "x.jar.disabled") && pc.Notices.Length == 0, pc.State);
            pc.Keeper.UseAnyway(sha);
            pc.Run(3);
            Checks.That("  \"Use it anyway\" lets it in and trusts it", Only(pc, "x.jar") && pc.Notices.Length == 0 && pc.Keeper.Show((m, _, _) => m.Mods[sha].Record.Trusted is not null), pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.Put("x.jar", "a mod WEAK");
            pc.Run();
            Checks.That("one weak flag: it goes in with a mild notice", Only(pc, "x.jar") && pc.Notices is [{ Kind: NoticeKind.Suspicious }], pc.State);
            pc.Run(5);
            Checks.That("the same news never comes twice", pc.Told.Count == 1, pc.State);
            pc.Engines[TestPc.Sha("unseen")] = null;
            pc.Put("y.jar", "unseen");
            pc.Run();
            Checks.That("VirusTotal has never seen it: it goes in with a mild notice", pc.Has("unseen", "y.jar") && pc.Told[^1].Kind == NoticeKind.NewToVirusTotal, pc.State);
        }
    }

    private static void Oddities(string work)
    {
        Checks.Section("Files that behave strangely");
        using (var pc = new TestPc(work))
        {
            pc.Put("a.jar.disabled", "the user's own");
            pc.Put("a.jar", Good);
            pc.Run(3);
            pc.Reader.Go.Reset();
            pc.Put("a.jar", Good + " 2");
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
            pc.Clock.Now += TimeSpan.FromSeconds(2);
            pc.Keeper.Step();
            Checks.That("the user's own disabled file with the same name isn't touched", Only(pc, "a.jar.disabled", "a.jar.theseus.disabled") && pc.Has("the user's own", "a.jar.disabled"), pc.State);
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("and the mod still gets its own name back", pc.Has(Good + " 2", "a.jar") && pc.Has("the user's own", "a.jar.disabled") && pc.InMods.Length == 2, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Run(4);
            pc.Put("a.jar", Good);
            pc.Run(4);
            Checks.That("a launcher puts a held mod back: the extra copy goes, the first stays held", Only(pc, "a.jar.disabled") && pc.Held.Length == 1, pc.State);

            pc.Put("a.jar", Good + " newer");
            pc.Run(4);
            Checks.That("a newer version under the same name is held next to it", pc.InMods.SequenceEqual(["a.jar.disabled", "a.jar.theseus.disabled"]) && pc.Held.Length == 2, pc.State);
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run(6);
            Checks.That("the newer one gets the name, and the older one stays disabled", pc.Has(Good + " newer", "a.jar") && pc.Has(Good, "a.jar.disabled") && pc.Held.Length == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Run(4);
            File.Delete(Path.Combine(pc.Mods, "a.jar.disabled"));
            pc.Run(4);
            Checks.That("a held mod that's taken away: no trouble", pc.Held.Length == 0 && pc.Log.Any(l => l.Contains("removed by something else")), pc.State);
            pc.Put("b.jar", Good + " b");
            pc.Run(4);
            File.WriteAllText(Path.Combine(pc.Mods, "b.jar.disabled"), "something else");
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run(4);
            Checks.That("a held file that something else changed never gets its name back", Only(pc, "b.jar.disabled") && pc.Has("something else", "b.jar.disabled") && pc.Held.Length == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            Directory.Move(pc.Mods, pc.Mods + "-away");
            pc.Run(3);
            Directory.Move(pc.Mods + "-away", pc.Mods);
            pc.Put("x.jar", Bad);
            pc.Run();
            Checks.That("the mods folder goes away and comes back: it keeps working", pc.InQuarantine.Length == 1 && pc.Log.Contains("a scanned folder is back"), pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string path = pc.Put("a.jar", Good + "          "); // as long as the bad one
            pc.Run();
            var date = File.GetLastWriteTimeUtc(path);
            string swapped = Bad.PadRight(File.ReadAllText(path).Length);
            File.WriteAllText(path, swapped);
            File.SetLastWriteTimeUtc(path, date);
            var answer = pc.Keeper.MayStart(pc.Mods);
            Checks.That("a file swapped for another with the same size and date is noticed when Minecraft starts", !answer.Allowed && answer.StillScanning is [var s] && s == TestPc.Sha(swapped) && pc.Log.Any(l => l.Contains("without changing its size")), pc.State);
            pc.Run();
            Checks.That("and it's caught", pc.InQuarantine.Length == 1 && pc.InMods.Length == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string path = pc.Put("x.jar", Bad);
            StopPoint.Reached = name =>
            {
                if (name == "q-proved" && File.Exists(path + ".disabled"))
                {
                    File.WriteAllText(path + ".disabled", "somebody else's file");
                }
            };
            pc.Run();
            StopPoint.Reached = null;
            Checks.That("another file takes its place right before it's removed: that one isn't deleted", pc.InMods.Length == 1 && File.ReadAllText(Path.Combine(pc.Mods, pc.InMods[0])) == "somebody else's file" && pc.InQuarantine.Length == 1, pc.State);

            string held = pc.Put("y.jar", "swapped");
            string wrong = TestPc.Sha("what was scanned");
            Checks.That("a file that isn't the one that was scanned is never held or locked up", pc.Keeper.Show((_, h, q) => h.Hold(held, wrong, DateTime.UtcNow) is null
                && q.Take(held, held, new ScanRecord { Sha256 = wrong }, "", false, DateTime.UtcNow) is null) && pc.Has("swapped", "y.jar") && pc.InQuarantine.Length == 1, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string path = Path.Combine(pc.Mods, "slow.jar");
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                for (int i = 0; i < 4; i++)
                {
                    file.Write("part "u8);
                    file.Flush();
                    pc.Clock.Now += TimeSpan.FromSeconds(3);
                    pc.Keeper.LookNow();
                    pc.Keeper.Step();
                }

                Checks.That("a file that's still being written is never held or scanned", Only(pc, "slow.jar") && pc.Reader.Reads == 0, pc.State);
                Checks.That("but Minecraft can't start while it comes in", !OperatingSystem.IsWindows() || !pc.Keeper.MayStart(pc.Mods).Allowed);
            }

            pc.Run();
            Checks.That("when it's finished, it's scanned once and goes in", Only(pc, "slow.jar") && pc.Reader.Reads == 1, pc.State);
            pc.Put("empty.jar", "");
            pc.Run(3);
            Checks.That("an empty file is ignored, and doesn't keep Minecraft from starting", pc.InMods.Contains("empty.jar") && pc.Keeper.MayStart(pc.Mods).Allowed, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string target = pc.Put("target.txt", Bad, pc.Data);
            bool canLink = true;
            try
            {
                File.CreateSymbolicLink(Path.Combine(pc.Mods, "link.jar"), target);
            }
            catch (IOException)
            {
                canLink = false; // Windows only lets administrators and developers make them
            }

            if (canLink)
            {
                pc.Run();
                bool held = Checks.That("a link to another file is held, not followed", Only(pc, "link.jar.disabled") && pc.Notices is [{ Kind: NoticeKind.CannotScan }] && pc.Reader.Reads == 0, pc.State);
                Checks.That("the file it points to isn't touched", File.ReadAllText(target) == Bad);
                if (held)
                {
                    pc.Keeper.DeleteMod(pc.Held[0].Sha256);
                }

                Checks.That("\"Delete\" removes the link, not what it points to", pc.InMods.Length == 0 && File.ReadAllText(target) == Bad, pc.State);
            }
        }

        using (var pc = new TestPc(work))
        {
            pc.Put("program.jar", "NOTAMOD", pc.Downloads);
            pc.Put("photos.zip", "just photos", pc.Downloads);
            pc.Put("pack.zip", "manifest.json pack " + Bad, pc.Downloads);
            pc.Put("mod.jar", Good, pc.Downloads);
            pc.Put("notes.txt", Bad, pc.Downloads);
            pc.Run();
            Checks.That("in Downloads only mods and modpacks are scanned, and nothing is renamed", pc.InDownloads.SequenceEqual(["mod.jar", "notes.txt", "photos.zip", "program.jar"]) && pc.InQuarantine is [{ Name: "pack.zip" }], pc.State);
            Checks.That("VirusTotal is never asked about anything else", pc.Asked.Order().SequenceEqual(new[] { TestPc.Sha(Good), TestPc.Sha("manifest.json pack " + Bad) }.Order()), string.Join(", ", pc.Asked));
            File.Move(Path.Combine(pc.Downloads, "mod.jar"), Path.Combine(pc.Mods, "mod.jar"));
            pc.Reader.Go.Reset();
            pc.Run(3);
            Checks.That("a mod that passed in Downloads goes straight in", Only(pc, "mod.jar") && pc.Held.Length == 0, pc.State);
            pc.Reader.Go.Set();
        }

        using (var pc = new TestPc(work))
        {
            string bad = TestPc.Sha(Bad);
            pc.Put("one.jar", Bad);
            pc.Put("two.jar", Bad);
            pc.Put("three.jar", Bad, pc.Downloads);
            pc.Run();
            Checks.That("every copy of a dangerous mod is taken, also in Downloads", pc.InMods.Length + pc.InDownloads.Length == 0 && pc.InQuarantine.Length == 3 && pc.InQuarantine.All(q => q.Sha256 == bad), pc.State);
            pc.Put("again.jar", Bad);
            pc.Run(4);
            Checks.That("the same mod downloaded again is caught right away", pc.InMods.Length == 0 && pc.InQuarantine.Length == 4 && pc.Reader.Reads == 1, pc.State);
        }
    }

    private static void Settings(string work)
    {
        Checks.Section("The settings");
        using (var pc = new TestPc(work, settings: new GuardSettings { Hold = HoldNewMods.Off }))
        {
            pc.Reader.Go.Reset();
            pc.Put("a.jar", Good);
            pc.Clock.Now += TimeSpan.FromSeconds(3);
            pc.Keeper.LookNow();
            pc.Keeper.Step();
            pc.Clock.Now += TimeSpan.FromSeconds(3);
            pc.Keeper.Step();
            Checks.That("Hold new mods, Off: nothing is held", Only(pc, "a.jar"), pc.State);
            var answer = pc.Keeper.MayStart(pc.Mods);
            Checks.That("Minecraft is still blocked during the scan", !answer.Allowed, pc.State);
            pc.Keeper.PlayWithout(pc.Mods);
            Checks.That("and \"Play without this mod\" keeps it out anyway", Only(pc, "a.jar.disabled") && pc.Keeper.MayStart(pc.Mods).Allowed, pc.State);
            pc.Reader.Go.Set();
            pc.Run();
            Checks.That("after its scan it goes in", Only(pc, "a.jar"), pc.State);
        }

        using (var pc = new TestPc(work, settings: new GuardSettings { Hold = HoldNewMods.UntilScanned }))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Run();
            Checks.That("Until scanned: doesn't wait for VirusTotal", Only(pc, "a.jar") && pc.Keeper.MayStart(pc.Mods).Allowed, pc.State);
            pc.Engines[TestPc.Sha(Good)] = 9;
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run();
            Checks.That("but still acts on its answer", pc.InMods.Length == 0 && pc.InQuarantine is [{ Ran: true }], pc.State);
        }

        using (var pc = new TestPc(work, settings: new GuardSettings { Hold = HoldNewMods.UntilScanned }))
        {
            pc.ModrinthCode = 503;
            pc.Put("a.jar", Good);
            pc.Run();
            Checks.That("Until scanned: does wait for Modrinth", Only(pc, "a.jar.disabled"), pc.State);
        }

        using (var pc = new TestPc(work, settings: new GuardSettings { WhenDangerous = WhenDangerous.AskMeFirst }))
        {
            pc.Put("a.jar", Bad);
            pc.Run();
            Checks.That("Ask me first: it's held, so it can't load, and the user is asked", Only(pc, "a.jar.disabled") && pc.InQuarantine.Length == 0 && pc.Notices is [{ Kind: NoticeKind.DangerousFound }], pc.State);
            pc.Keeper.QuarantineNow(TestPc.Sha(Bad));
            Checks.That("a yes locks it up", pc.InMods.Length == 0 && pc.InQuarantine is [{ Name: "a.jar", Stage: QuarantineStage.Kept }], pc.State);
        }

        using (var pc = new TestPc(work, installed: false, settings: new GuardSettings { WhenDangerous = WhenDangerous.JustTellMe }))
        {
            pc.Put("a.jar", Bad);
            pc.Start();
            pc.Run();
            Checks.That("Just tell me: it stays in place and the user is warned", Only(pc, "a.jar") && pc.InQuarantine.Length == 0 && pc.Notices is [{ Kind: NoticeKind.DangerousFound }], pc.State);
        }

        using (var pc = new TestPc(work, settings: new GuardSettings { Scan = new ScanSettings { UseVirusTotal = false, UseModrinth = false, UseTheseusScanner = false } }))
        {
            pc.Put("a.jar", Bad);
            pc.Run();
            Checks.That("with every Scan Method off, nothing is held forever", Only(pc, "a.jar") && pc.Asked.Count == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            string more = Path.Combine(Path.GetDirectoryName(pc.Mods)!, "other", "mods");
            pc.Put("old.jar", "was here", more);
            pc.Settings = pc.Settings with { ModsFolders = [pc.Mods, more] };
            pc.VirusTotalCode = 503;
            pc.Run(4);
            Checks.That("mods in a folder that's added later were there before too", File.Exists(Path.Combine(more, "old.jar")) && pc.Keeper.MayStart(more).Allowed, pc.State);
            pc.Put("new.jar", "came later", more);
            pc.Run(4);
            Checks.That("and new ones in it are held", File.Exists(Path.Combine(more, "new.jar.disabled")), pc.State);
        }
    }

    private static void Websites(string work)
    {
        Checks.Section("When a website doesn't answer");
        using (var pc = new TestPc(work))
        {
            pc.VirusTotalCode = 503;
            pc.Put("a.jar", Good);
            pc.Put("weak.jar", "WEAK");
            pc.Run(6);
            Checks.That("VirusTotal is down: the mods stay held, without a notice", Only(pc, "a.jar.disabled", "weak.jar.disabled") && pc.Told.Count == 0, pc.State);
            pc.Clock.Now += TimeSpan.FromMinutes(61);
            pc.Run(2);
            Checks.That("after an hour the user is asked, about the ones nothing else flagged", pc.Notices is [{ Kind: NoticeKind.VirusTotalDown, Mods: [var one] }] && one == TestPc.Sha(Good), pc.State);
            pc.Keeper.UseForNow();
            pc.Run(2);
            Checks.That("\"Use them for now\" lets those in", Only(pc, "a.jar", "weak.jar.disabled") && pc.Notices.Length == 0, pc.State);
            pc.Engines[TestPc.Sha(Good)] = 9;
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run();
            Checks.That("when VirusTotal is back with bad news, it's still caught", !pc.InMods.Contains("a.jar") && pc.InQuarantine is [{ Name: "a.jar" }] && pc.InMods.Contains("weak.jar"), pc.State);
        }

        foreach (int code in new[] { 401, 429 })
        {
            using var pc = new TestPc(work);
            pc.VirusTotalCode = code;
            pc.Put("a.jar", Good);
            pc.Run();
            int keys = pc.Told.Count(n => n.Kind == NoticeKind.KeyStopped);
            Checks.That(code == 401 ? "a key that stopped working: one notice, and mods stay held" : "the daily limit is used up: mods stay held, without a notice about the key", keys == (code == 401 ? 1 : 0) && Only(pc, "a.jar.disabled"), pc.State);
            pc.VirusTotalCode = 200;
            pc.Clock.Now += TimeSpan.FromMinutes(6);
            pc.Run();
            Checks.That("  it goes on by itself when that's over", Only(pc, "a.jar") && pc.Notices.Length == 0, pc.State);
        }

        using (var pc = new TestPc(work))
        {
            for (int i = 0; i < 7; i++)
            {
                pc.Put($"m{i}.jar", Good + i);
            }

            pc.Run(6);
            pc.Start();
            pc.Run(6);
            Checks.That("never more than 4 questions a minute, also after a restart", pc.Asked.Count == 4, pc.Asked.Count.ToString());
            pc.Run(40);
            Checks.That("all of them get their turn", pc.InMods.All(f => f.EndsWith(".jar")) && pc.Asked.Count == 7, pc.State);
        }

        using (var pc = new TestPc(work, installed: false))
        {
            for (int i = 0; i < 6; i++)
            {
                pc.Put($"old{i}.jar", "old " + i);
            }

            pc.Start();
            pc.Run(4);
            pc.Put("new.jar", Good);
            pc.Run(45);
            Checks.That("a held mod goes to the front of the line", pc.Asked.IndexOf(TestPc.Sha(Good)) == 4 && pc.Asked.Count == 7, pc.Asked.IndexOf(TestPc.Sha(Good)).ToString());
        }
    }

    private static void InQuarantine(string work)
    {
        Checks.Section("Quarantine");
        using var pc = new TestPc(work);
        string bad = TestPc.Sha(Bad);
        string path = pc.Put("bad.jar", Bad);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc));
        pc.Run();
        string locked = Path.Combine(pc.Data, "quarantine", pc.InQuarantine[0].Id + ".locked");
        byte[] raw = File.ReadAllBytes(locked);
        Checks.That("the locked copy shows nothing of the mod", !System.Text.Encoding.UTF8.GetString(raw).Contains("DANGEROUS") && !System.Text.Encoding.UTF8.GetString(raw).Contains("bad.jar"));
        Checks.That("it remembers why, and what was known", pc.InQuarantine[0] is { Reason: "Steals saved passwords", Record.Sha256: var known } && known == bad);

        pc.Start();
        string back = pc.Keeper.Restore(pc.InQuarantine[0].Id);
        Checks.That("Restore puts back exactly the same file, with its date", back == path && File.ReadAllText(path) == Bad && File.GetLastWriteTimeUtc(path) == new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Utc) && pc.InQuarantine.Length == 0 && pc.LockedCopies.Length == 0, pc.State);
        pc.Keeper.FullScan();
        pc.Run();
        Checks.That("it's trusted, so it stays through a full scan", Only(pc, "bad.jar") && pc.InQuarantine.Length == 0 && pc.Notices.Length == 0, pc.State);
        pc.Put("copy.jar", Bad + ".");
        pc.Run();
        Checks.That("only that exact file is trusted", pc.InQuarantine is [{ Name: "copy.jar" }] && Only(pc, "bad.jar"), pc.State);
        pc.Engines[bad] = 9;
        pc.Keeper.FullScan();
        pc.Run();
        Checks.That("when more engines flag it than that day, it gets a fresh decision", pc.InMods.Length == 0 && pc.InQuarantine.Length == 2, pc.State);

        pc.Engines[TestPc.Sha("another mod")] = 0;
        pc.Put("bad.jar", "another mod");
        pc.Run();
        back = pc.Keeper.Restore(pc.InQuarantine.First(q => q.Sha256 == bad).Id);
        Checks.That("if its name is taken, it comes back under another one", Path.GetFileName(back) == "bad (restored).jar" && pc.Has("another mod", "bad.jar") && pc.Has(Bad, "bad (restored).jar"), pc.State);

        string id = pc.InQuarantine[0].Id;
        pc.Keeper.Delete(id);
        Checks.That("Delete removes it for good", pc.InQuarantine.Length == 0 && pc.LockedCopies.Length == 0, pc.State);

        pc.Put("z.jar", Bad + " z");
        pc.Run();
        locked = Path.Combine(pc.Data, "quarantine", pc.InQuarantine[0].Id + ".locked");
        raw = File.ReadAllBytes(locked);
        raw[raw.Length / 2] ^= 1;
        File.WriteAllBytes(locked, raw);
        bool refused = false;
        try
        {
            pc.Keeper.Restore(pc.InQuarantine[0].Id);
        }
        catch (InvalidDataException)
        {
            refused = true;
        }

        string z = TestPc.Sha(Bad + " z");
        Checks.That("a damaged locked copy is never restored, and never trusted", refused && !pc.InMods.Any(f => f.StartsWith("z", StringComparison.Ordinal)) && pc.InQuarantine is [{ Stage: QuarantineStage.Kept }] && pc.Keeper.Show((m, _, _) => m.Mods[z].Record.Trusted is null), pc.State);
    }

    private static void Rechecks(string work)
    {
        Checks.Section("The weekly scan");
        using var pc = new TestPc(work);
        string content = "caught by VirusTotal", sha = TestPc.Sha(content);
        pc.Engines[sha] = 5;
        pc.Put("caught.jar", content);
        pc.Put("fine.jar", Good);
        pc.Run();
        int asked = pc.Asked.Count;
        pc.Clock.Now += TimeSpan.FromDays(6);
        pc.Run(4);
        Checks.That("nothing is asked again before a week is over", pc.Asked.Count == asked);
        pc.Engines[sha] = 0;
        pc.Clock.Now += TimeSpan.FromDays(2);
        pc.Keeper.Playing = () => true;
        pc.Run(4);
        Checks.That("not while Minecraft is running", pc.Asked.Count == asked);
        pc.Keeper.Playing = () => false;
        pc.Run(4);
        Checks.That("after a week every mod is asked about again, also in Quarantine", pc.Asked.Count == asked + 2 && Only(pc, "fine.jar"), pc.State);
        Checks.That("when nothing flags it any more, the user is told, and it stays in Quarantine", pc.InQuarantine is [{ NoLongerFlagged: true }] && pc.Notices.Any(n => n.Kind == NoticeKind.NoLongerFlagged), pc.State);
        pc.Engines[TestPc.Sha(Good)] = 6;
        pc.Clock.Now += TimeSpan.FromDays(22);
        pc.Keeper.Playing = () => true;
        pc.Run(4);
        Checks.That("more than two weeks late, it runs even while playing, and catches what's newly flagged", pc.InMods.Length == 0 && pc.InQuarantine.Length == 2, pc.State);
        pc.Settings = pc.Settings with { RecheckAfter = null };
        asked = pc.Asked.Count;
        pc.Clock.Now += TimeSpan.FromDays(100);
        pc.Run(4);
        Checks.That("switched off, it never runs", pc.Asked.Count == asked);
    }

    private static void Needs(string work)
    {
        Checks.Section("Mods that need each other");
        using var pc = new TestPc(work);
        pc.Put("library.jar", "gives=library DANGEROUS");
        pc.Put("storage.jar", "gives=storage needs=library");
        pc.Put("other.jar", "gives=other needs=minimap");
        pc.Run(20);
        string library = TestPc.Sha("gives=library DANGEROUS");
        Checks.That("Theseus says which mod needs the one in Quarantine", pc.Keeper.NeededBy(library) is ["storage.jar"], string.Join(", ", pc.Keeper.NeededBy(library)));
        pc.Put("library-safe.jar", "gives=library safe");
        pc.Run(40);
        Checks.That("not when another mod gives the same", pc.Keeper.NeededBy(library).Count == 0);
    }

    private static void Damage(string work)
    {
        Checks.Section("Damaged files");
        using (var pc = new TestPc(work))
        {
            pc.Put("bad.jar", Bad);
            pc.Put("good.jar", Good);
            pc.Run();
            pc.Keeper.Dispose();
            string memory = Path.Combine(pc.Data, "memory.txt"), text = File.ReadAllText(memory);
            File.WriteAllText(memory, text[..(text.Length / 2)]);
            pc.Start();
            Checks.That("a half-written memory: the last good copy is used", pc.Log.Any(l => l.Contains("saved copy of memory.txt")) && pc.Keeper.Show((m, _, _) => m.Mods.Count) == 2, pc.State);
            pc.Run(3);
            pc.Keeper.Dispose();
            File.WriteAllText(memory, File.ReadAllText(memory).Replace("\"Accepted\":false", "\"Accepted\":true").Replace("\"Trusted\":null", "\"Trusted\":{\"When\":\"2027-01-01T00:00:00Z\",\"Accepted\":{},\"EnginesFlagged\":99}"));
            pc.Log.Clear();
            pc.Start();
            Checks.That("a trusted list that something edited is thrown out", pc.Log.Any(l => l.Contains("saved copy of memory.txt")) && pc.Keeper.Show((m, _, _) => m.Mods.Values.All(x => x.Record.Trusted is null)), pc.State);

            pc.Keeper.Dispose();
            foreach (string list in Directory.GetFiles(Path.Combine(pc.Data, "quarantine"), "list.txt*"))
            {
                File.WriteAllText(list, "damaged");
            }

            pc.Start();
            Checks.That("the Quarantine list and its copy are both gone: it's made again from the locked copies", pc.InQuarantine is [{ Name: "bad.jar", Stage: QuarantineStage.Kept }], pc.State);
            pc.Keeper.Restore(pc.InQuarantine[0].Id);
            Checks.That("and the mod can still be restored", pc.Has(Bad, "bad.jar"), pc.State);
            pc.Run(3);
            Checks.That("and stays trusted", pc.Has(Bad, "bad.jar"), pc.State);
        }

        using (var pc = new TestPc(work))
        {
            bool refused = false;
            try
            {
                _ = new ModKeeper(pc.Data, MasterKey.Open(pc.Data), pc.Reader, null!, null!, () => pc.Settings, _ => { });
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }

            Checks.That("a second copy of Theseus refuses to run", refused);
            string key = Path.Combine(pc.Data, "key.bin");
            byte[] before = MasterKey.Open(pc.Data).For("x");
            File.WriteAllBytes(key, [1, 2, 3]);
            Checks.That("a damaged key: its saved copy is used", MasterKey.Open(pc.Data) is { Problem: not null } saved && saved.For("x").SequenceEqual(before));
            Checks.That("and repaired", MasterKey.Open(pc.Data) is { Problem: null } repaired && repaired.For("x").SequenceEqual(before));
        }
    }

    private static string Sha512(string content) => Convert.ToHexStringLower(System.Security.Cryptography.SHA512.HashData(System.Text.Encoding.UTF8.GetBytes(content)));
}
