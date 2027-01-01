using System.Text;
using Theseus.Core.Guarding;
using Theseus.Core.Protecting;
using Theseus.Core.Scanning;
using Theseus.Core.Settings;
using Theseus.Core.Storage;
using Theseus.Core.Talk;
using Theseus.Core.Windows;
using Theseus.Service;

namespace Theseus.Tests;

/// <summary>Stage 4, the parts that work without Windows: settings, keys, logs, the channel's messages and the spare copy.</summary>
internal static class ServiceTests
{
    /// <summary>
    /// Changes saved settings while Theseus is off, for the test of the installed program: "UseVirusTotal=false". It takes
    /// administrator rights and ownership of Theseus's folder.
    /// </summary>
    public static int Set(string folder, string[] changes)
    {
        var store = new SettingsStore(folder, MasterKey.Open(folder));
        var all = System.Text.Json.JsonSerializer.SerializeToNode(store.Now)!.AsObject();
        foreach (string change in changes)
        {
            string[] parts = change.Split('=');
            all[parts[0]] = int.TryParse(parts[1], out int number) ? number : bool.Parse(parts[1]);
        }

        store.Change(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(all)!);
        return store.WasReset || store.IsNew ? 1 : 0;
    }

    public static async Task Run(string work)
    {
        Lowering();
        Saved(work);
        Logs(work);
        await Messages();
        Files(work);
        Rights();
        WhileOff(work);
    }

    private static void WhileOff(string work)
    {
        Checks.Section("Which mods changed while Theseus was off");
        using var pc = new TestPc(work);
        foreach (string name in new[] { "same", "changed", "gone", "same size" })
        {
            pc.Put(name + ".jar", "mod " + name);
        }

        pc.Run();
        pc.VirusTotalCode = 503; // so this one is still held when Theseus goes off
        pc.Put("held.jar", "mod held");
        pc.Run(3);
        bool ready = pc.InMods.Contains("held.jar.disabled") && pc.InMods.Length == 5;
        pc.Start();
        Checks.That("a restart by itself changes nothing", ready && pc.Keeper.WhatChanged() is { Count: 0 }, pc.State);
        pc.Keeper.Dispose();
        pc.Put("changed.jar", "mod changed and a virus");
        var date = File.GetLastWriteTimeUtc(Path.Combine(pc.Mods, "same size.jar"));
        pc.Put("same size.jar", "MOD SAME SIZE");
        File.SetLastWriteTimeUtc(Path.Combine(pc.Mods, "same size.jar"), date);
        pc.Put("new.jar", "mod new");
        File.Delete(Path.Combine(pc.Mods, "gone.jar"));
        pc.VirusTotalCode = 200;
        pc.Start();
        pc.Clock.Now += TimeSpan.FromMinutes(6);
        pc.Run(); // it works right away, and is only asked afterwards
        var changed = pc.Keeper.WhatChanged();
        Checks.That("mods that came, went or changed are named, and not the one that Theseus released itself", changed is not null && changed.SequenceEqual(["changed.jar", "gone.jar", "new.jar", "same size.jar"]) && pc.InMods.Contains("held.jar"), string.Join(", ", changed ?? []) + " " + pc.State);
    }

