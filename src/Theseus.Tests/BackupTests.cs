using System.Diagnostics;
using System.Text;
using Theseus.Core.Backups;
using Theseus.Core.Storage;

namespace Theseus.Tests;

/// <summary>Stage 6: the copies of game settings, what changed after a crash, and the crash pack.</summary>
internal static class BackupTests
{
    private const string Options = "version:3955\nfov:0.5\nrenderDistance:24\nkey_key.forward:key.keyboard.w\nlastServer:play.secret-place.net\n";

    public static void Run(string work)
    {
        Saving(work);
        PowerCuts(work);
        Changes(work);
        Hostile();
        Pack(work);
    }

    private static string Game(string work)
    {
        string game = Path.Combine(work, "played-" + Guid.NewGuid().ToString("N")[..8], "game");
        void Put(string name, byte[] data)
        {
            string path = Path.Combine(game, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }

        Put("options.txt", Encoding.UTF8.GetBytes(Options));
        Put("servers.dat", Servers("Our house", "play.secret-place.net:25570"));
        Put("config/sodium-options.json", "{\n  \"quality\": { \"weather\": \"DEFAULT\" },\n  \"odd\": \"\\u00e9 ü\"\r\n}"u8.ToArray());
        Put("config/lamp/deep/lamp.toml", "\uFEFF[light]\r\nbrightness = 5\r\n"u8.ToArray());
        Put("config/strange.bin", [0, 1, 2, 255, 0, 13, 10]);
        Put("config/empty.json", []);
        Put("config/pictures/a.png", [1, 2, 3]);
        Put("shaderpacks/Nice.zip.txt", "WATER=1\n"u8.ToArray());
        Put("shaderpacks/Nice.zip", [80, 75]);
        Put("saves/My world/level.dat", [1, 2, 3, 4]);
        Put("screenshots/2027.png", [1]);
        Directory.CreateDirectory(Path.Combine(game, "mods"));
        return game;
    }

    private static byte[] Servers(string name, string address)
    {
        byte[] Text(string key, string value) => [8, 0, (byte)key.Length, .. Encoding.ASCII.GetBytes(key), 0, (byte)Encoding.UTF8.GetByteCount(value), .. Encoding.UTF8.GetBytes(value)];
        return [10, 0, 0, 9, 0, 7, .. "servers"u8, 10, 0, 0, 0, 1, .. Text("ip", address), .. Text("name", name), 0, 0];
    }

    private static Dictionary<string, string> All(string game) => Directory.GetFiles(game, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(game, f).Replace('\\', '/'), f => Convert.ToHexString(File.ReadAllBytes(f)));

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) => a.Count == b.Count && a.All(x => b.GetValueOrDefault(x.Key) == x.Value);

    private static SettingsKeeper Keeper(string game, PretendClock? clock = null, Func<string, string, SettingsOwner?>? owner = null)
    {
        string data = Path.Combine(Path.GetDirectoryName(game)!, "data");
        Directory.CreateDirectory(data);
        return new SettingsKeeper(Path.Combine(data, "backups"), MasterKey.Open(data), owner ?? ((_, _) => null), _ => { }, clock);
    }

    // What a crash can do: a reset file, a damaged one, one that's gone, and a changed one.
    private static void Break(string game)
    {
        File.WriteAllText(Path.Combine(game, "options.txt"), "version:3955\nfov:0.0\nrenderDistance:12\nlastServer:\n");
        File.WriteAllText(Path.Combine(game, "config", "sodium-options.json"), "{ \"qual");
        File.Delete(Path.Combine(game, "config", "lamp", "deep", "lamp.toml"));
        Directory.Delete(Path.Combine(game, "config", "lamp"), true);
        File.WriteAllBytes(Path.Combine(game, "config", "strange.bin"), [9]);
        File.WriteAllText(Path.Combine(game, "shaderpacks", "Nice.zip.txt"), "WATER=0\n");
        File.Delete(Path.Combine(game, "servers.dat"));
    }

