using Theseus.Core.Opening;
using Theseus.Tests;

// Theseus.Tests [--program FOLDER] [--node FILE] [--fakes FOLDER] [--mods FOLDER] [--hold FOLDER] [--live]
//   With nothing, only the quick tests. --program is a built Theseus, so its opener and locked box are tested too.
//   --fakes adds the fake bad mods, --mods compares a private folder of real mods with the tested version.
//   --hold holds and releases copies of a private folder of real mods, and never prints their names.
//   --updates downloads the most popular mods on Modrinth with their last versions, and measures the update check and Mod DNA.
//   --live asks the real websites a few questions, without a key.
if (args is ["--inside", var what, var where] && OperatingSystem.IsWindows())
{
    return BoxTests.Inside(what, where);
}

if (args is ["--closed-off", var how] && OperatingSystem.IsWindows())
{
    return WindowsServiceTests.Inside(how);
}

if (args is ["--fake-game", var game] && OperatingSystem.IsWindows())
{
    return WindowsGameTests.BuildInto(game);
}

if (args is ["--portraits", .. var portrayed])
{
    // For comparing with the research scripts: one line of JSON for each mod.
    foreach (string mod in portrayed)
    {
        using var open = File.OpenRead(mod);
        var seen = Theseus.Opener.Look.At(open, "mod.jar").Portrait;
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { mod, own = seen.Own.Select(a => a.ToString()), libraries = seen.Libraries.Select(l => new { l.Name, can = l.Abilities.Select(a => a.ToString()) }), seen.Hosts, shapes = Convert.ToHexStringLower(seen.Shapes) }));
    }

    return 0;
}

if (args is ["--set", var records, .. var changes])
{
    return ServiceTests.Set(records, changes);
}

if (args is ["--pretend-pc", var folder, var job, var stopAt])
{
    return CrashTests.Inside(folder, job, stopAt);
}

if (args is ["--pretend-update", var pc, var which, var at])
{
    return UpdateTests.Inside(pc, which, at);
}

if (args is ["--pretend-restore", var played, var until])
{
    return BackupTests.Inside(played, until);
}

if (args.Contains("--updates"))
{
    await RealUpdates.Run(25, 16);
    return Checks.Failures.Count == 0 ? 0 : 1;
}

string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null;

string root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "Theseus.slnx")))
{
    root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("Run this from inside the project.");
}

string checker = Path.Combine(root, "borrowed", "mod-checker", "minecraft-mod-malware-checker.html");
string oldHost = Path.Combine(root, "reference", "prototype", "host", "host.cjs");
string work = Path.Combine(root, "artifacts", "work-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    InstallerTests.Run();
    JudgeTests.Run(checker);
    string online = Path.Combine(work, "online");
    Directory.CreateDirectory(online);
    await OnlineTests.Run(online);
    if (args.Contains("--live"))
    {
        await OnlineTests.Live(online);
    }

    Directory.Delete(online, true);
    ScannerTests.Rules();
    string holding = Path.Combine(work, "holding");
    Directory.CreateDirectory(holding);
    HoldTests.Run(holding);
    CodeShapeTests.Run();
    LearningTests.Run(holding);
    CrashTests.Run(holding);
    UpdateTests.Run(holding);
    UsageHistoryTests.Run(holding);
    await PageTests.Run(holding);
    await SelfUpdateTests.Run(holding);
    SettingsReaderTests.Run();
    SettingNamesTests.Run();
    BackupTests.Run(holding);
    GameTests.Run(holding);
    await ReviewTests.Run(holding);
    await RealTimeTests.Run(holding);
    await ServiceTests.Run(holding);
    if (OperatingSystem.IsWindows())
    {
        await WindowsServiceTests.Run(holding, Option("--program") is { } built ? OpenerFiles.In(built).Node : null);
    }

    if (Option("--hold") is { } real)
    {
        RealTimeTests.RealMods(holding, real);
    }

    Directory.Delete(holding, true);

    if (Option("--program") is { } program)
    {
        var files = OpenerFiles.In(program);
        if (!OperatingSystem.IsWindows())
        {
            // Away from Windows the opener is started through dotnet, without the locked box.
            files = files with { Opener = Environment.ProcessPath!, OpenerStart = [Path.Combine(program, "Theseus.Opener.dll")], Checker = checker, Node = Option("--node")! };
        }

        IBox box = OperatingSystem.IsWindows() ? new WindowsBox() : new PlainBox();
        if (OperatingSystem.IsWindows())
        {
            BoxTests.Run(work, files);
        }

        if (args.Contains("--live"))
        {
            string live = Path.Combine(work, "live");
            Directory.CreateDirectory(live);
            await UpdateTests.Live(live, new ModOpener(box, files, _ => { }));
            Directory.Delete(live, true);
        }

        if (Option("--fakes") is { } fakes)
        {
            await ScannerTests.Fakes(fakes, box, files, oldHost, work);
            await RealTimeTests.Fakes(work, fakes, new ModOpener(box, files, _ => { }));
        }

        if (Option("--mods") is { } mods)
        {
            Checks.Section("Real mods, next to the tested version");
            await ScannerTests.Compare([.. Directory.GetFiles(mods, "*.jar").Order(StringComparer.Ordinal)], ScannerTests.Scanner(box, files, work, 200, out _), box, files, oldHost, showNames: false);
        }
    }
}
finally
{
    Directory.Delete(work, true);
}

Console.WriteLine($"\n{Checks.Passed} passed, {Checks.Failures.Count} failed");
if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is not null)
{
    foreach (string failure in Checks.Failures)
    {
        Console.WriteLine($"::error title=Test failed::{failure.ReplaceLineEndings(" ")}");
    }

    Console.WriteLine($"::notice title=Tests::{Checks.Passed} of {Checks.Passed + Checks.Failures.Count} passed");
}

return Checks.Failures.Count == 0 ? 0 : 1;