    private static void Lowering()
    {
        Checks.Section("Settings that need Windows' approval");
        var now = new AppSettings { ModsFolders = [@"C:\a"], DownloadFolders = [@"C:\b"], TrustedSites = ["one.example"] };
        (string What, AppSettings Next, bool Lowers)[] all =
        [
            ("nothing", now with { }, false),
            ("Theseus scanner off", now with { UseTheseusScanner = false }, true),
            ("VirusTotal off", now with { UseVirusTotal = false }, true),
            ("Modrinth off", now with { UseModrinth = false }, true),
            ("more flags needed", now with { Strictness = 5 }, true),
            ("fewer flags needed", now with { Strictness = 3 }, false),
            ("don't hold", now with { Hold = HoldNewMods.Off }, true),
            ("don't block Minecraft", now with { BlockDuringScan = false }, true),
            ("close Minecraft at 7", now with { CloseAt = 7 }, true),
            ("close Minecraft at 3", now with { CloseAt = 3 }, false),
            ("ask before closing", now with { CloseAt = null }, true),
            ("Self-protection off", now with { SelfProtection = false }, true),
            ("firewall off", now with { Firewall = false }, true),
            ("trust a site", now with { TrustedSites = ["one.example", "two.example"] }, true),
            ("trust no site any more", now with { TrustedSites = [] }, false),
            ("one more mods folder", now with { ModsFolders = [@"C:\a", @"C:\c"] }, false),
            ("a mods folder less", now with { ModsFolders = [] }, true),
            ("another mods folder instead", now with { ModsFolders = [@"C:\c"] }, true),
            ("the same folder in other letters", now with { ModsFolders = [@"c:\A"] }, false),
            ("a download folder less", now with { DownloadFolders = [] }, true),
            ("re-check every month", now with { Recheck = Recheck.EveryMonth }, false),
            ("never re-check", now with { Recheck = Recheck.Off }, true),
            ("ask before Quarantine", now with { WhenDangerous = WhenDangerous.AskMeFirst }, true),
            ("don't start with Windows", now with { StartWithWindows = false }, true),
            ("stop asking for approval", now with { AskBeforeLowering = false }, true),
            ("logs off", now with { KeepLogs = false }, false)
        ];
        var wrong = all.Where(a => now.Lowers(a.Next) != a.Lowers).Select(a => a.What).ToList();
        Checks.That($"{all.Count(a => a.Lowers)} changes need approval and {all.Count(a => !a.Lowers)} don't", wrong.Count == 0, string.Join(", ", wrong));
        var off = now with { UseVirusTotal = false, SelfProtection = false, Firewall = false, CloseAt = null, Hold = HoldNewMods.Off, Recheck = Recheck.Off };
        Checks.That("turning them back on never does", !off.Lowers(now));
        Checks.That("a strictness outside 1 to 7 can't be set", (now with { Strictness = 99 }).Strictness == 7 && (now with { Strictness = 0 }).Strictness == 1);
    }

    private static void Saved(string work)
    {
        Checks.Section("Saved settings and keys");
        string folder = Path.Combine(work, "settings");
        Directory.CreateDirectory(folder);
        var key = MasterKey.Open(folder);
        var store = new SettingsStore(folder, key);
        Checks.That("the first time there are none, and the defaults protect", store.IsNew && !store.WasReset && store.Now is { SelfProtection: true, Firewall: true, AskBeforeLowering: true, UseTheseusScanner: true, UseVirusTotal: true, UseModrinth: true, CloseAt: 5, Strictness: 4 });
        store.Change(store.Now with { Strictness = 2, ModsFolders = [@"C:\mods"] });
        store.SetKey("VirusTotal", "a-made-up-key-123");
        store.State.Owner = "S-1-5-21-1";
        store.SaveState();
        string settings = Path.Combine(folder, "settings.txt"), state = Path.Combine(folder, "state.txt");
        Checks.That("a key is never saved as readable text", !File.ReadAllText(state).Contains("a-made-up-key") && !File.ReadAllText(state + ".bak").Contains("a-made-up-key"));
        var again = new SettingsStore(folder, key);
        Checks.That("everything comes back after a restart", !again.IsNew && again.Now.Strictness == 2 && again.Now.ModsFolders is [@"C:\mods"] && again.Key("VirusTotal") == "a-made-up-key-123" && again.Key("CurseForge") == "" && again.State.Owner == "S-1-5-21-1");

        string text = File.ReadAllText(settings);
        File.WriteAllText(settings, text.Replace("\"SelfProtection\":true", "\"SelfProtection\":false"));
        Checks.That("a setting that something else changed in the file is put back while Theseus runs", text != File.ReadAllText(settings) && again.Repair() && File.ReadAllText(settings) == text && !again.Repair());
        File.Delete(settings);
        Checks.That("a deleted file comes back too", again.Repair() && File.ReadAllText(settings) == text);
        File.WriteAllText(settings, text.Replace("\"SelfProtection\":true", "\"SelfProtection\":false"));
        var after = new SettingsStore(folder, key);
        Checks.That("a change made while Theseus was off isn't believed, and the saved copy counts", after.Now is { SelfProtection: true, Strictness: 2 } && !after.WasReset && after.Problems.Any());

        // A key that belongs to another website, or that was taken from another PC.
        after.State.Keys["CurseForge"] = after.State.Keys["VirusTotal"];
        Checks.That("a key can't be moved to another website", after.Key("CurseForge") == "" && after.Key("VirusTotal").Length > 0);
        File.WriteAllText(settings, "rubbish");
        File.WriteAllText(settings + ".bak", "rubbish");
        var reset = new SettingsStore(folder, key);
        Checks.That("when both copies are damaged, it goes back to the defaults and says so", reset.WasReset && reset.Now.Strictness == 4 && reset.Now.SelfProtection);
        reset.SetKey("VirusTotal", "");
        Checks.That("a key can be removed", reset.Key("VirusTotal") == "");
    }

