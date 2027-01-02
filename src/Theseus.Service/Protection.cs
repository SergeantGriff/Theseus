using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Theseus.Core;
using Theseus.Core.Backups;
using Theseus.Core.Games;
using Theseus.Core.Guarding;
using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Protecting;
using Theseus.Core.Scanning;
using Theseus.Core.Settings;
using Theseus.Core.Storage;
using Theseus.Core.Talk;
using Theseus.Core.Updating;
using Theseus.Core.Windows;

namespace Theseus.Service;

/// <summary>Where Theseus is, and what it may do there. Tests use another place, without touching Windows itself.</summary>
public sealed record Place
{
    /// <summary>The folder with Theseus's programs.</summary>
    public required string Programs { get; init; }

    /// <summary>The folder for Quarantine, records and logs.</summary>
    public required string Data { get; init; }
    public string Channel { get; init; } = Message.Channel;

    /// <summary>It runs as the real Windows service, so it uses the user's rights, locks itself, and looks after the guard.</summary>
    public bool Installed { get; init; }

    /// <summary>The programs the channel listens to, besides Theseus's own. Only for tests.</summary>
    public IReadOnlyList<string> AlsoTrusted { get; init; } = [];

    /// <summary>A pretend mod opener and a pretend internet. Only for tests.</summary>
    public IModReader? Reader { get; init; }
    public HttpMessageHandler? Internet { get; init; }

    /// <summary>Starts the installer of a new version. Only tests change it.</summary>
    public Action<string, string>? RunInstaller { get; init; }

    /// <summary>Whether a program has administrator rights. Only tests change it.</summary>
    public Func<SafeProcessHandle, bool> IsElevated { get; init; } = Core.Windows.Programs.IsElevated;
}

/// <summary>Everything the background service does, put together.</summary>
public sealed class Protection : IDisposable
{
    private static readonly TimeSpan TrayPatience = TimeSpan.FromMinutes(5);

    private readonly Place _place;
    private readonly LogFile _log;
    private readonly MasterKey _key;
    private readonly SettingsStore _settings;
    private readonly UserSession _user = new();
    private readonly SealedTable<RunRecord> _run;
    private readonly RunRecord _last;
    private readonly string _boot;
    private readonly Web _web;
    private readonly ModKeeper _keeper;
    private readonly GameGuard _games;
    private readonly SettingsKeeper _copies;
    private readonly Lock _copying = new();
    private readonly IModReader _reader;
    private readonly Parts _parts;
    private readonly SelfUpdate _update;
    private string _updateTrouble = "";
    private bool _updating, _toldAboutGames;
    private readonly UsageHistory _usage;
    private readonly PcLoad _load = new();
    private readonly Dictionary<int, TimeSpan> _used = [];
    private TimeSpan _usedBefore;
    private bool _busy;
    private readonly FolderWatch _folders;
    private readonly Firewall _firewall;
    private readonly ProgramFiles _files;
    private readonly SelfProtection _self;
    private readonly PipeServer _pipe;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _working;
    private readonly Timer _look;
    private readonly Lock _looking = new();
    private readonly Lock _changing = new();
    private JavaStarts? _java;
    private Timer? _resume;
    private ProgramWait? _tray;
    private DateTime _trayStarted;
    private int _trayTroubles, _looks;
    private bool _ended, _told;

    /// <summary>Asks the program to end: 0 for good, because an update is waiting.</summary>
    public Action? EndForUpdate { get; set; }

    /// <summary>Self-protection was switched on or off, so the service takes or refuses the order to stop.</summary>
    public Action<bool>? LockChanged { get; set; }