    private static void Saving(string work)
    {
        Checks.Section("Copies of game settings");
        string game = Game(work);
        var keeper = Keeper(game, new PretendClock(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero)));
        var before = All(game);
        var copy = keeper.Save(game)!;
        Checks.That("it saves Minecraft's options, every mod's settings, shader settings and the server list, and no worlds",
            string.Join(" ", SettingsFiles.Of(game)) == "config/empty.json config/lamp/deep/lamp.toml config/sodium-options.json config/strange.bin options.txt servers.dat shaderpacks/Nice.zip.txt", string.Join(" ", SettingsFiles.Of(game)));
        Break(game);
        var broken = All(game);
        keeper.Restore(copy.Id);
        Checks.That("the settings come back exactly, byte for byte", Same(All(game), before), string.Join(", ", All(game).Except(before).Select(x => x.Key)));
        Checks.That("and nothing is different any more", keeper.Changes(copy.Id).Count == 0);
        var undo = keeper.Of(game)[0];
        keeper.Restore(undo.Id);
        var undone = All(game);
        Checks.That("the settings from before the restore were saved first, so it can be undone", undo.BeforeRestore && broken.All(b => undone.GetValueOrDefault(b.Key) == b.Value));
        for (int i = 0; i < 8; i++)
        {
            File.AppendAllText(Path.Combine(game, "options.txt"), $"new{i}:1\n");
            keeper.Save(game);
        }

        Checks.That("it keeps the last 5", keeper.Of(game).Count == SettingsKeeper.Keep && Directory.GetFiles(Path.Combine(Path.GetDirectoryName(game)!, "data", "backups"), "*.zip").Length == SettingsKeeper.Keep);
        var oldest = keeper.Of(game)[^1];
        Checks.That("each one says how many settings are different from now", keeper.Changes(oldest.Id, named: false).Count == 4 && keeper.Changes(keeper.Of(game)[0].Id).Count == 0, keeper.Changes(oldest.Id, named: false).Count.ToString());
        keeper.Restore(oldest.Id);
        Checks.That("the oldest one can be put back while a new one is saved", !File.ReadAllText(Path.Combine(game, "options.txt")).Contains("new4") && keeper.Of(game).Any(c => c.BeforeRestore));
        string other = Game(work);
        keeper.Save(other);
        Checks.That("every game has its own copies", keeper.Of(other).Count == 1 && keeper.Of(game).Count >= SettingsKeeper.Keep);
        string file = Path.Combine(Path.GetDirectoryName(game)!, "data", "backups", keeper.Of(other)[0].Id + ".zip");
        byte[] data = File.ReadAllBytes(file);
        data[data.Length / 2] ^= 1;
        File.WriteAllBytes(file, data);
        var untouched = All(other);
        bool refused = false;
        try
        {
            keeper.Restore(keeper.Of(other)[0].Id);
        }
        catch (InvalidDataException)
        {
            refused = true;
        }

