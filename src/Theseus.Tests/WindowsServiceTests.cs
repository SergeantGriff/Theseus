using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Theseus.Core.Backups;
using Theseus.Core.Guarding;
using Theseus.Core.Online;
using Theseus.Core.Protecting;
using Theseus.Core.Settings;
using Theseus.Core.Storage;
using Theseus.Core.Talk;
using Theseus.Core.Windows;
using Theseus.Service;

namespace Theseus.Tests;

/// <summary>
/// Stage 4 on real Windows: the channel, the firewall, who ended which program, and the service's work from beginning to end.
/// The installed service itself is tested by scripts/test-stage4.ps1.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsServiceTests
{
    private static readonly string Me = Environment.ProcessPath!, Here = AppContext.BaseDirectory.TrimEnd('\\');

    public static async Task Run(string work, string? node)
    {
        string folder = Path.Combine(work, "service");
        Directory.CreateDirectory(folder);
        ClosedOff();
        Starts();
        ForeignCode(folder);
        WhoEndedIt();
        await Channel();
        if (node is not null)
        {
            Walls(folder, node);
        }

        await CutOff();
        await Together(folder);
        await Itself(folder);
    }

    /// <summary>What a second copy of the tests does: it closes itself off and waits.</summary>
    public static int Inside(string how)
    {
        Console.WriteLine(how == "service" ? Programs.CloseOff() : Programs.CloseOffWindow());
        Thread.Sleep(60000);
        return 0;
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

    // ---- programs that are closed off

    private static void ClosedOff()
    {
        Checks.Section("Closed off from other programs");
        Process.LeaveDebugMode(); // PowerShell, which starts these tests, gives itself this right
        foreach (string how in new[] { "service", "window" })
        {
            using var other = Process.Start(new ProcessStartInfo(Me, [Path.Combine(Here, "Theseus.Tests.dll"), "--closed-off", how]) { RedirectStandardOutput = true, UseShellExecute = false })!;
            bool worked = other.StandardOutput.ReadLine() == "True";
            const uint end = 0x1, thread = 0x2, write = 0x28, freeze = 0x800, look = 0x1000;
            bool Can(uint what)
            {
                using var handle = OpenProcess(what, false, other.Id);
                return !handle.IsInvalid;
            }

            if (how == "service")
            {
                Checks.That("the service can be seen, but not ended, frozen or changed, even by an administrator", worked && Can(look) && !Can(end) && !Can(freeze) && !Can(write) && !Can(thread));
                Process.EnterDebugMode(); // the honest limit: malware with full rights can still do this
                other.Kill();
                Process.LeaveDebugMode();
            }
            else
            {
                Checks.That("nothing can be added to the window", worked && Can(look) && !Can(write) && !Can(thread) && !Can(freeze));
                other.Kill();
            }

            other.WaitForExit();
        }

        Checks.That("this isn't safe mode, and the PC isn't shutting down", !Programs.SafeMode && !Programs.ShuttingDown);
    }

    private static void Starts()
    {
        Checks.Section("One start of the PC and the next");
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
        int counted = key?.GetValue("BootId") as int? ?? 0; // some versions of Windows already keep the next one there
        Checks.That($"Windows counts its starts: this is number {Boot.Now}", int.Parse(Boot.Now) is > 0 and var now && (counted == 0 || counted - now is 0 or 1), counted.ToString());
        Checks.That("only what began since then belongs to this one", Boot.IsThis(Boot.Now, DateTime.UtcNow) && !Boot.IsThis("0", DateTime.UtcNow) && !Boot.IsThis(Boot.Now, DateTime.UtcNow.AddDays(-400)) && !Boot.IsThis("", default));
    }

    private static void ForeignCode(string work)
    {
        Checks.Section("Code of other programs in the window");
        string own = Here, system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string? before = Programs.ForeignCode(Environment.ProcessId, own);
        Checks.That("a normal window has none", before is null, before ?? "");
        string hook = Path.Combine(work, "hook.dll");
        File.Copy(Path.Combine(system, "version.dll"), hook);
        IntPtr loaded = NativeLibrary.Load(hook);
        string? found = Programs.ForeignCode(Environment.ProcessId, own);
        NativeLibrary.Free(loaded);
        Checks.That("code that another program added is found, by name", string.Equals(found, hook, StringComparison.OrdinalIgnoreCase), found ?? "nothing");
        Checks.That("and it's gone when that code is gone", Programs.ForeignCode(Environment.ProcessId, own) is null);

        // Every user can put files in this folder of Windows.
        string hidden = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "hook-" + Guid.NewGuid().ToString("N")[..8] + ".dll");
        File.Copy(Path.Combine(system, "version.dll"), hidden);
        using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
        {
            var owner = new System.Security.AccessControl.FileSecurity();
            owner.SetOwner(me.User!);
            new FileInfo(hidden).SetAccessControl(owner);
        }

        loaded = NativeLibrary.Load(hidden);
        found = Programs.ForeignCode(Environment.ProcessId, own);
        NativeLibrary.Free(loaded);
        File.Delete(hidden);
        Checks.That("also when it hides in a folder of Windows that anyone can write in", string.Equals(found, hidden, StringComparison.OrdinalIgnoreCase), found ?? "nothing");
        Checks.That("Windows' own files can only be changed by administrators, and these test files by anyone", Programs.OnlyAdministratorsCanChange(Path.Combine(system, "kernel32.dll")) && !Programs.OnlyAdministratorsCanChange(hook));
    }

    private static void WhoEndedIt()
    {
        Checks.Section("Which program ended another one");
        using var watch = new KillWatch("Theseus-Test-Kills", _ => { });
        using var first = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true })!;
        using var second = Process.Start(new ProcessStartInfo("ping.exe", "-n 1 127.0.0.1") { CreateNoWindow = true })!;
        Thread.Sleep(500);
        Process.Start(new ProcessStartInfo("cmd.exe", "/c taskkill /f /pid " + first.Id) { CreateNoWindow = true })!.WaitForExit();
        first.WaitForExit(5000);
        second.WaitForExit(5000);
        var killer = watch.WhoEnded(first.Id);
        Checks.That($"Windows says who it was: {killer?.Name}, started by {killer?.StartedBy}", killer is { Name: "taskkill.exe", StartedBy: "cmd.exe" });
        Checks.That("a program that ended by itself has no killer", watch.WhoEnded(second.Id) is null);
    }

    // ---- the channel

    private static async Task<string> Fails(Func<Task> what)
    {
        try
        {
            await what();
            return "";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or TimeoutException)
        {
            return ex.Message;
        }
    }

    private static async Task Channel()
    {
        Checks.Section("The channel between the window and the service");
        string name = "Theseus.Test." + Guid.NewGuid().ToString("N");
        bool elevated = false;
        List<string> attacks = [], done = [];
        var clock = new PretendClock(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var rules = new PipeRules
        {
            Channel = name, Trusted = [Me], Own = Me, Folder = Here, Clock = clock, IsElevated = _ => elevated, Log = _ => { }, Attack = (what, who) => attacks.Add(what + ": " + who),
            NeedsApproval = (what, _) => what == Commands.Pause,
            Do = (_, what, data) => { done.Add(what); return what == Commands.SetKey ? throw new ArgumentException("no such thing") : what; }
        };
        using (var server = new PipeServer(rules))
        {
            using var window = new PipeClient(Me, name);
            window.Start();
            Checks.That("the window connects", await Until(() => window.Connected && server.Connected == 1, 10));
            Checks.That("a question gets its answer", await window.Ask<string>(Commands.Status) == Commands.Status);
            Checks.That("many at once each get their own", (await Task.WhenAll(Enumerable.Range(0, 200).Select(i => window.Ask<string>("q" + i)))).Select((a, i) => a == "q" + i).All(x => x));
            Checks.That("a problem comes back in words", await Fails(() => window.Ask<string>(Commands.SetKey)) == "no such thing");
            string? heard = null;
            window.Heard += (what, data) => heard = what + Message.Unpack<string>(data);
            server.Tell("notice", "x");
            Checks.That("the service can say something by itself", await Until(() => heard == "noticex", 5));

            done.Clear();
            Checks.That("lowering the protection needs Windows' approval", await Fails(() => window.Ask<string>(Commands.Pause)) == Commands.NeedsApproval && done.Count == 0);
            Checks.That("the window can't approve that itself", (await Fails(() => window.Ask<bool>(Commands.Approve, new Approval(Environment.ProcessId)))).Contains("Windows has to ask"));
            window.AskWindows = () => Task.FromResult(false);
            Checks.That("when the user says no to Windows, nothing happens", (await Fails(() => window.Ask<string>(Commands.Pause))).Contains("wasn't approved") && done.Count == 0);
            int asked = 0;
            window.AskWindows = async () =>
            {
                asked++;
                using var approved = new PipeClient(Me, name); // it's what "Theseus.exe --approve" does
                approved.Start();
                await Until(() => approved.Connected, 5);
                elevated = true;
                bool counted = await approved.Ask<bool>(Commands.Approve, new Approval(Environment.ProcessId)), other = await approved.Ask<bool>(Commands.Approve, new Approval(4));
                elevated = false;
                return counted && !other;
            };
            Checks.That("when they say yes, it's done", await window.Ask<string>(Commands.Pause) == Commands.Pause && asked == 1 && done is [Commands.Pause]);
            clock.Now += TimeSpan.FromMinutes(9.9);
            Checks.That("one yes lasts 10 minutes", await window.Ask<string>(Commands.Pause) == Commands.Pause && asked == 1);
            clock.Now += TimeSpan.FromMinutes(0.2);
            Checks.That("and not longer", await window.Ask<string>(Commands.Pause) == Commands.Pause && asked == 2);
            clock.Now += TimeSpan.FromMinutes(20);

            string hook = Path.Combine(Path.GetTempPath(), "hook-" + Guid.NewGuid().ToString("N")[..8] + ".dll");
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "version.dll"), hook);
            IntPtr loaded = NativeLibrary.Load(hook);
            Checks.That("a window with another program's code in it can't lower anything, and the user hears about it", (await Fails(() => window.Ask<string>(Commands.Pause))).Contains("added its code") && attacks.Count == 1 && attacks[0].Contains(hook, StringComparison.OrdinalIgnoreCase), string.Join(", ", attacks));
            NativeLibrary.Free(loaded);
            File.Delete(hook);

            // A program that isn't Theseus, talking the same way.
            string say = $"$p = New-Object IO.Pipes.NamedPipeClientStream('.', '{name}', 'InOut'); $p.Connect(5000); $b = [Text.Encoding]::UTF8.GetBytes('{{\"t\":\"req\",\"id\":1,\"cmd\":\"status\"}}'); "
                + "try { $p.Write([BitConverter]::GetBytes($b.Length), 0, 4); $p.Write($b, 0, $b.Length); $p.Flush(); Start-Sleep -Milliseconds 500; $a = New-Object byte[] 100; 'answer ' + $p.Read($a, 0, 100) } catch { 'refused' }";
            done.Clear();
            string answer = Output("powershell.exe", "-NoProfile", "-Command", say);
            Checks.That("any other program is refused", answer is "refused" or "answer 0" && done.Count == 0, answer);
            Checks.That("the window goes on", await window.Ask<string>(Commands.Status) == Commands.Status);
        }

        // Another program was first.
        attacks.Clear();
        using (var impostor = new NamedPipeServerStream(name, PipeDirection.InOut, 1))
        {
            var waiting = impostor.WaitForConnectionAsync();
            using var real = new PipeServer(rules with { Own = @"C:\Program Files\Theseus\Theseus.Service.exe" });
            Checks.That("another program that takes the channel's name first is reported", await Until(() => attacks.Count > 0, 15) && attacks[0].Contains("passes for the Theseus service"), string.Join(", ", attacks));
        }

        // Another user of this PC.
        List<string> log = [];
        using (var server = new PipeServer(rules with { Owner = () => "S-1-5-21-1-2-3-1001", Log = log.Add }))
        {
            using var window = new PipeClient(Me, name);
            string told = "";
            window.Heard += (what, _) => told = what;
            window.Start();
            Checks.That("the window of another Windows user is told so, and isn't listened to", await Until(() => told == Commands.OtherUser, 10) && server.Connected == 0, told);
            await Task.Delay(4000);
            Checks.That("trying again and again fills no log", log.Count == 1, string.Join(" | ", log));
            elevated = true;
            Checks.That("an administrator can still help, such as the installer", await Until(() => server.Connected == 1, 10));
            elevated = false;
        }

        using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
        using (new PipeServer(rules with { Owner = () => me.User!.Value }))
        {
            using var window = new PipeClient(Me, name);
            window.Start();
            Checks.That("the user who Theseus works for is listened to", await Until(() => window.Connected, 10) && await window.Ask<string>(Commands.Status) == Commands.Status);
        }

        using (var other = new PipeServer(rules))
        {
            using var window = new PipeClient(@"C:\Program Files\Theseus\Theseus.Service.exe", name);
            window.Start();
            Checks.That("the window doesn't believe a service from another folder", !await Until(() => window.Connected, 3));
        }
    }

    private static string Output(string program, params string[] words)
    {
        using var run = Process.Start(new ProcessStartInfo(program, words) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        string all = run.StandardOutput.ReadToEnd().Trim();
        run.WaitForExit();
        return all;
    }

    // ---- the firewall

    private static void Walls(string work, string node)
    {
        Checks.Section("Firewall for Theseus");
        string online = Path.Combine(work, "online.exe"), offline = Path.Combine(work, "offline.exe"), stranger = Path.Combine(work, "stranger.exe");
        foreach (string copy in new[] { online, offline, stranger })
        {
            File.Copy(node, copy);
        }

        string Connect(string program, string host, int port) => Output(program, "-e",
            $"const s=require('net').connect({port},'{host}');s.on('connect',()=>{{console.log('open');process.exit()}});s.on('error',e=>{{console.log(e.code);process.exit()}});setTimeout(()=>{{console.log('nothing');process.exit()}},9000)");
        bool In(string program)
        {
            using var listens = Process.Start(new ProcessStartInfo(program, ["-e", "const s=require('net').createServer(c=>c.end('x'));s.listen(0,()=>console.log(s.address().port));setTimeout(()=>process.exit(),20000)"]) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            try
            {
                using var caller = new TcpClient();
                return caller.ConnectAsync("127.0.0.1", int.Parse(listens.StandardOutput.ReadLine()!)).Wait(3000) && caller.Connected && caller.GetStream().ReadByte() == 'x';
            }
            catch (Exception ex) when (ex is AggregateException or SocketException or IOException)
            {
                return false;
            }
            finally
            {
                listens.Kill();
            }
        }

        const string site = "api.modrinth.com";
        Checks.That("without it, everything gets through", Connect(online, site, 443) == "open" && Connect(offline, site, 443) == "open" && Connect(online, site, 80) == "open" && In(online) && In(offline));
        using var wall = new Firewall(online, [offline, Path.Combine(work, "isn't there.exe")]);
        wall.Start();
        string is443 = Connect(online, site, 443), is80 = Connect(online, site, 80), not443 = Connect(offline, site, 443), not53 = Connect(offline, "1.1.1.1", 53);
        Checks.That("the service goes online, but only encrypted", wall.IsOn && is443 == "open" && is80 == "EACCES", $"443 {is443}, 80 {is80}");
        Checks.That("the other parts of Theseus have no internet at all", not443 is "EACCES" or "ENOTFOUND" && not53 == "EACCES", $"443 {not443}, 53 {not53}");
        Checks.That("nothing can connect in to any of them", !In(online) && !In(offline));
        Checks.That("other programs notice nothing", Connect(stranger, site, 80) == "open" && Connect(stranger, site, 443) == "open" && In(stranger));

        Checks.That("nothing to repair while nothing changed", !wall.Repair());
        Checks.That("another program can delete one of its rules", DeleteRule(wall.Rules[^1]) == 0);
        Checks.That("then every rule is put back", wall.Repair() && !wall.Repair() && Connect(online, site, 80) == "EACCES" && !In(offline));

        Checks.That("no other program blocks it", wall.ForeignBlocks().Count == 0, string.Join(", ", wall.ForeignBlocks()));
        Output("netsh.exe", "advfirewall", "firewall", "add", "rule", "name=Evil rule", "dir=out", "action=block", "program=" + online, "enable=yes", "profile=any");
        try
        {
            var blocks = wall.ForeignBlocks();
            string blocked = Connect(online, site, 443);
            Checks.That($"a rule of another program that blocks it is found, by name: {string.Join(", ", blocks.Select(b => b.Name).Distinct())}", blocks.Count > 0 && blocks.All(b => b.Name == "Evil rule" && b.Program == online) && blocked == "EACCES", blocked);
        }
        finally
        {
            Output("netsh.exe", "advfirewall", "firewall", "delete", "rule", "name=Evil rule");
        }

        Checks.That("and gone when that rule is gone", wall.ForeignBlocks().Count == 0 && Connect(online, site, 443) == "open");
        wall.Stop();
        Checks.That("when Theseus stops, its rules are gone, and everything gets through again", Connect(online, site, 80) == "open" && Connect(offline, site, 443) == "open" && In(offline));
    }

    private static uint DeleteRule(ulong id)
    {
        uint opened = FwpmEngineOpen0(null, 10, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
        if (opened != 0)
        {
            return opened;
        }

        uint code = FwpmFilterDeleteById0(engine, id);
        _ = FwpmEngineClose0(engine);
        return code;
    }

    private static async Task CutOff()
    {
        Checks.Section("Cut off from the internet");
        var ask = new Uri("https://api.modrinth.com/");
        using var web = new Web();
        var before = await web.Ask(ask);
        Checks.That("normally it isn't", before.Code is 200 or 301 && !web.CutOff, before.Code.ToString());
        Output("netsh.exe", "advfirewall", "firewall", "add", "rule", "name=Evil rule 2", "dir=out", "action=block", "program=" + Me, "enable=yes", "profile=any");
        try
        {
            using var other = new Web();
            var during = await other.Ask(ask);
            Checks.That("a program that blocks it is noticed", during.Code == 0 && other.CutOff, during.Code.ToString());
        }
        finally
        {
            Output("netsh.exe", "advfirewall", "firewall", "delete", "rule", "name=Evil rule 2");
        }

        using var again = new Web(new PretendInternet(_ => (0, "")));
        await again.Ask(ask);
        Checks.That("a website that's down isn't the same thing", !again.CutOff);
    }

    // ---- all of it together

    private static async Task Together(string work)
    {
        Checks.Section("The service's work, asked through the channel");
        string root = Path.Combine(work, "pc"), mods = Path.Combine(root, "mods"), downloads = Path.Combine(root, "Downloads"), data = Path.Combine(root, "data"), name = "Theseus.Test." + Guid.NewGuid().ToString("N");
        foreach (string folder in new[] { mods, downloads, data })
        {
            Directory.CreateDirectory(folder);
        }

        bool elevated = false, ran = false;
        List<Notice> told = [];
        Notice? Told(NoticeKind kind)
        {
            lock (told)
            {
                return told.LastOrDefault(n => n.Kind == kind);
            }
        }

        var place = new Place
        {
            Programs = Here, Data = data, Channel = name, AlsoTrusted = [Me], Reader = new PretendReader(), IsElevated = _ => elevated, RunInstaller = (_, _) => ran = true,
            Internet = new PretendInternet(_ => (200, "{\"project_id\":\"Known1\",\"published\":\"2020-01-01T00:00:00Z\",\"downloads\":100000}"))
        };
        using var window = new PipeClient(Me, name);
        window.Heard += (what, body) =>
        {
            if (what == Commands.NoticeEvent)
            {
                lock (told)
                {
                    told.Add(Message.Unpack<Notice>(body)!);
                }
            }
        };
        window.Start();
        window.AskWindows = async () =>
        {
            using var approved = new PipeClient(Me, name);
            approved.Start();
            await Until(() => approved.Connected, 5);
            elevated = true;
            bool yes = await approved.Ask<bool>(Commands.Approve, new Approval(Environment.ProcessId));
            elevated = false;
            return yes;
        };
        var lowering = window.AskWindows;
        string Log() => string.Join(" | ", Directory.GetFiles(Path.Combine(data, "logs")).SelectMany(ReadLines).TakeLast(12));
        async Task<QuarantineView[]> Quarantined() => await window.Ask<QuarantineView[]>(Commands.Quarantine) ?? [];

        using (var service = new Protection(place))
        {
            Checks.That("the window finds it", await Until(() => window.Connected, 15), Log());
            var status = await window.Ask<StatusAnswer>(Commands.Status);
            Checks.That("it says how it's doing", status is { Paused: false, SelfProtection: true, Firewall: true, Broken: [], InQuarantine: 0 }, string.Join(", ", status?.Broken ?? []) + Log());
            var settings = (await window.Ask<AppSettings>(Commands.Settings))!;
            foreach (string bad in new[] { @"C:\Windows\System32", @"\\server\mods", "mods", @"C:\", Here, data })
            {
                string answer = await Fails(() => window.Ask<AppSettings>(Commands.SetSettings, settings with { ModsFolders = [bad] }));
                if (!answer.StartsWith("Theseus can't scan", StringComparison.Ordinal))
                {
                    Checks.That($"it doesn't scan {bad}", false, answer);
                }
            }

            settings = settings with { ModsFolders = [mods], DownloadFolders = [downloads] };
            await window.Ask<AppSettings>(Commands.SetSettings, settings);
            Checks.That("folders to scan can be added without approval, but not one of Windows, of Theseus or on another PC", (await window.Ask<AppSettings>(Commands.Settings))!.ModsFolders is [var added] && added == mods);

            File.WriteAllText(Path.Combine(mods, "good.jar"), "a good mod");
            await Task.Delay(1500);
            File.WriteAllText(Path.Combine(mods, "bad.jar"), "DANGEROUS");
            Checks.That("a dangerous mod goes to Quarantine, and the window hears it", await Until(() => Told(NoticeKind.DangerousBlocked) is not null && !File.Exists(Path.Combine(mods, "bad.jar")), 20) && (await Quarantined()) is [{ Name: "bad.jar" }] && File.Exists(Path.Combine(mods, "good.jar")), Log());

            var locked = (await Quarantined())[0];
            window.AskWindows = null;
            Checks.That("restoring it needs approval", await Fails(() => window.Ask<object>(Commands.Restore, new QuarantineChoice(locked.Id))) == Commands.NeedsApproval && (await Quarantined()).Length == 1);
            Checks.That("so does turning off a Scan Method", await Fails(() => window.Ask<AppSettings>(Commands.SetSettings, settings with { UseTheseusScanner = false })) == Commands.NeedsApproval);
            Checks.That("and a change it can't even read", await Fails(() => window.Ask<AppSettings>(Commands.SetSettings, "rubbish")) == Commands.NeedsApproval);
            window.AskWindows = lowering;
            await window.Ask<JsonElement>(Commands.Restore, new QuarantineChoice(locked.Id));
            Checks.That("with approval it comes back, and stays", await Until(() => File.Exists(Path.Combine(mods, "bad.jar")), 10) && (await Quarantined()).Length == 0, Log());

            await window.Ask<bool>(Commands.Pause, new PauseChoice(10));
            File.WriteAllText(Path.Combine(mods, "second.jar"), "DANGEROUS second");
            await Task.Delay(3000);
            status = await window.Ask<StatusAnswer>(Commands.Status);
            Checks.That("while it's paused, nothing is touched", File.Exists(Path.Combine(mods, "second.jar")) && status is { Paused: true, PausedUntil: not null } && status.PausedUntil - DateTime.UtcNow < TimeSpan.FromMinutes(10), Log());
            await window.Ask<bool>(Commands.Resume);
            Checks.That("then it scans what came in", await Until(() => !File.Exists(Path.Combine(mods, "second.jar")), 20) && !(await window.Ask<StatusAnswer>(Commands.Status))!.Paused, Log());

            File.WriteAllText(Path.Combine(root, "options.txt"), "renderDistance:24\nfov:0.0\n");
            int saved = await window.Ask<int>(Commands.BackUpNow);
            File.WriteAllText(Path.Combine(root, "options.txt"), "renderDistance:12\nfov:0.0\n");
            var copies = await window.Ask<CopyAnswer[]>(Commands.Backups) ?? [];
            bool counted = saved == 1 && copies is [{ Different: 1 }];
            var changes = counted ? await window.Ask<ChangedSetting[]>(Commands.ChangedSettings, new CopyChoice(copies[0].Copy.Id)) ?? [] : [];
            string pack = await window.Ask<string>(Commands.CrashPack) ?? "";
            Checks.That("game settings are saved, and it says what's different now", counted && changes is [var one] && SettingsKeeper.InWords(one) == "Render distance, Minecraft, 24 to 12", $"{saved}, {copies.Length} {Log()}");
            Checks.That("the crash pack comes through the channel, without the name of the user or the PC", pack.Contains("Render distance, Minecraft, 24 to 12") && !pack.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && !pack.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
            await window.Ask<bool>(Commands.RestoreSettings, new CopyChoice(copies[0].Copy.Id));
            Checks.That("they're put back exactly", File.ReadAllText(Path.Combine(root, "options.txt")) == "renderDistance:24\nfov:0.0\n" && (await window.Ask<CopyAnswer[]>(Commands.Backups))!.Length == 2, Log());
            await window.Ask<bool>(Commands.CheckUpdates);
            Checks.That("it says which mod updates there are", await window.Ask<UpdatesAnswer>(Commands.Updates) is { Updates.Count: 0, Old.Count: 0 });

            Checks.That("only the installer can stop it", (await Fails(() => window.Ask<bool>(Commands.Stop))).Contains("Only the Theseus installer"));
            elevated = true;
            Checks.That("or hand over what was chosen, or delete every held mod, even with administrator rights", (await Fails(() => window.Ask<bool>(Commands.Setup, new SetupChoices("key", "", false, false)))).Contains("Only the Theseus installer")
                && (await Fails(() => window.Ask<bool>(Commands.DeleteHeld))).Contains("Only the Theseus installer") && (await window.Ask<AppSettings>(Commands.Settings))!.StartWithWindows);
            elevated = false;
            await window.Ask<bool>(Commands.UpdateTheseus);
            PartsAnswer? parts = null;
            Checks.That("an update that can't work says why, and changes nothing", await Until(() => (parts = window.Ask<PartsAnswer>(Commands.Parts).GetAwaiter().GetResult()) is { Updating: false, Trouble.Length: > 0 }, 20) && !ran, parts?.Trouble ?? "");
            Checks.That("rubbish instead of a key is refused", (await Fails(() => window.Ask<bool>(Commands.SetKey, new KeyChoice("VirusTotal", "with a space")))).Length > 0 && (await Fails(() => window.Ask<bool>(Commands.SetKey, new KeyChoice("Elsewhere", "key")))).Length > 0);
            Checks.That("a request it doesn't know is refused", (await Fails(() => window.Ask<bool>("format C:"))).Contains("doesn't know"));
            await window.Ask<bool>(Commands.Pause, new PauseChoice(null));
            service.WriteEnd("asked");
        }

        Checks.That("the window notices that it's gone", await Until(() => !window.Connected, 5));
        lock (told)
        {
            told.Clear();
        }

        using (var service = new Protection(place))
        {
            await Until(() => window.Connected, 15);
            var status = await window.Ask<StatusAnswer>(Commands.Status);
            Checks.That("a pause until the PC restarts lasts when only Theseus restarts", status is { Paused: true, PausedUntil: null });
            await Task.Delay(4500);
            Checks.That("an end that was asked for is no news", Told(NoticeKind.TurnedOff) is null && !(await window.Ask<Notice[]>(Commands.Notices))!.Any(n => n.Kind is NoticeKind.TurnedOff or NoticeKind.Restarted), Log());
            await window.Ask<bool>(Commands.Resume);
            await Task.Delay(500);
        }

        // Now it just disappears, and something changes a mod in the meantime. The guard helper saw who it was.
        await Task.Delay(1500);
        File.AppendAllText(Path.Combine(mods, "good.jar"), " and a virus");
        var note = new SealedTable<StopNote>(Path.Combine(data, StopNote.File), MasterKey.Open(data).For(StopNote.Key));
        note.Change(new StopNote { Boot = "test", At = DateTime.UtcNow, By = "evil.exe", StartedBy = "cmd.exe" });
        await Task.Delay(6000);
        using (var service = new Protection(place))
        {
            await Until(() => window.Connected, 15);
            Notice? news = null;
            for (int i = 0; i < 50 && news is null; i++, await Task.Delay(200))
            {
                news = (await window.Ask<Notice[]>(Commands.Notices))!.FirstOrDefault(n => n.Kind == NoticeKind.TurnedOff);
            }

            Checks.That("when something stopped it, the user hears when, how long, by whom, and which mods changed", news is not null && news.Facts["By"] == "evil.exe" && news.Facts["StartedBy"] == "cmd.exe" && news.Facts["Mods"] == "good.jar" && int.Parse(news.Facts["Off"]) is >= 6 and < 60 && news.Facts.ContainsKey("At"),
                (news is null ? "nothing" : string.Join(", ", news.Facts)) + " " + Log());
        }
    }

    // A GitHub with a new version of Theseus. Its "installer" is a program of Windows, because its version is real and higher.
    private sealed class NewVersion(byte[] file, string version) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var address = request.RequestUri!;
            if (address.Host == "api.github.com" && address.AbsolutePath.Contains(Theseus.Core.Updating.Parts.Own, StringComparison.Ordinal))
            {
                string print = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent($"{{\"tag_name\":\"v{version}\",\"draft\":false,\"prerelease\":false,\"assets\":[{{\"name\":\"Theseus-Setup-{version}.exe\",\"size\":{file.Length},\"digest\":\"sha256:{print}\"}}]}}") });
            }

            if (address.Host == "github.com")
            {
                var onward = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
                onward.Headers.Location = new Uri("https://release-assets.githubusercontent.com/file");
                return Task.FromResult(onward);
            }

            return Task.FromResult(address.Host == "release-assets.githubusercontent.com" ? new HttpResponseMessage { Content = new ByteArrayContent(file) } : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    private static async Task Itself(string work)
    {
        Checks.Section("\"Update Theseus\" in Settings");
        string root = Path.Combine(work, "itself"), mods = Path.Combine(root, "mods"), data = Path.Combine(root, "data"), classes = Path.Combine(root, "game"), name = "Theseus.Test." + Guid.NewGuid().ToString("N"), program = Path.Combine(root, "new.exe");
        Directory.CreateDirectory(mods);
        Directory.CreateDirectory(data);
        File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), program);
        string version = FileVersionInfo.GetVersionInfo(program).ProductVersion ?? "";
        List<(string File, string Options)> ran = [];
        var place = new Place
        {
            Programs = Here, Data = data, Channel = name, AlsoTrusted = [Me], Reader = new PretendReader(), IsElevated = _ => false, Internet = new NewVersion(File.ReadAllBytes(program), version),
            RunInstaller = (file, options) => { lock (ran) { ran.Add((file, options)); } }
        };
        int Ran() { lock (ran) { return ran.Count; } }
        string Log() => string.Join(" | ", Directory.GetFiles(Path.Combine(data, "logs")).SelectMany(ReadLines).TakeLast(12));
        using var window = new PipeClient(Me, name);
        window.Start();
        async Task<Notice[]> Notices() => await window.Ask<Notice[]>(Commands.Notices) ?? [];

        string? java = WindowsGameTests.Java();
        if (java is null || !WindowsGameTests.Build(java, classes))
        {
            Checks.That("the fake game for this test is built", Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null);
            return;
        }

        using (var service = new Protection(place))
        {
            await Until(() => window.Connected, 15);
            var settings = (await window.Ask<AppSettings>(Commands.Settings))! with { ModsFolders = [mods] };
            await window.Ask<AppSettings>(Commands.SetSettings, settings);
            await window.Ask<bool>(Commands.CheckParts);
            bool known = (await window.Ask<PartsAnswer>(Commands.Parts))!.NewTheseus == version;
            await Task.Delay(50000);
            Checks.That("\"Ask me first\" is the default, and then nothing installs by itself", !settings.UpdatesItself && known && Ran() == 0, $"{known} {version} {Log()}");

            using var game = Process.Start(new ProcessStartInfo(Path.Combine(java, "bin", "javaw.exe"), ["-Xmx128m", "-cp", classes, "net.fabricmc.loader.impl.launch.knot.KnotClient", "--gameDir", root]) { WorkingDirectory = root, UseShellExecute = false })!;
            bool playing = await Until(() => window.Ask<StatusAnswer>(Commands.Status).GetAwaiter().GetResult()!.Playing, 20);
            await window.Ask<AppSettings>(Commands.SetSettings, settings with { UpdatesItself = true });
            await Task.Delay(25000);
            Checks.That("\"Automatic\" waits while Minecraft is open", playing && !game.HasExited && Ran() == 0, $"{playing} {game.HasExited} {Log()}");
            game.Kill();
            bool went = await Until(() => Ran() > 0, 40);
            Checks.That("once it's closed, Theseus installs the checked file by itself", went && ran[0].File.StartsWith(data, StringComparison.OrdinalIgnoreCase) && ran[0].Options.StartsWith("/quiet /update", StringComparison.Ordinal) && File.ReadAllBytes(ran[0].File).AsSpan().SequenceEqual(File.ReadAllBytes(program)), Log());
            await Task.Delay(15000);
            Checks.That("and only once", Ran() == 1);
            service.WriteEnd("asked");
        }

        await Until(() => !window.Connected, 5);
        using (var service = new Protection(place)) // still the old version, so the new one didn't start
        {
            await Until(() => window.Connected, 15);
            var news = await Notices();
            await Task.Delay(50000);
            Checks.That("when the old version comes back, the user hears it, and it isn't tried again by itself", news is [{ Kind: NoticeKind.TheseusUpdates } one] && one.Facts["Names"] == "Theseus" && (await window.Ask<PartsAnswer>(Commands.Parts))!.Trouble.Contains("old version came back") && Ran() == 1, $"{news.Length} {Ran()} {Log()}");
            service.WriteEnd("asked");
        }

        await Until(() => !window.Connected, 5);
        string folder = Path.Combine(data, "update");
        Directory.CreateDirectory(folder);
        new SealedTable<Theseus.Core.Updating.UpdateNote>(Path.Combine(folder, "note.txt"), MasterKey.Open(data).For("update")).Change(new Theseus.Core.Updating.UpdateNote { From = "0.0.1", To = Theseus.Core.Product.Version, ByItself = true });
        using (var service = new Protection(place))
        {
            await Until(() => window.Connected, 15);
            var news = await Notices();
            Checks.That("after one that worked, it says which version it installed, and the old news is gone", news is [{ Kind: NoticeKind.TheseusUpdated } one] && one.Facts["Version"] == Theseus.Core.Product.Version, string.Join(", ", news.Select(n => n.Kind)) + Log());
            service.WriteEnd("asked");
        }
    }

    private static string[] ReadLines(string file)
    {
        using var open = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return open.ReadToEnd().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access, bool inherit, int id);

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint kind, IntPtr who, IntPtr session, out IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmEngineClose0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterDeleteById0(IntPtr engine, ulong id);
}
