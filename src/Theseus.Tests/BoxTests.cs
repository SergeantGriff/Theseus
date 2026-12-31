using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;

namespace Theseus.Tests;

/// <summary>
/// Stage 2: the locked box on Windows. This test program runs a copy of itself inside the box, and that copy tries to do
/// everything a mod must never be able to do.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class BoxTests
{
    private static Dictionary<string, string> Windows => new() { ["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot")!, ["DOTNET_EnableDiagnostics"] = "0" };

    public static void Run(string work, OpenerFiles files)
    {
        var box = new WindowsBox();
        string dll = Path.ChangeExtension(typeof(BoxTests).Assembly.Location, ".dll"), dotnet = Environment.ProcessPath!;
        BoxAnswer Inside(string what, int memory = 1024, int seconds = 60, int deadline = 120) => box.Run(new BoxJob(dotnet, [dll, "--inside", what, work], work)
        { Environment = Windows, MemoryMB = memory, ProcessorTime = TimeSpan.FromSeconds(seconds), Deadline = TimeSpan.FromSeconds(deadline) }, default);

        Checks.Section("The locked box");
        string secret = Path.Combine(work, "administrators-only.txt");
        File.WriteAllText(secret, "secret");
        var rules = new FileSecurity();
        rules.SetAccessRuleProtection(true, false);
        rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(secret).SetAccessControl(rules);

        var all = Inside("everything");
        Console.WriteLine(string.Join('\n', all.Output.Split('\n').Where(l => l.Length > 0).Select(l => "      " + l.TrimEnd())));
        bool Said(string line) => all.Output.Contains(line, StringComparison.Ordinal);
        Checks.That("a program runs in it and can answer", all is { ExitCode: 0, Problem: null } && Said("hello"), $"code {all.ExitCode:X}, {all.Problem}");
        Checks.That("it has no administrator rights", Said("administrator: no"));
        Checks.That("it can't write to its own folder, the user's folders, or ProgramData", Said("write here: no") && Said("write user: no") && Said("write programdata: no"));
        Checks.That("it can't change the registry", Said("registry: no"));
        Checks.That("it can't read what only administrators may read", Said("read secret: no"));
        Checks.That("it can't start another program", Said("start program: no"));
        Checks.That("it sees none of this PC's settings", Said("settings: SystemRoot") && !Said("USERPROFILE"));
        Checks.That("it runs at the lowest priority", Said("priority: Idle"));

        var watch = Stopwatch.StartNew();
        var greedy = Inside("memory", memory: 400);
        Checks.That("it's stopped when it takes too much memory", greedy.ExitCode != 0 && !greedy.Output.Contains("got it all"), greedy.Output);
        var busy = Inside("busy", seconds: 5);
        Checks.That("it's stopped when it uses too much processor time", busy.Problem == "it took too long", $"code {busy.ExitCode:X}, {busy.Problem}, {watch.Elapsed.TotalSeconds:0} s");
        var asleep = Inside("sleep", deadline: 5);
        Checks.That("it's stopped at the deadline", asleep.Problem == "it took too long", $"{asleep.Problem}");
        var loud = Inside("loud");
        Checks.That("printing without end is cut off at 1 MB", loud.Output.Length is > 500_000 and < 1_100_000, loud.Output.Length.ToString());

        // The mod checker's part of the box: what Node itself refuses, on top of Windows.
        string probe = Path.Combine(work, "probe.cjs");
        File.WriteAllText(probe, """
            const tries = {
              read: () => require('fs').readFileSync(process.env.SystemRoot + '\\win.ini'),
              list: () => require('fs').readdirSync(process.env.SystemRoot),
              write: () => require('fs').writeFileSync(__dirname + '\\made-by-node.txt', 'x'),
              start: () => { const r = require('child_process').spawnSync('cmd.exe', ['/c', 'echo x']); if (r.error) throw r.error; },
              worker: () => new (require('worker_threads').Worker)('1', { eval: true }),
            };
            for (const [name, go] of Object.entries(tries)) { let said = 'YES'; try { go(); } catch (e) { said = 'no'; } console.log(name + ': ' + said); }
            const s = require('net').connect({ host: '127.0.0.1', port: 9 });
            s.on('connect', () => { console.log('online: YES'); process.exit(); });
            s.on('error', e => { console.log('online: ' + (e.code === 'ERR_ACCESS_DENIED' ? 'no' : 'YES, ' + e.code)); process.exit(); });
            """);
        BoxAnswer node;
        try
        {
            node = box.Run(new BoxJob(files.Node, ["--permission", "--allow-fs-read=" + probe, probe], work) { Environment = Windows }, default);
        }
        finally
        {
            File.Delete(probe);
        }

        Checks.That("the mod checker's Node can't read other files, save, start programs, make helpers or go online",
            new[] { "read", "list", "write", "start", "worker", "online" }.All(n => node.Output.Contains(n + ": no")), node.Output.ReplaceLineEndings(" | ") + node.Problem);

        Checks.Section("Notes that Windows attaches to downloads");
        string download = Path.Combine(work, "download.jar");
        File.WriteAllText(download, "x");
        Checks.That("a file without a note", DownloadNote.SiteOf(download) == "");
        File.WriteAllText(download + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://cdn.modrinth.com/x.jar\r\n");
        Checks.That("a file with one", DownloadNote.SiteOf(download) == "cdn.modrinth.com", DownloadNote.SiteOf(download));
        File.Delete(download);
        File.Delete(secret);
    }

    /// <summary>What the copy inside the box does.</summary>
    public static int Inside(string what, string work)
    {
        static string Try(Action action)
        {
            try
            {
                action();
                return "YES";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return "no";
            }
        }

        static void Make(string path) => File.WriteAllText(path, "made in the box");
        switch (what)
        {
            case "everything":
                Console.WriteLine("hello");
                using (var me = WindowsIdentity.GetCurrent())
                {
                    Console.WriteLine("administrator: " + (new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator) ? "YES" : "no"));
                }

                string name = "theseus-box-" + Guid.NewGuid().ToString("N") + ".txt";
                Console.WriteLine("write here: " + Try(() => Make(Path.Combine(work, name))));
                Console.WriteLine("write user: " + Try(() => Make(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name))));
                Console.WriteLine("write programdata: " + Try(() => Make(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), name))));
                Console.WriteLine("registry: " + Try(() => Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Software\\TheseusBoxTest").Dispose()));
                Console.WriteLine("read secret: " + Try(() => File.ReadAllText(Path.Combine(work, "administrators-only.txt"))));
                Console.WriteLine("start program: " + Try(() => Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false })!.WaitForExit()));
                Console.WriteLine("settings: " + string.Join(", ", Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(k => !k.StartsWith("DOTNET", StringComparison.Ordinal)).Order()));
                Console.WriteLine("priority: " + Process.GetCurrentProcess().PriorityClass);
                // Not a check yet: Windows' firewall closes this in stage 4.
                Console.WriteLine("could reach the internet without the firewall: " + Try(() =>
                {
                    using var to = new TcpClient();
                    if (!to.ConnectAsync("api.modrinth.com", 443).Wait(5000))
                    {
                        throw new TimeoutException();
                    }
                }));
                return 0;
            case "memory":
                var kept = new List<byte[]>();
                for (int i = 0; i < 40; i++)
                {
                    var part = new byte[50 << 20];
                    Array.Fill(part, (byte)1);
                    kept.Add(part);
                }

                Console.WriteLine("got it all " + kept.Count);
                return 0;
            case "busy":
                long x = 0;
                while (true)
                {
                    x++;
                }

            case "sleep":
                Thread.Sleep(Timeout.Infinite);
                return 0;
            case "loud":
                string line = new('x', 1000);
                for (int i = 0; i < 5000; i++)
                {
                    Console.WriteLine(line);
                }

                return 0;
            default:
                return 2;
        }
    }
}