    private static void Logs(string work)
    {
        Checks.Section("Logs");
        string folder = Path.Combine(work, "logs");
        Directory.CreateDirectory(folder);
        string old = Path.Combine(folder, "theseus-2026-01-01.log");
        File.WriteAllText(old, "old");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-31));
        using (var log = new LogFile(folder, "theseus"))
        {
            log.Write("one\r\nline");
            log.Keep = false;
            log.Write("this isn't kept");
        }

        string[] files = Directory.GetFiles(folder);
        Checks.That("a line is a line, whatever is in it", files.Length == 1 && File.ReadAllLines(files[0]) is [var line] && line.EndsWith("  one | line", StringComparison.Ordinal), string.Join(", ", files));
        Checks.That("logs older than 30 days are deleted, and nothing is written when the user switched them off", !File.Exists(old));
    }

    private static async Task Messages()
    {
        Checks.Section("Messages on the channel");
        using var pipe = new MemoryStream();
        await Message.Write(pipe, new Message { Id = 7, Cmd = Commands.SetSettings, Data = Message.Pack(new AppSettings { Strictness = 6, CloseAt = null }) }, default);
        pipe.Position = 0;
        var back = await Message.Read(pipe, default);
        Checks.That("settings arrive the way they were sent", back is { Id: 7, Cmd: Commands.SetSettings, T: "req" } && Message.Unpack<AppSettings>(back.Data) is { Strictness: 6, CloseAt: null, SelfProtection: true });
        Checks.That("the end of the channel is noticed", await Message.Read(pipe, default) is null);
        foreach (var (what, bytes) in new (string, byte[])[] { ("impossibly long", [0xFF, 0xFF, 0xFF, 0x7F, 1]), ("of a negative length", [0xFF, 0xFF, 0xFF, 0xFF, 1]), ("that isn't a message", [2, 0, 0, 0, (byte)'x', (byte)'y']) })
        {
            bool refused = false;
            try
            {
                await Message.Read(new MemoryStream(bytes), default);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                refused = true;
            }

            Checks.That($"something {what} is refused", refused);
        }

        Checks.That("a message that stops halfway is the end", await Message.Read(new MemoryStream([10, 0, 0, 0, (byte)'{']), default) is null);
    }

    private static void Files(string work)
    {
        Checks.Section("Theseus's own files");
        string programs = Path.Combine(work, "programs"), data = Path.Combine(work, "program data");
        Directory.CreateDirectory(Path.Combine(programs, "opener"));
        Directory.CreateDirectory(data);
        string[] names = ["Theseus.exe", "Theseus.Service.exe", Path.Combine("opener", "rules.txt")];
        foreach (string name in names)
        {
            File.WriteAllText(Path.Combine(programs, name), "the real " + name);
        }

        string At(string name) => Path.Combine(programs, name);
        bool AllReal() => names.All(n => File.Exists(At(n)) && File.ReadAllText(At(n)) == "the real " + n);
        List<string> log = [];
        var key = MasterKey.Open(data);
        using (var files = new ProgramFiles(programs, data, key, log.Add))
        {
            Checks.That("a new version is learned, with a spare copy", files.IsNew && files.Check().Count == 0 && files.Count == 3 && !files.IsNew && files.AllThere());
            Checks.That("nothing to do while nothing changed", files.Check().Count == 0 && AllReal());
            files.Hold();
            File.ReadAllText(At(names[0]));
            if (OperatingSystem.IsWindows())
            {
                Checks.That("while it runs, nobody can change, rename or delete them, and everyone can read them",
                    Refused(() => File.WriteAllText(At(names[0]), "x")) && Refused(() => File.Delete(At(names[1]))) && Refused(() => File.Move(At(names[2]), At("y"))) && AllReal());
            }
        }

        File.WriteAllText(At(names[1]), "a virus");
        File.Delete(At(names[2]));
        using (var files = new ProgramFiles(programs, data, key, log.Add))
        {
            Checks.That("one that's missing is noticed", !files.AllThere());
            var back = files.Check();
            Checks.That("files that were changed or deleted while Theseus was off are put back", back.Order().SequenceEqual(new[] { names[1], names[2] }.Order()) && AllReal() && Directory.GetFiles(programs, "*", SearchOption.AllDirectories).Length == 3, string.Join(" | ", log));
            byte[] spare = File.ReadAllBytes(Path.Combine(data, "spare.zip"));
            File.WriteAllText(At(names[0]), "a virus");
            using (var zip = System.IO.Compression.ZipFile.Open(Path.Combine(data, "spare.zip"), System.IO.Compression.ZipArchiveMode.Update))
            {
                zip.GetEntry("Theseus.exe")!.Delete();
                using var to = zip.CreateEntry("Theseus.exe").Open();
                to.Write(Encoding.UTF8.GetBytes("a virus in the spare copy"));
            }

            Checks.That("a spare copy that was changed itself is never used", files.Check().Count == 0 && File.ReadAllText(At(names[0])) == "a virus" && log[^1].Contains("damaged"), string.Join(" | ", log));
            File.WriteAllBytes(Path.Combine(data, "spare.zip"), spare);
            Checks.That("with the good one it works", files.Check() is ["Theseus.exe"] && AllReal(), string.Join(" | ", log));
            int times = 0;
            for (int i = 0; i < 12; i++)
            {
                File.WriteAllText(At(names[2]), "again");
                times += files.Check().Count;
            }

            Checks.That("something that keeps changing the same file isn't fought forever", times == 4, times.ToString());
        }

        string hosts = Path.Combine(work, "hosts");
        File.WriteAllText(hosts, "# a comment with api.github.com\r\n127.0.0.1 localhost\r\n0.0.0.0\tWWW.VirusTotal.com other.example # x\r\n");
        Checks.That("a site that the hosts file sends somewhere else is found", Firewall.RedirectedSites(hosts, Core.Online.Web.Allowed) is ["www.virustotal.com"] && Firewall.RedirectedSites(hosts + ".none", Core.Online.Web.Allowed).Count == 0);
    }

    private static bool Refused(Action change)
    {
        try
        {
            change();
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void Rights()
    {
        Checks.Section("Locks on a Windows service");
        Checks.That("the locked rights are locked", ServiceControl.IsLocked(ServiceControl.Locked) && ServiceControl.IsLocked(ServiceControl.LockedButStartable));
        Checks.That("the normal ones aren't", !ServiceControl.IsLocked(ServiceControl.Open));
        foreach (string right in new[] { "WP", "DC", "SD", "WD", "WO", "GA", "0xf01ff", "0x20" })
        {
            if (ServiceControl.IsLocked(ServiceControl.Locked + $"(A;;{right};;;WD)"))
            {
                Checks.That($"a new right ({right}) for everyone is noticed", false);
            }
        }

        Checks.That("Windows writes the same rights in another way", ServiceControl.IsLocked("D:(A;;0xf01ff;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;0x2018d;;;IU)"));
    }
}