    public Protection(Place place)
    {
        _place = place;
        string? folderProblem = place.Installed ? DataFolder.Prepare(place.Data) : null;
        _log = new LogFile(Path.Combine(place.Data, "logs"), "theseus");
        _log.Write($"Theseus {Product.Version} started");
        if (folderProblem is not null)
        {
            _log.Write(folderProblem);
        }

        _key = MasterKey.Open(place.Data);
        _settings = new SettingsStore(place.Data, _key);
        _log.Keep = _settings.Now.KeepLogs;
        foreach (string problem in _settings.Problems)
        {
            _log.Write(problem);
        }

        // How did the last run end? That has to be read before this run is written down.
        _boot = place.Installed ? Boot.Now : "test";
        _run = new SealedTable<RunRecord>(Path.Combine(place.Data, RunRecord.File), _key.For(RunRecord.Key));
        _last = _run.Data;
        _run.Change(new RunRecord { Boot = _boot, Started = DateTime.UtcNow });

        if (place.Installed)
        {
            _user.Owner = _settings.State.Owner;
            UserRights.Token = () => _user.Rights;
        }

        ChooseFolders();
        _web = new Web(place.Internet);
        var reader = _reader = place.Reader ?? new ModOpener(new WindowsBox(), OpenerFiles.In(place.Programs), _log.Write);
        var virusTotal = new VirusTotal(_web, new SealedTable<VirusTotalUse>(Path.Combine(place.Data, "virustotal.txt"), _key.For("virustotal")), () => _settings.Key("VirusTotal"));
        var records = new ModRecords(_web, () => _settings.Key("CurseForge") is { Length: > 0 } key ? key : null);
        GuardSettings Guarding() => _settings.Now.ForGuarding();
        _keeper = new ModKeeper(place.Data, _key, reader, virusTotal, records, Guarding, _log.Write, updates: new UpdateSource(_web, () => _settings.Key("CurseForge")));
        _copies = new SettingsKeeper(Path.Combine(place.Data, "backups"), _key, OwnerOf, _log.Write);
        _keeper.Busy = () => _busy;
        _parts = new Parts(_web, new SealedTable<PartsList>(Path.Combine(place.Data, "parts.txt"), _key.For("parts")));
        _update = new SelfUpdate(_web, Path.Combine(place.Data, "update"), _key.For("update"), _log.Write);
        Safely("looking how the update went", HowTheUpdateWent);
        _usage = new UsageHistory(Path.Combine(place.Data, "usage.txt")) { Keep = _settings.Now.SaveUsage };
        _keeper.NoticeChanged += n => Task.Run(() => _pipe?.Tell(Commands.NoticeEvent, n));
        _games = new GameGuard(_keeper, new WindowsPrograms { CloseWindows = CloseWindows }, Guarding, place.Data, _key, _log.Write, boot: _boot);
        _games.Ended += e => Task.Run(() => GameEnded(e));
        _folders = new FolderWatch(_keeper.LookNow);
        _keeper.Stepped += () => _folders.Watch(_settings.Now.ModsFolders, _settings.Now.DownloadFolders);

        _firewall = new Firewall(ProgramPath(SelfProtection.ServiceFile), new[] { SelfProtection.WindowFile, SelfProtection.GuardFile, "Theseus.Opener.exe", @"opener\Theseus.Node.exe", "Theseus.Setup.exe" }.Select(ProgramPath));
        _files = new ProgramFiles(place.Programs, place.Data, _key, _log.Write);
        _self = new SelfProtection(new SelfProtectionRules
        {
            Folder = place.Programs,
            Files = _files,
            StartWithWindows = () => _settings.Now.StartWithWindows,
            Also =
            [
                ("Settings", _settings.Repair),
                ("Theseus's records", () => _keeper.RepairLists() | _run.Repair() | _copies.Repair())
            ],
            Changed = SomethingChanged,
            Log = _log.Write
        });

        Safely("Firewall for Theseus", KeepFirewall);
        ResumeOrStayPaused();
        Safely("listening for Minecraft", ListenForJava);
        _settings.Changed += SettingsChanged;
        _pipe = new PipeServer(new PipeRules
        {
            Channel = place.Channel,
            Owner = () => _place.Installed ? _user.Owner : "",
            Trusted = [ProgramPath(SelfProtection.WindowFile), ProgramPath("Theseus.Setup.exe"), .. place.AlsoTrusted],
            Own = Environment.ProcessPath!,
            Folder = place.Programs,
            NeedsApproval = NeedsApproval,
            Do = Do,
            Attack = Attacked,
            Log = _log.Write,
            IsElevated = place.IsElevated
        });
        _working = Task.Run(() => _keeper.Run(_stop.Token));
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 20 && !_updating && !_update.CleanUp(); i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), _stop.Token);
            }
        });
        _look = new Timer(_ => Look(), null, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    /// <summary>The user's settings lock the service.</summary>
    public bool Locked => _settings.Now.SelfProtection;

    private string ProgramPath(string file) => Path.Combine(_place.Programs, file);

    // ---- starting

    // The very first time: works for whoever is at the PC, and scans Minecraft's mods folder and Downloads.
    private void ChooseFolders()
    {
        if (!_place.Installed || (_settings.State.FoldersChosen && (!_settings.WasReset || _settings.Now.ModsFolders.Count + _settings.Now.DownloadFolders.Count > 0)))
        {
            return;
        }

        if (_settings.State.Owner.Length == 0)
        {
            string here = UserSession.WhoIsHere();
            if (here.Length == 0)
            {
                return; // nobody has logged in yet
            }

            _settings.State.Owner = _user.Owner = here;
            _settings.SaveState();
        }

        if (_user.Folder(UserSession.AppData) is { } appData && _user.Folder(UserSession.Downloads) is { } downloads)
        {
            _settings.Change(_settings.Now with { ModsFolders = [Path.Combine(appData, ".minecraft", "mods")], DownloadFolders = [downloads] });
            _settings.State.FoldersChosen = true;
            _settings.SaveState();
            _log.Write("scans Minecraft's mods folder and Downloads");
        }
    }

    // What there is to tell about the last run. It waits until the user is logged in, because their mods are checked first.
    private void TellAboutLastRun(IReadOnlyList<string> alsoChanged)
    {
        if (_settings.WasReset)
        {
            _keeper.Tell("settings", NoticeKind.SettingsReset, []);
        }

        if (_place.Installed ? !Boot.IsThis(_last.Boot, _last.Started) : _last.Boot != _boot)
        {
            return; // the PC was restarted, or lost its power
        }

        StopNote? note = null;
        for (int i = 0; i < 12 && note is null; i++)
        {
            note = SealedTable<StopNote>.Peek(Path.Combine(_place.Data, StopNote.File), _key.For(StopNote.Key));
            if (note is not null && (note.Boot != _boot || note.At < _last.Started))
            {
                note = null;
            }

            if (note is null)
            {
                if (_last.Ended.Length > 0)
                {
                    return; // it was meant to end, and the guard has nothing to say about it
                }

                Thread.Sleep(250); // the guard may still be writing
            }
        }

        if (_last.Ended.Length > 0 && note is not { Abandoned: true })
        {
            return;
        }

        IReadOnlyList<string>? changed = null;
        while ((changed = _keeper.WhatChanged()) is null)
        {
            if (_stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)))
            {
                return;
            }
        }

        var facts = new Dictionary<string, string>
        {
            ["Mods"] = changed.Count == 0 ? "no changes" : string.Join(", ", changed.Take(20)),
            ["Off"] = note is null ? "" : Math.Max(1, (int)Math.Round((_run.Data.Started - note.At).TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };
        if (note is not null)
        {
            facts["At"] = note.At.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        }

        if (note is { Crashed: true })
        {
            _keeper.Tell("restarted", NoticeKind.Restarted, facts);
            return;
        }

        facts["By"] = note?.By ?? "";
        facts["StartedBy"] = note?.StartedBy ?? "";
        facts["AlsoChanged"] = string.Join(", ", alsoChanged);
        _keeper.Tell("turned off", NoticeKind.TurnedOff, facts);
    }

    // ---- every 10 seconds

    private void Look()
    {
        if (_place.Installed)
        {
            GuardSignal.Send(GuardSignal.Alive); // before anything that could take a while
        }

        if (!_looking.TryEnter())
        {
            return;
        }

        try
        {
            if (_ended)
            {
                return;
            }

            if (!_told)
            {
                _told = true;
                IReadOnlyList<string> changed = [];
                if (_place.Installed && _settings.Now.SelfProtection)
                {
                    changed = _self.Start(fresh: !_run.WasThere || _last.Ended is "maintenance" or "asked");
                    _log.Write($"Self-protection is on. It holds {_files.Count} files.");
                }

                _ = Task.Run(() => Safely("telling about the last run", () => TellAboutLastRun(changed)));
            }

            _looks++;
            Safely("listening for Minecraft", ListenForJava);
            Safely("Firewall for Theseus", KeepFirewall);
            Safely("the internet", LookAtInternet);
            Safely("the numbers for Performance", MeasureItself);
            Safely("modpacks of other apps", AddPacks);
            if ((_settings.Now.TellTheseusUpdates || _settings.Now.UpdatesItself) && _parts.IsDue && _looks % 30 == 3)
            {
                _ = Task.Run(() => Safely("looking for updates of Theseus", LookAtParts));
            }

            if (_looks > 3 && MayUpdateItself && !_updating && _parts.Next.Length > 0)
            {
                UpdateTheseus(byItself: true);
            }

            if (UserRights.Available && !_toldAboutGames)
            {
                // Theseus starts before anyone logs in, and the settings can only be read with the user's own rights.
                _toldAboutGames = true;
                foreach (var end in _games.EndedBefore)
                {
                    _ = Task.Run(() => GameEnded(end));
                }
            }

            if (UserRights.Available && !_games.Playing)
            {
                Safely("the game's settings", () => _copies.FinishRestore());
            }

            if (_place.Installed)
            {
                Safely("the folders", ChooseFolders);
                Safely("the guard helper", KeepGuard);
                Safely("the tray icon", KeepTray);
            }
        }
        finally
        {
            _looking.Exit();
        }
    }

    // ---- the settings of the games

    private static string GameOf(string modsFolder) => Swapper.GameOf(Path.Combine(modsFolder, "x"));

    // A mod in this game whose ID is the name of a settings file.
    private SettingsOwner? OwnerOf(string game, string word) => _keeper.FindByName(Path.Combine(game, "mods"), word) is not { } mod ? null
        : new SettingsOwner(mod.Record.ModIds[0], mod.Record.Title.Length > 0 ? mod.Record.Title : mod.Record.Name, () => _keeper.LanguageOf(mod.Path, mod.Record.Sha256));

    private void GameEnded(GameEnd end) => Safely("the game's settings", () =>
    {
        string game = GameOf(end.Folder);
        lock (_copying)
        {
            if (!end.Crashed)
            {
                _keeper.CloseNotice("settings:" + game);
                if (_settings.Now.BackUpAutomatically)
                {
                    _copies.Save(game);
                }

                return;
            }

            if (_settings.Now.IfSettingsChanged == IfSettingsChanged.Off || _copies.Last(game) is not { } last || _copies.Changes(last.Id) is not { Count: > 0 } changes)
            {
                return;
            }

            _log.Write($"{changes.Count} settings are different after a crash");
            bool putBack = _settings.Now.IfSettingsChanged == IfSettingsChanged.Automatic && !_games.Playing;
            try
            {
                if (putBack)
                {
                    _copies.Restore(last.Id);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                putBack = false; // then the user hears about it, and decides
                _log.Write("the settings couldn't be put back: " + ex.Message);
            }

            _keeper.Tell("settings:" + game, NoticeKind.SettingsChanged, new Dictionary<string, string>
            {
                ["Game"] = game,
                ["Copy"] = last.Id,
                ["CopyWhen"] = last.When.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                ["Count"] = changes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["Changes"] = string.Join("\n", changes.Take(50).Select(SettingsKeeper.InWords)),
                ["PutBack"] = putBack ? "yes" : ""
            });
        }
    });

    private CopyAnswer About(SettingsCopy copy)
    {
        try
        {
            return new CopyAnswer(copy, _copies.Changes(copy.Id, named: false).Count);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new CopyAnswer(copy, null);
        }
    }

    private List<string> Games => [.. _settings.Now.ModsFolders.Select(GameOf).Distinct(StringComparer.OrdinalIgnoreCase)];

    private void RestoreSettings(string id)
    {
        lock (_copying)
        {
            if (_games.Playing)
            {
                throw new InvalidOperationException("Close Minecraft first.");
            }

            _copies.Restore(id);
            foreach (string game in Games)
            {
                _keeper.CloseNotice("settings:" + game);
            }
        }
    }

    // The newest crash of all the games.
    private string MakeCrashPack()
    {
        string game = Games.MaxBy(CrashPack.LastCrash) ?? throw new InvalidOperationException("Theseus doesn't scan any mods folder yet.");
        var copy = _copies.Last(game);
        IReadOnlyList<ChangedSetting> changes = [];
        try
        {
            changes = copy is null ? [] : _copies.Changes(copy.Id);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log.Write("the crash pack doesn't have the changed settings: " + ex.Message);
        }

        return CrashPack.Make(game, changes, _keeper.NamesIn(Path.Combine(game, "mods")), new CrashPack.Private { Names = [.. _user.Names(), Environment.UserName, Environment.MachineName] }, DateTime.UtcNow);
    }

    // Tried again at the next look, and written down once.
    private void Safely(string what, Action work)
    {
        try
        {
            work();
            _troubles.TryRemove(what, out _);
        }
        catch (Exception ex)
        {
            if (_troubles.GetValueOrDefault(what) != ex.Message)
            {
                _troubles[what] = ex.Message;
                _log.Write($"a problem with {what}: {ex.Message}");
            }
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _troubles = new();

    private void KeepFirewall()
    {
        if (!_settings.Now.Firewall)
        {
            return;
        }

        bool wasOn = _firewall.IsOn;
        if (_firewall.Repair())
        {
            _log.Write("something took a rule of the firewall for Theseus away. They were all put back.");
            SomethingChanged(["Firewall for Theseus"]);
        }
        else if (!wasOn)
        {
            _log.Write("Firewall for Theseus is on");
        }
    }

    private void ListenForJava()
    {
        if (_java is { Works: true })
        {
            return;
        }

        bool again = _java is not null;
        _java?.Dispose();
        _java = null;
        _java = new JavaStarts(_place.Installed ? "Theseus" : "Theseus-" + _place.Channel, id => _games.JavaStarted(id), _log.Write);
        if (again)
        {
            SomethingChanged(["How Theseus sees that Minecraft starts"]);
        }
    }

    // Is another program cutting Theseus off? A site that's down, or a PC without internet, is something else.
    private void LookAtInternet()
    {
        if (_looks % 6 != 1 && !_web.CutOff)
        {
            return;
        }

        string? by = null;
        var redirected = Firewall.RedirectedSites(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts"), Web.Allowed);
        var blocks = _firewall.ForeignBlocks();
        if (blocks.Count > 0)
        {
            by = string.Join(", ", blocks.Select(b => b.Name).Where(n => n.Length > 0).Distinct().Take(3));
        }
        else if (redirected.Count > 0)
        {
            by = "hosts, a Windows file with addresses. It sends " + string.Join(" and ", redirected) + " somewhere else";
        }
        else if (_web.CutOff)
        {
            // Nothing says who it is. Is it still going on?
            _web.Ask(new Uri("https://api.modrinth.com/"), stop: _stop.Token).GetAwaiter().GetResult();
            by = _web.CutOff ? "" : null;
        }

        if (by is null)
        {
            if (_cutOff is not null)
            {
                _log.Write("nothing blocks Theseus from the internet any more");
                _keeper.CloseNotice("internet");
                _cutOff = null;
                _keeper.LookNow();
            }
        }
        else if (_cutOff != by)
        {
            _cutOff = by;
            _keeper.Tell("internet", NoticeKind.InternetCutOff, new Dictionary<string, string> { ["By"] = by });
        }
    }

    // ---- its own updates, and what it uses

    // Never in the middle of a game or a scan.
    private bool MayUpdateItself => _settings.Now.UpdatesItself && !_games.Playing && !_keeper.Working;

    private void HowTheUpdateWent()
    {
        _updateTrouble = _update.HowItWent();
        if (_update.Ended is not { } update)
        {
            return;
        }

        if (_updateTrouble.Length > 0)
        {
            _parts.CameBack(update.To);
            if (update.ByItself)
            {
                TellAboutParts();
            }

            return;
        }

        if (_keeper.Open("parts") is { } old && old.Facts.GetValueOrDefault("Names") == "Theseus")
        {
            _keeper.CloseNotice("parts"); // it still says that there's an update
        }

        if (update.ByItself)
        {
            _keeper.Tell("updated", NoticeKind.TheseusUpdated, new Dictionary<string, string> { ["Version"] = update.To });
        }
    }

    private void LookAtParts()
    {
        if (_parts.Look(_stop.Token).GetAwaiter().GetResult())
        {
            TellAboutParts();
        }
    }

    private void TellAboutParts()
    {
        bool itself = _settings.Now.UpdatesItself;
        if (_settings.Now.TellTheseusUpdates && _parts.News(itself) is { Count: > 0 } news)
        {
            _keeper.Tell("parts", NoticeKind.TheseusUpdates, new Dictionary<string, string> { ["Count"] = news.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Names"] = string.Join(", ", news) });
            _parts.Told(itself);
        }
    }

    // All of Theseus's programs together, with the ones that read mods and ended since.
    private void MeasureItself()
    {
        long memory = 0;
        var seen = new HashSet<int>();
        foreach (string name in new[] { "Theseus", "Theseus.Service", "Theseus.Guard", "Theseus.Opener", "Theseus.Node" })
        {
            foreach (var program in System.Diagnostics.Process.GetProcessesByName(name))
            {
                using (program)
                {
                    try
                    {
                        memory += program.WorkingSet64;
                        if (name is not ("Theseus.Opener" or "Theseus.Node"))
                        {
                            seen.Add(program.Id);
                            var now = program.TotalProcessorTime;
                            _usedBefore += now - _used.GetValueOrDefault(program.Id);
                            _used[program.Id] = now;
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // It ended just now.
                    }
                }
            }
        }

        foreach (int gone in _used.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _used.Remove(gone);
        }

        _usage.Add(_usedBefore + WindowsBox.Used, memory, Environment.ProcessorCount, _keeper.Working ? "a scan" : "");
        _busy = _load.Look() > 0.8 && _settings.Now.AdjustByItself;
    }

    private List<FoundPack> Packs()
    {
        var (user, roaming, local) = (_user.Folder(UserSession.Profile), _user.Folder(UserSession.AppData), _user.Folder(UserSession.LocalAppData));
        var now = _settings.Now;
        return user is null || roaming is null || local is null ? []
            : [.. UserRights.Run(() => OtherApps.Find(user, roaming, local)).Where(p => !now.ModsFolders.Concat(now.IgnoredPacks).Any(f => HeldMods.Same(f, p.Mods)))];
    }

    // "Scan all": a modpack that another app made gets scanned without asking.
    private void AddPacks()
    {
        if (_looks % 30 != 2 || _settings.Now.FindPacks != OtherPacks.ScanAll || Packs() is not { Count: > 0 } packs)
        {
            return;
        }

        lock (_changing)
        {
            _settings.Change(Checked(_settings.Now with { ModsFolders = [.. _settings.Now.ModsFolders, .. packs.Select(p => p.Mods)] }));
        }

        _log.Write($"scans {packs.Count} modpacks of other apps now");
    }

    private string MakeReport()
    {
        var known = new CrashPack.Private { Names = [.. _user.Names(), Environment.UserName, Environment.MachineName], Servers = [.. Games.SelectMany(g => CrashPack.ServersIn(SettingsFiles.Read(g, SettingsFiles.Servers) ?? []))] };
        var mods = _keeper.Installed();
        string text = $"Theseus {Product.Version}\nWindows {Environment.OSVersion.Version}\n\n===== Mods ({mods.Count}) =====\n{string.Join("\n", mods.Select(m => $"{m.Name} {m.Version} ({m.File})"))}\n\n"
            + $"===== What Theseus used =====\n{_usage.AsText()}\n\n===== Theseus's log =====\n{string.Join("\n", _log.Last(600).Where(l => !l.Contains("engines", StringComparison.Ordinal)))}\n";
        return CrashPack.Clean(text, known);
    }

    private string? _cutOff;

    private void KeepGuard()
    {
        if (ServiceControl.ProgramOf(Product.Guard) == 0 && !_ended)
        {
            _log.Write("the guard helper wasn't running. Starting it: " + ServiceControl.Start(Product.Guard));
        }
    }

    // The shield by the clock. If something ends it, it comes back.
    private void KeepTray()
    {
        if (_user.Rights is null)
        {
            _tray?.Dispose();
            _tray = null;
            return;
        }

        if (_tray?.WaitOne(0) == false || _pipe.Connected > 0)
        {
            return; // it's running, or the user opened the window themselves
        }

        var now = DateTime.UtcNow;
        _trayTroubles = now - _trayStarted < TrayPatience ? _trayTroubles : 0;
        if (_trayTroubles >= 10)
        {
            return; // it keeps ending right away, so it isn't started over and over
        }

        bool again = _tray is not null;
        _tray?.Dispose();
        _tray = null;
        if (_user.Start(ProgramPath(SelfProtection.WindowFile), "--tray") is { } program)
        {
            _trayProgram?.Dispose();
            _trayProgram = program;
            _tray = new ProgramWait(program);
            _trayStarted = now;
            _trayTroubles++;
            _log.Write(again ? "the tray icon was gone, so it was started again" : "started the tray icon");
        }
    }

    private SafeProcessHandle? _trayProgram;

    // The service isn't on the user's desktop. So a small program there clicks the X of the game's window for it.
    private bool CloseWindows(int game)
    {
        if (!_place.Installed)
        {
            return WindowsPrograms.AskWindowsToClose(game);
        }

        using var helper = _user.Start(ProgramPath(SelfProtection.WindowFile), "--close-game " + game);
        if (helper is null)
        {
            return false;
        }

        using var ended = new ProgramWait(helper);
        return ended.WaitOne(TimeSpan.FromSeconds(10)) && Programs.ExitCodeOf(helper) == 0;
    }

    private void SomethingChanged(IReadOnlyList<string> names)
    {
        var all = (_keeper.Open("changed")?.Facts.GetValueOrDefault("What")?.Split(", ") ?? []).Union(names);
        _keeper.Tell("changed", NoticeKind.Changed, new Dictionary<string, string> { ["What"] = string.Join(", ", all) });
    }

    private void Attacked(string what, string program)
    {
        _log.Write($"{what}: {program}");
        _keeper.Tell("attack", NoticeKind.Changed, new Dictionary<string, string> { ["What"] = what, ["By"] = Path.GetFileName(program) });
    }

    // ---- the switches

    private void SettingsChanged(AppSettings before, AppSettings now)
    {
        _log.Keep = now.KeepLogs;
        _usage.Keep = now.SaveUsage;
        _log.Write("the settings were changed");
        foreach (string site in now.TrustedSites.Except(before.TrustedSites))
        {
            _settings.State.SiteDates[site] = DateTime.UtcNow;
            _settings.SaveState();
        }

        if (before.Firewall != now.Firewall)
        {
            if (now.Firewall)
            {
                Safely("Firewall for Theseus", KeepFirewall);
            }
            else
            {
                _firewall.Stop();
                _log.Write("Firewall for Theseus is off");
            }
        }

        if (_place.Installed)
        {
            if (before.SelfProtection != now.SelfProtection)
            {
                if (now.SelfProtection)
                {
                    _self.Start(fresh: true);
                }
                else
                {
                    _self.StepAside();
                }

                LockChanged?.Invoke(now.SelfProtection);
                _log.Write("Self-protection is " + (now.SelfProtection ? "on" : "off"));
            }
            else if (before.StartWithWindows != now.StartWithWindows)
            {
                _self.SettingsChanged();
            }
        }

        _keeper.LookNow();
        TellStatus();
    }

    private void ResumeOrStayPaused()
    {
        var state = _settings.State;
        var left = state.PausedUntil - DateTime.UtcNow;
        bool paused = state.PausedInBoot == _boot && (state.PausedUntil is null || left > TimeSpan.Zero);
        _resume?.Dispose();
        _resume = paused && left is { } wait ? new Timer(_ => Resume(), null, wait, Timeout.InfiniteTimeSpan) : null;
        if (!paused && state.PausedInBoot.Length > 0)
        {
            (state.PausedInBoot, state.PausedUntil) = ("", null);
            _settings.SaveState();
        }

        if (_keeper.Paused != paused)
        {
            _keeper.Paused = paused;
            _log.Write(paused ? "protection is paused" : "protection is on again, and scans anything new");
        }
    }

    private void Pause(int? minutes)
    {
        (_settings.State.PausedInBoot, _settings.State.PausedUntil) = (_boot, minutes is { } m ? DateTime.UtcNow.AddMinutes(Math.Clamp(m, 1, 60)) : null);
        _settings.SaveState();
        ResumeOrStayPaused();
        TellStatus();
    }

    private void Resume()
    {
        (_settings.State.PausedInBoot, _settings.State.PausedUntil) = ("", null);
        _settings.SaveState();
        ResumeOrStayPaused();
        TellStatus();
    }

    // ---- what the window asks

    private bool NeedsApproval(string what, JsonElement? data)
    {
        if (what == Commands.Stop)
        {
            return true; // whatever the settings are
        }

        if (!_settings.Now.AskBeforeLowering)
        {
            return false;
        }

        try
        {
            return what switch
            {
                Commands.UseAnyway or Commands.UseForNow or Commands.PlayWith or Commands.Restore or Commands.Pause => true,
                Commands.SetSettings => _settings.Now.Lowers(Message.Unpack<AppSettings>(data) ?? throw new ArgumentException("no settings")),
                _ => false
            };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            return true; // when it can't be read, it's better to ask
        }
    }

    private object? Do(Caller caller, string what, JsonElement? data)
    {
        T Need<T>() where T : class => Message.Unpack<T>(data) ?? throw new ArgumentException("Something is missing in that request.");
        switch (what)
        {
            case Commands.Status:
                return Status();
            case Commands.Settings:
                return _settings.Now;
            case Commands.SetSettings:
                lock (_changing)
                {
                    _settings.Change(Checked(Need<AppSettings>()));
                }

                return _settings.Now;
            case Commands.SetKey:
                var key = Need<KeyChoice>();
                if (key.Site is not ("VirusTotal" or "CurseForge") || key.Key.Length > 500 || key.Key.Any(c => c is < '!' or > '~'))
                {
                    throw new ArgumentException("That doesn't look like a key.");
                }

                _settings.SetKey(key.Site, key.Key);
                _log.Write($"the key for {key.Site} was changed");
                _keeper.KeyChanged();
                return true;
            case Commands.Notices:
                return _keeper.Show((m, _, _) => m.Notices.ToArray());
            case Commands.CloseNotice:
                _keeper.CloseNotice(Need<NoticeChoice>().Key);
                return true;
            case Commands.UseAnyway:
                _keeper.UseAnyway(Need<ModChoice>().Sha256);
                return true;
            case Commands.KeepOut:
                _keeper.KeepOut(Need<ModChoice>().Sha256);
                return true;
            case Commands.QuarantineMod:
                _keeper.QuarantineNow(Need<ModChoice>().Sha256);
                return true;
            case Commands.DeleteMod:
                _keeper.DeleteMod(Need<ModChoice>().Sha256);
                return true;
            case Commands.UseForNow:
                _keeper.UseForNow();
                return true;
            case Commands.Quarantine:
                return _keeper.InQuarantine();
            case Commands.Restore:
                return _keeper.Restore(Need<QuarantineChoice>().Id);
            case Commands.DeleteForGood:
                _keeper.Delete(Need<QuarantineChoice>().Id);
                return true;
            case Commands.PlayWith:
                _keeper.PlayWith(Need<GameChoice>().Folder);
                return true;
            case Commands.PlayWithout:
                _keeper.PlayWithout(Need<GameChoice>().Folder);
                return true;
            case Commands.PlayWithOld:
                _keeper.UseOld(Need<GameChoice>().Folder);
                return true;
            case Commands.Updates:
                return _keeper.ShowUpdates(u => Message.Pack(new UpdatesAnswer(u.Updates, u.Old, u.Checked)));
            case Commands.CheckUpdates:
                _keeper.CheckForUpdates();
                return true;
            case Commands.UpdateMods:
                _keeper.UpdateMods(Need<UpdateChoice>().Paths);
                return true;
            case Commands.SkipUpdate:
                Need<UpdateChoice>().Paths.ForEach(_keeper.SkipUpdate);
                return true;
            case Commands.GoBack:
                _keeper.GoBack(Need<OldChoice>().Id);
                return true;
            case Commands.Backups:
                return Games.SelectMany(_copies.Of).Select(About).ToArray();
            case Commands.BackUpNow:
                return Games.Select(g => _copies.Save(g)).Count(c => c is not null);
            case Commands.RestoreSettings:
                RestoreSettings(Need<CopyChoice>().Id);
                return true;
            case Commands.ChangedSettings:
                return _copies.Changes(Need<CopyChoice>().Id);
            case Commands.CrashPack:
                return MakeCrashPack();
            case Commands.CloseGame:
                _ = _games.CloseNow();
                return true;
            case Commands.Mods:
                return _keeper.Installed();
            case Commands.Mod:
                return _keeper.About(Need<ModChoice>().Sha256);
            case Commands.ScanMod:
                _keeper.ScanAgain(Need<ModChoice>().Sha256);
                return true;
            case Commands.History:
                return _keeper.History();
            case Commands.ScanProgress:
                return _keeper.Scan(Need<ResultsChoice>().All);
            case Commands.ScanTime:
                var (mods, seconds) = _keeper.FullScanTime();
                return new ScanTimeAnswer(mods, seconds);
            case Commands.ScanFolder:
                _keeper.FullScan(Need<GameChoice>().Folder);
                return true;
            case Commands.ScanFiles:
                _keeper.ScanFiles(Need<PathsChoice>().Paths);
                return true;
            case Commands.AskedFiles:
                return _keeper.AskedFiles();
            case Commands.Packs:
                return Packs();
            case Commands.Waiting:
                return _keeper.Waiting(Need<GameChoice>().Folder);
            case Commands.Usage:
                return _usage.Now();
            case Commands.Parts:
                return new PartsAnswer(_parts.Views(), _parts.Checked, _parts.NewTheseus, _updating, _updateTrouble);
            case Commands.UpdateTheseus:
                UpdateTheseus();
                return true;
            case Commands.CheckParts:
                return _parts.Look(_stop.Token).GetAwaiter().GetResult() ? true : throw new InvalidOperationException("GitHub isn't responding. Try again later.");
            case Commands.PartsLater:
                _parts.Wait(Need<DaysChoice>().Days);
                _keeper.CloseNotice("parts");
                return true;
            case Commands.PartsDetails:
                return _parts.Details();
            case Commands.SelfTest:
                return SelfTest.Run(Path.Combine(_place.Data, "work"), _key, _reader, _log.Write, _stop.Token);
            case Commands.Report:
                return MakeReport();
            case Commands.DeleteLogs:
                _log.DeleteAll();
                return true;
            case Commands.Recommended:
                return _settings.Now.WithRecommendedProtection();
            case Commands.FullScan:
                _keeper.FullScan();
                return true;
            case Commands.PauseScan:
                _keeper.FullScanPaused = Need<ScanPause>().On;
                _keeper.LookNow();
                return true;
            case Commands.StopScan:
                _keeper.StopFullScan();
                return true;
            case Commands.Pause:
                Pause(Need<PauseChoice>().Minutes);
                return true;
            case Commands.Resume:
                Resume();
                return true;
            case Commands.Setup:
                OnlyInstaller(caller);
                Use(Need<SetupChoices>());
                return true;
            case Commands.DeleteHeld:
                OnlyInstaller(caller);
                _keeper.DeleteHeld();
                return true;
            case Commands.Stop:
                OnlyInstaller(caller);
                _ = Task.Delay(300).ContinueWith(_ => StopForUpdate(), TaskScheduler.Default); // the answer goes out first
                return true;
            default:
                throw new ArgumentException("Theseus doesn't know that request.");
        }
    }

    private void OnlyInstaller(Caller caller)
    {
        if (!caller.Elevated || !caller.Path.Equals(ProgramPath("Theseus.Setup.exe"), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only the Theseus installer can ask for that.");
        }
    }

    private void Use(SetupChoices chosen)
    {
        foreach (var (site, key) in new[] { ("VirusTotal", chosen.VirusTotalKey), ("CurseForge", chosen.CurseForgeKey) })
        {
            if (key is { Length: > 0 and <= 500 } && key.All(c => c is >= '!' and <= '~'))
            {
                _settings.SetKey(site, key);
                _log.Write($"the installer gave the key for {site}");
            }
        }

        _keeper.KeyChanged();
        lock (_changing)
        {
            _settings.Change(_settings.Now with { StartWithWindows = chosen.StartWithWindows, Hold = chosen.HoldNewMods ? HoldNewMods.UntilAllScansFinish : HoldNewMods.Off });
        }
    }

    // One at a time. The window only hears that it began, because Theseus stops in the middle of it.
    private void UpdateTheseus(bool byItself = false)
    {
        lock (_changing)
        {
            if (_updating)
            {
                return;
            }

            _updating = true;
            _updateTrouble = "";
        }

        _ = Task.Run(async () =>
        {
            try
            {
                string next = await _update.Get(f => System.Diagnostics.FileVersionInfo.GetVersionInfo(f).ProductVersion ?? "", _stop.Token, byItself);
                if (byItself)
                {
                    if (!MayUpdateItself)
                    {
                        // The user started Minecraft or changed their mind during the download. It tries again when it may.
                        _log.Write($"Theseus {next} waits, because now isn't a good time");
                        _update.CleanUp();
                        _updating = false;
                        return;
                    }

                    _parts.Tried();
                }

                _log.Write($"installing Theseus {next}");
                string options = $"/quiet /update /log \"{_update.Log}\"";
                if (_place.RunInstaller is { } run)
                {
                    run(_update.Installer, options);
                    return;
                }

                // It stops this service, so it's on its own from here. When it can't even begin, Theseus is still here.
                using var installer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_update.Installer, options) { UseShellExecute = false, CreateNoWindow = true })!;
                await installer.WaitForExitAsync(_stop.Token);
                throw new InvalidOperationException("The installer couldn't begin, so nothing was changed.");
            }
            catch (OperationCanceledException)
            {
                // Theseus is stopping for the update.
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                _log.Write("the update didn't work: " + ex.Message);
                _updateTrouble = ex is InvalidOperationException ? ex.Message : "The update couldn't be saved on this PC. Nothing was changed.";
                if (byItself)
                {
                    _parts.Tried();
                }

                _update.CleanUp();
                _updating = false;
            }
        });
    }

    // Folders come from the window, so they're checked: a real folder on this PC, and never one of Windows or of Theseus.
    private AppSettings Checked(AppSettings next)
    {
        foreach (string folder in next.ModsFolders.Concat(next.DownloadFolders))
        {
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.TrimEnd('\\').Length < 4
                || new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), _place.Programs, _place.Data }.Any(p => (folder.TrimEnd('\\') + "\\").StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Theseus can't scan " + folder);
            }
        }

        return next with { CloseAt = next.CloseAt is null or 3 or 5 or 7 ? next.CloseAt : 5 };
    }

    private StatusAnswer Status()
    {
        var now = _settings.Now;
        var broken = new List<string>();
        if (now.Firewall && !_firewall.IsOn)
        {
            broken.Add("Firewall for Theseus");
        }

        if (_place.Installed && now.SelfProtection && !_self.IsOn && _told)
        {
            broken.Add("Self-protection");
        }

        if (_java is not { Works: true })
        {
            broken.Add("Block Minecraft during a scan");
        }

        var (virusTotal, modrinth, badKey, scanner) = _keeper.Troubles;
        string Method(bool on, bool trouble) => !on ? "Off" : trouble ? "Not working" : "Working";
        var installed = _keeper.Installed();
        bool hasKey = _settings.Key("VirusTotal").Length > 0;
        var (lastScan, ran) = _keeper.Show((m, _, _) => (m.LastFullScan, m.Notices.Exists(n => n.Kind == NoticeKind.DangerousRan)));
        var (quarantined, held, bad) = _keeper.Show((m, h, q) => (q.All.Select(x => x.Sha256).Distinct().Count(), h.All.Count, m.Notices.Exists(n => n.Kind == NoticeKind.KeyStopped)));
        if (bad)
        {
            broken.Add("VirusTotal");
        }

        return new StatusAnswer
        {
            Version = Product.Version, Paused = _keeper.Paused, PausedUntil = _settings.State.PausedUntil, SelfProtection = now.SelfProtection, Firewall = now.Firewall,
            Broken = broken, Playing = _games.Playing,
            Methods = new Dictionary<string, string> { ["Theseus scanner"] = Method(now.UseTheseusScanner, scanner), ["VirusTotal"] = Method(now.UseVirusTotal, virusTotal || !hasKey), ["Modrinth records"] = Method(now.UseModrinth, modrinth) },
            Installed = installed.Count, LastFullScan = lastScan, NextScan = _keeper.NextScan, Attention = [.. installed.Where(m => (m.Held && !m.KeptOut && m.Rating != ModRating.Scanning) || (m.Rating == ModRating.Dangerous && !m.KeptOut))], DangerousRan = ran,
            Scan = _keeper.Scan(false).Kind, HasVirusTotalKey = hasKey, VirusTotalKeyWorks = !badKey, HasCurseForgeKey = _settings.Key("CurseForge").Length > 0, SiteDates = _settings.State.SiteDates,
            InQuarantine = quarantined, Held = held
        };
    }

    private void TellStatus() => Safely("the status", () => _pipe.Tell(Commands.StatusEvent, Status()));

    // ---- Windows

    /// <summary>The PC woke up.</summary>
    public void Woke()
    {
        _log.Write("the PC woke up");
        _keeper.LookNow();
    }

    /// <summary>Somebody logged in or out.</summary>
    public void SessionChanged()
    {
        _user.Refresh();
        _trayTroubles = 0;
        _log.Write(_user.Rights is null ? "the user isn't logged in" : "the user is logged in");
        _keeper.LookNow();
        _look.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
    }

    private void StopForUpdate()
    {
        _log.Write("stopping for an update or to be uninstalled");
        WriteEnd("maintenance");
        lock (_looking)
        {
            _ended = true;
        }

        _self.StepAside();
        GuardSignal.Send(GuardSignal.Leave);
        EndForUpdate?.Invoke();
    }

    /// <summary>Writes down that this end was meant to happen, so nobody is told about it.</summary>
    public void WriteEnd(string why)
    {
        if (_run.Data.Ended.Length == 0)
        {
            _run.Change(new RunRecord { Boot = _boot, Started = _run.Data.Started, Ended = why, EndedAt = DateTime.UtcNow });
        }
    }

    public void Dispose()
    {
        _ended = true;
        _look.Dispose();
        _resume?.Dispose();
        _pipe.Dispose();
        _java?.Dispose();
        _games.Dispose();
        _stop.Cancel();
        _ = Task.WhenAny(_working, Task.Delay(TimeSpan.FromSeconds(8))).Wait(TimeSpan.FromSeconds(9));
        _folders.Dispose();
        _keeper.Dispose();
        _self.Dispose();
        _files.Dispose();
        _firewall.Dispose();
        _web.Dispose();
        _tray?.Dispose();
        _trayProgram?.Dispose();
        _user.Dispose();
        _log.Write("Theseus ended");
        _log.Dispose();
    }
}