        Checks.That("a damaged copy is never used", refused && Same(All(other), untouched));
    }

    private static void PowerCuts(string work)
    {
        int steps = 0;
        var wrong = new List<string>();
        for (bool died = true; died && steps < 100; steps++)
        {
            string game = Game(work);
            var before = All(game);
            Keeper(game).Save(game);
            Break(game);
            var broken = All(game);
            using (var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(BackupTests).Assembly.Location, "--pretend-restore", game, (steps + 1).ToString()]) { UseShellExecute = false })!)
            {
                child.WaitForExit();
                died = child.ExitCode != 0;
            }

            var again = Keeper(game);
            bool went = again.FinishRestore();
            var now = All(game);
            if (!Same(now, before) && !(Same(now, broken) && !went && steps < 20))
            {
                wrong.Add($"step {steps + 1}: {string.Join(", ", now.Keys)}");
            }
        }

        Checks.That($"all {steps - 1} steps of putting settings back end safely, whichever one the power goes out at", wrong.Count == 0 && steps > 8, string.Join("\n", wrong.Take(3)));
    }

    public static int Inside(string game, string stopAt)
    {
        int left = int.Parse(stopAt);
        var keeper = Keeper(game);
        StopPoint.Reached = _ =>
        {
            if (--left == 0)
            {
                Process.GetCurrentProcess().Kill();
                Thread.Sleep(Timeout.Infinite);
            }
        };
        keeper.Restore(keeper.Of(game)[0].Id);
        return 0;
    }

    // Files made to keep a reader busy. Each of these is 2 MB.
    private static void Hostile()
    {
        Checks.Section("Settings files that try to keep Theseus busy");
        string[] parts = ["{", "[", "{\"a\":", "[[a]]\n", "[a.b.c]\n", "a.b.c.d = {", "- ", "- - ", "a:\n ", "\"", "'''", "\"\"\"", "/*", "a {\n", "S:a <\n", "\\", "#", "a=", ":", ",", "\\u00e9", "1", "-", "  ", "\n", "\r", "x\n", "[a]\nb=1\n", "a=[\n", "}", "]", "a b=\"x\n", "<", ">"];
        var slow = new List<string>();
        foreach (string ending in new[] { ".json", ".json5", ".toml", ".yml", ".cfg", ".properties", ".txt" })
        {
            foreach (string part in parts)
            {
                byte[] data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(part, 2_000_000 / part.Length)));
                var clock = Stopwatch.StartNew();
                SettingsReader.Read("x" + ending, data);
                if (clock.ElapsedMilliseconds > 2500)
                {
                    slow.Add($"{ending} {part.Trim()}: {clock.ElapsedMilliseconds} ms");
                }
            }
        }

        Checks.That("none of them takes long", slow.Count == 0, string.Join("; ", slow));
    }

    private static void Changes(string work)
    {
        Checks.Section("Which settings changed");
        string game = Game(work);
        var keeper = Keeper(game, owner: (_, word) => word switch
        {
            "sodium" => new SettingsOwner("sodium", "Sodium", () => new Dictionary<string, string> { ["sodium.options.weather_quality.name"] = "Weather quality", ["sodium.options.quality.weather"] = "Weather quality" }),
            "lamp" => new SettingsOwner("lamp", "Lamp", () => new Dictionary<string, string>()),
            _ => null
        });
        var copy = keeper.Save(game)!;
        File.WriteAllText(Path.Combine(game, "options.txt"), Options.Replace("24", "12").Replace("3955", "4000").Replace("play.secret-place.net", "other.example.org"));
        File.WriteAllText(Path.Combine(game, "config", "sodium-options.json"), "{ \"odd\": \"é ü\", // the same, written in another way\n \"quality\": { \"weather\": \"FAST\" } }");
        File.WriteAllText(Path.Combine(game, "config", "lamp", "deep", "lamp.toml"), "[light]\nbrightness = 7.0\nmaxGlow = 2");
        File.WriteAllBytes(Path.Combine(game, "servers.dat"), Servers("x", "y"));
        var words = keeper.Changes(copy.Id).Select(SettingsKeeper.InWords).ToList();
        Checks.That("in plain words, with the mod's own names", string.Join("; ", words) == "Brightness, Lamp, 5 to 7; Max glow, Lamp, not set to 2; Weather quality, Sodium, DEFAULT to FAST; Render distance, Minecraft, 24 to 12; Server list, Minecraft", string.Join("; ", words));
        Checks.That("no server address is in there", !words.Exists(w => w.Contains("secret") || w.Contains("example")));
        File.WriteAllText(Path.Combine(game, "options.txt"), "\0\0\0");
        Checks.That("a damaged file counts as one change", keeper.Changes(copy.Id).Count(c => c.File == "options.txt") == 1);
    }

    private static void Pack(string work)
    {
        Checks.Section("The crash pack");
        string game = Game(work);
        Directory.CreateDirectory(Path.Combine(game, "logs"));
        Directory.CreateDirectory(Path.Combine(game, "crash-reports"));
        const string uuid = "0f1e2d3c-4b5a-4978-8a6b-1c2d3e4f5a6b", key = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcDEF123_-x";
        File.WriteAllText(Path.Combine(game, "logs", "latest.log"), $"""
            [12:00:00] [main/INFO]: Loading Minecraft 1.21.1 with Fabric Loader 0.16.9
            [12:00:01] [Render thread/INFO]: Setting user: Blockbuilder77
            [12:00:01] [main/INFO]: args: --username Blockbuilder77 --uuid {uuid.Replace("-", "")} --accessToken {key} --gameDir C:\{"Users"}\Robin Example\AppData\Roaming\.minecraft
            [12:00:02] [Render thread/INFO]: OpenGL: 4.6.0 NVIDIA 566.36, driver version 32.0.15.6636
            [12:00:03] [Render thread/INFO]: Connecting to play.secret-place.net, 25570
            [12:00:04] [Render thread/INFO]: [CHAT] FriendOfMine joined the game
            [12:00:05] [Render thread/INFO]: Disconnected from /203.0.113.77:25565, mail robin.example@example.com, api_key="sk-abcdefghijklmnop1234"
            [12:00:06] [Render thread/INFO]: blockbuilder77 was slain by Zombie at 2001:db8:85a3:0:0:8a2e:370:7334
            [12:00:07] [Render thread/ERROR]: java.lang.NullPointerException: Cannot invoke "Lamp.glow()" because "token" is null
            """);
        File.WriteAllText(Path.Combine(game, "crash-reports", "crash-2027-01-01_12.00.00-client.txt"), $"---- Minecraft Crash Report ----\n// Oh dear\n\nat lamp.Lamp.glow(Lamp.java:42)\nAll players: 1 total; [LocalPlayer['Blockbuilder77'/123, l='ClientLevel']]\nJVM Flags: -Xmx4G -Duser.home=/{"home"}/robin/x\nComputer: ROBINS-PC\nFabric Loader 0.16.9, Forge 47.2.0\nUUID of player Blockbuilder77 is {uuid}\n");
        string pack = CrashPack.Make(game, [new ChangedSetting("options.txt", "renderDistance", "Render distance", "Minecraft", "24", "12")], ["Lamp 1.0 (lamp-1.0.jar)"],
            new CrashPack.Private { Names = ["Robin Example", "Robin", "ROBINS-PC"] }, new DateTime(2027, 1, 1));
        string[] secrets = ["Blockbuilder77", "Robin", "FriendOfMine", "secret-place", "203.0.113", "2001:db8", "example.com", "sk-abc", "eyJ", uuid, uuid.Replace("-", ""), "Our house", "25570,"];
        var left = secrets.Where(s => pack.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        Checks.That("the user's name, logins and server addresses are left out", left.Count == 0, string.Join(", ", left) + "\n" + pack);
        string[] useful = ["at lamp.Lamp.glow(Lamp.java:42)", "NullPointerException", "because \"token\" is null", "Render distance, Minecraft, 24 to 12", "32.0.15.6636", "Fabric Loader 0.16.9", "Lamp 1.0", "-Xmx4G"];
        var missing = useful.Where(s => !pack.Contains(s)).ToList();
        Checks.That("what explains the crash stays", missing.Count == 0, string.Join(", ", missing) + "\n" + pack);
        File.WriteAllText(Path.Combine(game, "logs", "latest.log"), string.Concat(Enumerable.Range(0, 200_000).Select(i => $"[12:00:00] [Render thread/INFO]: line {i} of a very long log\n")) + "the last line");
        var clock = Stopwatch.StartNew();
        string big = CrashPack.Make(game, [], [], new CrashPack.Private { Names = ["Robin"] }, DateTime.UtcNow);
        Checks.That("a huge log is shortened, and that's quick", big.Length < 600_000 && big.Contains("the last line") && big.Contains("left out here") && clock.Elapsed < TimeSpan.FromSeconds(10), $"{big.Length}, {clock.Elapsed}");
    }
}
