using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Updating;
using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

/// <summary>
/// Watches over the mods folders and Downloads: finds new mods, holds them, has them scanned, and lets them back in or locks
/// them up. Nothing in here ever opens a mod. Based on the tested prototype's engine.
/// </summary>
/// <remarks>
/// It works in small steps. A step never waits: reading a mod and asking a website happen beside it, each on a copy of the
/// mod's record, and the result is written down when it's there.
/// </remarks>
public sealed partial class ModKeeper : IDisposable
{
    /// <summary>A new file has to stay the same this long before it counts as finished.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    /// <summary>The quick look for anything that was missed.</summary>
    public static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(5);

    /// <summary>How long VirusTotal has to be silent before the user is asked.</summary>
    public static readonly TimeSpan DownNotice = TimeSpan.FromHours(1);

    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(250), FirstRetry = TimeSpan.FromSeconds(30), LongestRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TooLate = TimeSpan.FromDays(14);

    /// <summary>In place of a fingerprint that a link can't have.</summary>
    private const string Link = "link";

    private readonly Lock _gate = new();
    private readonly SealedTable<Memory> _memory;
    private readonly List<(string Path, string Sha256)> _filesAtStart;
    private readonly List<string> _foldersAtStart;
    private readonly HeldMods _held;
    private readonly Quarantine _quarantine;
    private readonly IModReader _reader;
    private readonly VirusTotal _virusTotal;
    private readonly ModRecords _records;
    private readonly Func<GuardSettings> _settings;
    private readonly Action<string> _log;
    private readonly TimeProvider _clock;
    private readonly string _work;
    private readonly FileStream _onlyOne;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);

    private readonly Dictionary<string, (long Size, long Changed, DateTime Since)> _settling = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Until, TimeSpan Wait)> _later = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unfinished = new(StringComparer.OrdinalIgnoreCase);
    private bool _lookNow = true, _looked, _changed, _disposed, _recovered;

    // Files may have come in, and Minecraft may have run with them, while Theseus was off or paused.
    private bool _wasAway = true;

    // New mods that another program keeps to itself, so nobody can say what's in them.
    private readonly HashSet<string> _cannotOpen = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastLook;

    public ModKeeper(string dataFolder, MasterKey key, IModReader reader, VirusTotal virusTotal, ModRecords records, Func<GuardSettings> settings,
        Action<string> log, TimeProvider? clock = null, UpdateSource? updates = null)
    {
        _reader = reader;
        _virusTotal = virusTotal;
        _records = records;
        _settings = settings;
        _log = log;
        _clock = clock ?? TimeProvider.System;
        _work = Path.Combine(dataFolder, "work");
        _onlyOne = OnlyOne(dataFolder);
        _memory = new SealedTable<Memory>(Path.Combine(dataFolder, "memory.txt"), key.For("memory"));
        var held = new SealedTable<HeldList>(Path.Combine(dataFolder, "held.txt"), key.For("held"));
        foreach (string? problem in new[] { key.Problem, _memory.Problem, held.Problem })
        {
            if (problem is not null)
            {
                log(problem);
            }
        }

        _dna = new SealedTable<DnaList>(Path.Combine(dataFolder, "dna.txt"), key.For("dna"));
        _shapes = Path.Combine(dataFolder, "shapes");
        _shapesKey = key.For("shapes");
        Directory.CreateDirectory(_shapes);
        foreach (string shape in Directory.GetFiles(_shapes).Where(f => !_memory.Data.Mods.ContainsKey(Path.GetFileName(f))))
        {
            File.Delete(shape);
        }

        _onTrial = [.. _memory.Data.Trial.Keys];
        _held = new HeldMods(held, log);
        _filesAtStart = EveryFile();
        _foldersAtStart = [.. _memory.Data.KnownFolders];
        _quarantine = new Quarantine(Path.Combine(dataFolder, "quarantine"), key, log);
        _source = updates;
        _staged = Path.Combine(dataFolder, "updates");
        string old = Path.Combine(dataFolder, "old");
        Directory.CreateDirectory(old);
        _updates = new SealedTable<UpdateList>(Path.Combine(dataFolder, "updates.txt"), key.For("updates"));
        if (_updates.Problem is { } trouble)
        {
            log(trouble);
        }

        _history = new SealedTable<HistoryList>(Path.Combine(dataFolder, "history.txt"), key.For("history"));
        _swapper = new Swapper(_updates, old, log);
        StartUpdates();
        EmptyWorkFolder();
        Recover();
    }

    // Two copies of Theseus would work against each other.
    private static FileStream OnlyOne(string dataFolder)
    {
        try
        {
            Directory.CreateDirectory(dataFolder);
            return new FileStream(Path.Combine(dataFolder, "running"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("Theseus is already running", ex);
        }
    }

    /// <summary>A notice is new or changed. Called while Theseus is busy, so hand it on and return right away.</summary>
    public event Action<Notice>? NoticeChanged;

    /// <summary>After every step. The game guard uses it to see whether a running mod turned out to be dangerous.</summary>
    public event Action? Stepped;

    /// <summary>True while Minecraft is running, so the weekly scan waits.</summary>
    public Func<bool> Playing { get; set; } = () => false;

    private Dictionary<string, KnownMod> Mods => _memory.Data.Mods;
    private Dictionary<string, SeenFile> Files => _memory.Data.Files;
    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    /// <summary>Runs until it's stopped.</summary>
    public async Task Run(CancellationToken stop)
    {
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, _stop.Token);
        while (!both.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                wait = Step();
            }
            catch (Exception ex)
            {
                _log("a step failed, and is tried again: " + ex);
                wait = SettleTime * 5;
            }

            try
            {
                await _wake.WaitAsync(wait, both.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await Jobs().ConfigureAwait(false);
    }

    /// <summary>Something changed in a folder, or the PC woke up.</summary>
    public void LookNow()
    {
        lock (_gate)
        {
            _lookNow = true;
        }

        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // It's awake already, or it's over.
        }
    }

    /// <summary>
    /// Theseus was off for a moment. Reads every mod again and returns the names of the ones that came, went or changed while it
    /// was off. Null when the user isn't logged in.
    /// </summary>
    public IReadOnlyList<string>? WhatChanged()
    {
        lock (_gate)
        {
            if (!UserRights.Available)
            {
                return null;
            }

            Recover();
            var settings = _settings();
            foreach (string folder in settings.ModsFolders)
            {
                Look(settings, folder, readAll: true);
            }

            // Theseus itself may already have held or released some of them since it started. Those have the same content.
            var known = settings.ModsFolders.Where(f => _foldersAtStart.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
            var before = InFolders(_filesAtStart, known);
            var now = InFolders(EveryFile(), known);
            Act(settings);
            SaveIfChanged();
            return [.. before.Keys.Union(now.Keys, StringComparer.OrdinalIgnoreCase).Where(n => !(before.GetValueOrDefault(n) ?? []).SetEquals(now.GetValueOrDefault(n) ?? [])).Select(n => Path.GetFileName(n)).Order(StringComparer.OrdinalIgnoreCase)];
        }
    }

    // The content under each name, whether it's held or not.
    private static Dictionary<string, HashSet<string>> InFolders(List<(string Path, string Sha256)> files, List<string> folders) => files.Where(f => folders.Exists(m => IsIn(f.Path, m)))
        .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(f => f.Sha256).ToHashSet(), StringComparer.OrdinalIgnoreCase);

    private List<(string Path, string Sha256)> EveryFile() =>
        [.. Files.Where(f => f.Value.Sha256.Length > 0).Select(f => (_held.Of(f.Key)?.Original ?? f.Key, f.Value.Sha256)), .. _held.All.Select(h => (h.Original, h.Sha256))];

    /// <summary>Puts Theseus's saved lists back when something else changed them. True when that was needed.</summary>
    public bool RepairLists()
    {
        lock (_gate)
        {
            return _memory.Repair() | _held.Repair() | _quarantine.Repair() | _dna.Repair() | _updates.Repair() | _history.Repair();
        }
    }

    /// <summary>Protection is paused: nothing is looked at, held or taken until it's switched on again.</summary>
    public bool Paused
    {
        get;
        set
        {
            lock (_gate)
            {
                _wasAway |= field && !value;
                field = value;
                _lookNow = true;
            }

            Wake();
        }
    }

    /// <summary>Does everything that can be done right now, and says how long nothing else is needed.</summary>
    public TimeSpan Step()
    {
        TimeSpan next;
        try
        {
            next = StepNow();
        }
        catch (NobodyLoggedInException)
        {
            return FirstRetry; // nothing to do for them until they're back
        }

        Stepped?.Invoke();
        return next;
    }

    private TimeSpan StepNow()
    {
        lock (_gate)
        {
            if (!UserRights.Available)
            {
                throw new NobodyLoggedInException();
            }

            Recover();
            if (Paused)
            {
                return LookEvery;
            }

            var settings = _settings();
            StartTrial(settings);
            if ((_lookNow && (Now - _lastLook).Duration() >= ShortWait) || (Now - _lastLook).Duration() >= NextLook())
            {
                Look(settings);
            }

            Act(settings);
            KeepUpdated(settings);
            FollowScan(settings);
            StartJobs(settings); // after a new mod is held, so nothing reads it while it's being renamed
            SaveIfChanged();
            return NextStep(settings);
        }
    }

    // Files that are still coming in, and folders that went away, get another look sooner.
    private TimeSpan NextLook() => _unfinished.Count > 0 ? SettleTime : _missing.Count > 0 ? FirstRetry : LookEvery;

    private TimeSpan NextStep(GuardSettings settings)
    {
        var next = _lastLook + (_lookNow ? ShortWait : NextLook()) - Now;
        if (JobsWaitUntil(settings) is { } job && job - Now < next)
        {
            next = job - Now;
        }

        foreach (var (until, _) in _later.Values.Where(l => l.Until > Now))
        {
            next = until - Now < next ? until - Now : next;
        }

        return next < ShortWait ? ShortWait : next;
    }

    // ---- looking for files

    private readonly record struct Place(string Path, bool InMods, KnownMod Mod, HeldMod? Held)
    {
        /// <summary>The name it has when it isn't held.</summary>
        public string Original => Held?.Original ?? Path;
    }

    private void Look(GuardSettings settings, string? onlyFolder = null, bool readAll = false)
    {
        if (onlyFolder is null)
        {
            _lookNow = false;
            _lastLook = Now;
            _unfinished.Clear();
        }
        else
        {
            _unfinished.RemoveWhere(f => IsIn(f, onlyFolder));
        }

        foreach (var (folder, inMods) in settings.ModsFolders.Select(f => (f, true)).Concat(settings.DownloadFolders.Select(f => (f, false))))
        {
            if (onlyFolder is not null && !HeldMods.Same(folder, onlyFolder))
            {
                continue;
            }

            List<FileInfo> files;
            try
            {
                files = UserRights.Run(() => (inMods ? FilesInMods(new DirectoryInfo(folder), 0) : FilesInDownloads(folder)).ToList());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (_missing.Add(folder))
                {
                    _log("a scanned folder isn't there: " + ex.Message);
                }

                continue;
            }

            if (_missing.Remove(folder))
            {
                _log("a scanned folder is back");
            }

            bool first = inMods && !_memory.Data.KnownFolders.Contains(folder, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                UserRights.Run(() => LookAt(file, inMods, first, readAll, onlyFolder is not null));
            }

            var there = files.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string gone in Files.Keys.Where(f => IsIn(f, folder) && !there.Contains(f)).ToList())
            {
                Files.Remove(gone);
                _changed = true;
            }

            if (first)
            {
                _memory.Data.KnownFolders.Add(folder);
                _changed = true;
                _log($"first look at a mods folder: {files.Count} mods were there already");
            }
        }

        _looked = true;
        if (onlyFolder is null)
        {
            _wasAway &= _unfinished.Count > 0;

            // The user took a folder off the list, so nothing in it is Theseus's business any more.
            foreach (string outside in Files.Keys.Where(f => !settings.ModsFolders.Concat(settings.DownloadFolders).Any(x => IsIn(f, x))).ToList())
            {
                Files.Remove(outside);
                _changed = true;
            }

            _cannotOpen.RemoveWhere(f => !ModFile.Exists(f) && ModFile.HasFolder(f));
            _changed |= _memory.Data.PlayAnyway.RemoveAll(f => !ModFile.Exists(f) && ModFile.HasFolder(f)) > 0;
        }

        foreach (string gone in _settling.Keys.Where(f => !_unfinished.Contains(f)).ToList())
        {
            _settling.Remove(gone);
        }
    }

    // Some loaders also load mods from folders inside the mods folder. Hidden ones, and the one where Forge unpacks mods, are
    // written by the game itself while it runs.
    private static IEnumerable<FileInfo> FilesInMods(DirectoryInfo folder, int depth)
    {
        foreach (var file in folder.EnumerateFiles())
        {
            if (file.Extension.Equals(".jar", StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        if (depth < 4)
        {
            foreach (var inside in folder.EnumerateDirectories().Where(d => !d.Name.StartsWith('.') && !d.Name.Equals("memory_repo", StringComparison.OrdinalIgnoreCase) && d.LinkTarget is null))
            {
                foreach (var file in FilesInMods(inside, depth + 1))
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<FileInfo> FilesInDownloads(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".jar" or ".mrpack" or ".zip");

    private void LookAt(FileInfo file, bool inMods, bool first, bool readAll, bool hurry)
    {
        string path = file.FullName;
        try
        {
            long size = file.Length, changed = file.LastWriteTimeUtc.Ticks;
            bool known = Files.TryGetValue(path, out var before) && before.Size == size && before.Changed == changed;
            if (known && inMods && _wasAway && Mods.TryGetValue(before!.Sha256, out var old) && old is { Ran: null } && PlayedSince(file, old.Added) is { } played)
            {
                old.Ran = played; // the user played with it while Theseus wasn't there
                _changed = true;
            }

            if (known && !(readAll && before!.Sha256.Length > 0))
            {
                return;
            }

            if (!known)
            {
                file.Refresh(); // the folder's own list can be a little behind while a file is being written
                (size, changed) = (file.Length, file.LastWriteTimeUtc.Ticks);
            }

            if (file.LinkTarget is null ? size == 0 : !inMods)
            {
                Files.Remove(path);
                return; // nothing is in it yet, or it's a link in Downloads, where nothing loads it
            }

            if (!known && !first && !hurry && !Settled(path, size, changed))
            {
                return;
            }

            string sha256 = !inMods && file.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !NamesAPack(path) ? "" : ModFile.Sha256Of(path);
            _later.Remove(path);
            _cannotOpen.Remove(path);
            _changed |= _memory.Data.PlayAnyway.RemoveAll(f => HeldMods.Same(f, path)) > 0;
            if (known && before!.Sha256 == sha256)
            {
                return;
            }

            if (known)
            {
                _log($"{file.Name} was changed without changing its size or date");
            }

            Files[path] = new SeenFile(sha256, size, changed);
            _changed = true;
            if (sha256.Length > 0)
            {
                Know(sha256, file, inMods, first);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Files.Remove(path); // it left again
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It's still being written, or something else has it. It's tried again, less often each time.
            bool isNew = !Files.TryGetValue(path, out var seen) || seen.Size != file.Length || seen.Changed != file.LastWriteTimeUtc.Ticks;
            if (isNew)
            {
                Files.Remove(path);
                _changed = true;
            }

            _unfinished.Add(path);
            if (Later(path) is { } wait && wait > TimeSpan.FromSeconds(10))
            {
                _unfinished.Remove(path);
                if (isNew && inMods && ex is not NobodyLoggedInException)
                {
                    _cannotOpen.Add(path); // Java might still be able to open it, so Minecraft doesn't start with it unasked
                }

                _log($"can't read {file.Name} yet: {ex.Message}");
            }
        }
    }

    private bool Settled(string path, long size, long changed)
    {
        if (MustWait(path))
        {
            return false;
        }

        if (!_settling.TryGetValue(path, out var was) || was.Size != size || was.Changed != changed)
        {
            _settling[path] = (size, changed, Now);
        }
        else if ((Now - was.Since).Duration() >= SettleTime)
        {
            _settling.Remove(path);
            return true;
        }

        _unfinished.Add(path);
        return false;
    }

    private void Know(string sha256, FileInfo file, bool inMods, bool first)
    {
        bool link = inMods && file.LinkTarget is not null;
        if (!Mods.TryGetValue(sha256, out var mod))
        {
            Mods[sha256] = mod = new KnownMod { Record = new ScanRecord { Sha256 = sha256, Name = file.Name, Size = file.Length }, WasHereBefore = first, Added = first ? file.CreationTimeUtc < file.LastWriteTimeUtc && file.CreationTimeUtc.Year > 2000 ? file.CreationTimeUtc : file.LastWriteTimeUtc : Now };
            if (link)
            {
                // Following it could lead anywhere, so it counts as a file that can't be read.
                mod.Record.Read = ReadState.CannotRead;
                mod.Record.ReadProblem = "it's a link to a file somewhere else";
                mod.Record.VirusTotal = mod.Record.Modrinth = Answer.NeverSeen;
                mod.Record.Sha512 = Link;
            }

            _log($"{(first ? "known" : "new")} file: {file.Name}");
        }

        if (inMods)
        {
            mod.IsMod = true;
            if (mod.Ran is null && (first || _wasAway))
            {
                mod.Ran = PlayedSince(file);
            }
        }

        if (mod.Record.SiteName.Length == 0 && !link)
        {
            mod.Record.SiteName = DownloadNote.SiteOf(file.FullName);
        }
    }

    // For what happened while Theseus wasn't there to see it: Minecraft rewrites this log every time it starts.
    private static DateTime? PlayedSince(FileInfo mod, DateTime? since = null)
    {
        for (var folder = mod.Directory; folder is not null; folder = folder.Parent)
        {
            if (folder.Name.Equals("mods", StringComparison.OrdinalIgnoreCase) && folder.Parent is { } game)
            {
                var log = new FileInfo(Path.Combine(game.FullName, "logs", "latest.log"));
                return log.Exists && log.LastWriteTimeUtc > mod.CreationTimeUtc && !(log.LastWriteTimeUtc <= since) ? log.LastWriteTimeUtc : null;
            }
        }

        return null;
    }

    // The names of everything in a .zip are at its end. A CurseForge pack has one called manifest.json. This only looks for
    // those letters, so not every big .zip in Downloads gets copied just to be ignored.
    private static bool NamesAPack(string path)
    {
        const int most = 16 << 20;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        file.Seek(-Math.Min(file.Length, most), SeekOrigin.End);
        var end = new byte[Math.Min(file.Length, most)];
        file.ReadExactly(end);
        return end.AsSpan().IndexOf("manifest.json"u8) >= 0;
    }

    private static bool IsIn(string path, string folder) =>
        path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private TimeSpan Later(string path)
    {
        var wait = _later.TryGetValue(path, out var was) ? was.Wait * 2 : SettleTime;
        wait = wait > LongestRetry ? LongestRetry : wait;
        _later[path] = (Now + wait, wait);
        return wait;
    }

    // If the PC's clock was set back, a wait that looks far too long is over.
    private bool MustWait(string path) => _later.TryGetValue(path, out var later) && Now < later.Until && later.Until - Now <= LongestRetry;

    /// <summary>Every copy of every mod that's here, held ones first.</summary>
    private List<Place> Places(GuardSettings settings)
    {
        var places = new List<Place>();
        foreach (var held in _held.All)
        {
            if (Mods.TryGetValue(held.Sha256, out var mod))
            {
                places.Add(new Place(held.HeldAs, true, mod, held));
            }
        }

        foreach (var (path, seen) in Files)
        {
            if (seen.Sha256.Length > 0 && Mods.TryGetValue(seen.Sha256, out var mod) && mod.IsMod != false)
            {
                places.Add(new Place(path, settings.ModsFolders.Any(f => IsIn(path, f)), mod, null));
            }
        }

        return places;
    }

    // ---- doing something about it

    private void Act(GuardSettings settings)
    {
        PickUpHeld();
        EndTrials();
        foreach (var place in Places(settings))
        {
            if (MustWait(place.Path) || place.Mod.IsMod != true)
            {
                continue;
            }

            try
            {
                if (ActOn(place, settings))
                {
                    _later.Remove(place.Path);
                }
                else
                {
                    Later(place.Path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Later(place.Path);
                _log($"will try {place.Mod.Record.Name} again: {ex.Message}");
            }
        }

        foreach (var mod in Places(settings).Where(p => p.Mod.IsMod == true).GroupBy(p => p.Mod))
        {
            Judged(mod.Key, [.. mod], settings);
        }

        FinishQuarantine();
        TellAboutQuarantine();
        TellAboutVirusTotal(settings);
        FinishStopped(settings);
        foreach (string old in _later.Where(l => Now - l.Value.Until > LongestRetry).Select(l => l.Key).ToList())
        {
            _later.Remove(old);
        }

        if (!_memory.Data.FirstScanDone && _looked && (_memory.Data.KnownFolders.Count > 0 || settings.ModsFolders.Count == 0) && !Mods.Values.Any(m => m.WasHereBefore && IsWaiting(m, settings) && HasPlace(m)))
        {
            _memory.Data.FirstScanDone = true;
            _changed = true;
            _log("the first scan is done");
        }
    }

    private Decision Decide(KnownMod mod, GuardSettings settings)
    {
        var record = mod.Record;
        if (record.SiteName.Length > 0)
        {
            record.Site = Sites.Look(record.SiteName, settings.Scan.TrustedSites, out string imitated, settings.Scan.RemovedSites); // the user may have trusted it since
            record.ImitatedSite = imitated;
        }

        return Judge.Decide(record, settings.Scan, _onTrial);
    }

    private bool IsWaiting(KnownMod mod, GuardSettings settings) => Decide(mod, settings).Outcome == Outcome.Waiting;

    private bool HasPlace(KnownMod mod) => IsKeptForUpdates(mod.Record.Sha256) || _asked.Exists(a => a.Sha256 == mod.Record.Sha256) || _held.All.Any(h => h.Sha256 == mod.Record.Sha256) || Files.Values.Any(f => f.Sha256 == mod.Record.Sha256);

    // Held mods whose record got lost in a power cut, and held files that something else took away.
    private void PickUpHeld()
    {
        foreach (var held in _held.All.ToList())
        {
            if (!ModFile.Exists(held.HeldAs))
            {
                if (ModFile.HasFolder(held.HeldAs))
                {
                    _log($"the held copy of {Path.GetFileName(held.Original)} was removed by something else");
                    _held.Forget(held);
                    if (Mods.TryGetValue(held.Sha256, out var gone))
                    {
                        gone.Told = ""; // if it comes back, the user hears about it again
                    }
                }
            }
            else if (!Mods.ContainsKey(held.Sha256))
            {
                Mods[held.Sha256] = new KnownMod { IsMod = true, Record = new ScanRecord { Sha256 = held.Sha256, Name = Path.GetFileName(held.Original), SiteName = DownloadNote.SiteOf(held.HeldAs) } };
                _changed = true;
                _log($"picked up {Path.GetFileName(held.Original)}, which is still held");
            }
        }
    }

    // False when it isn't finished and has to be tried again later.
    private bool ActOn(Place place, GuardSettings settings)
    {
        var decision = Decide(place.Mod, settings);
        string sha256 = place.Mod.Record.Sha256;
        if (decision.Outcome == Outcome.Quarantine)
        {
            if (settings.WhenDangerous == WhenDangerous.Automatic)
            {
                return Secure(place, decision);
            }

            if (settings.WhenDangerous == WhenDangerous.AskMeFirst && place is { InMods: true, Held: null })
            {
                HoldAt(place);
            }

            return true;
        }

        if (!place.InMods)
        {
            return true; // Minecraft can't load anything from Downloads, so nothing gets renamed there
        }

        if (place.Held is { } held)
        {
            if (!held.KeptOut && !MustHold(place.Mod, decision, settings, isHeld: true) && !_held.WaitsForNewer(held) && _held.Release(held) == ReleaseResult.Back)
            {
                Remember(held.Original, sha256);
            }
        }
        else if (_held.All.FirstOrDefault(h => h.Sha256 == sha256 && HeldMods.Same(h.Original, place.Path)) is { } first)
        {
            if (_held.RemoveExtraCopy(first, place.Path))
            {
                Files.Remove(place.Path);
                _changed = true;
            }
        }
        else if (MustHold(place.Mod, decision, settings, isHeld: false))
        {
            HoldAt(place);
        }

        return true;
    }

    private void HoldAt(Place place)
    {
        _lookNow |= _held.Hold(place.Path, place.Mod.Record.Sha256, Now) is null;
        Files.Remove(place.Path); // held now, or not the file it was and looked at again
        _changed = true;
    }

    private static bool MustHold(KnownMod mod, Decision decision, GuardSettings settings, bool isHeld)
    {
        if (mod.WasHereBefore || mod.Accepted)
        {
            return false;
        }

        if (decision.Outcome == Outcome.Waiting && mod.PlayWithout)
        {
            return true; // whatever the setting is, because the user chose to play without it
        }

        if (settings.Hold == HoldNewMods.Off)
        {
            return isHeld && decision.Outcome == Outcome.Hold; // the user was already asked about this one
        }

        return decision.Outcome == Outcome.Hold || (!mod.LetIn && StillScanning(decision, settings));
    }

    // "Until scanned" doesn't wait for VirusTotal.
    private static bool StillScanning(Decision decision, GuardSettings settings) =>
        decision.Outcome == Outcome.Waiting && (settings.Hold != HoldNewMods.UntilScanned || decision.WaitingFor.Any(m => m != ScanMethod.VirusTotal));

    private void Remember(string path, string sha256)
    {
        if (UserRights.Run(() => new FileInfo(path) is { Exists: true } file ? new SeenFile(sha256, file.Length, file.LastWriteTimeUtc.Ticks) : null) is { } seen)
        {
            Files[path] = seen;
            _changed = true;
        }
    }

    private bool Secure(Place place, Decision decision)
    {
        var mod = place.Mod;
        mod.Scanned ??= Now;
        QuarantinedMod? taken;
        try
        {
            taken = _quarantine.Take(place.Path, place.Original, mod.Record, decision.Flags.FirstOrDefault()?.Text ?? "", mod.Ran is not null, Now);
        }
        catch (Exception ex) when (place is { InMods: true, Held: null } && ex is IOException or UnauthorizedAccessException)
        {
            // It can't be locked up right now, maybe because the disk is full. It can still be kept from loading.
            _log($"couldn't lock up {mod.Record.Name}: {ex.Message}");
            if (ex is not FileInUseException)
            {
                HoldAt(place);
            }

            throw;
        }

        if (taken is { Stage: QuarantineStage.Proved })
        {
            return false; // still in use
        }

        if (taken is not null)
        {
            Write(mod, HistoryColor.Red, decision.Outcome == Outcome.Quarantine ? "Dangerous. Moved to Quarantine." : "You moved it to Quarantine.");
            Learn(mod);
        }

        // Gone, or not the file that was scanned any more. Then it's looked at again.
        if (place.Held is { } held)
        {
            _held.Forget(held);
        }
        else
        {
            Files.Remove(place.Path);
            _changed = true;
        }

        return true;
    }

    // The mod got a result: remember that it passed, and tell the user what there is to tell.
    private void Judged(KnownMod mod, List<Place> places, GuardSettings settings)
    {
        var decision = Decide(mod, settings);
        if (decision.Outcome != Outcome.Waiting && mod.Scanned is null)
        {
            mod.Scanned = Now;
            _changed = true;
        }

        if (!mod.Accepted && decision.Outcome is Outcome.Clean or Outcome.CleanButNew or Outcome.Suspicious)
        {
            mod.Accepted = true;
            _changed = true;
        }

        WriteResult(mod, decision, places);
        bool kept = places.Any(p => p.Held is { KeptOut: true }), isHeld = places.Any(p => p.Held is not null);
        NoticeKind? kind = decision.Outcome switch
        {
            Outcome.Quarantine when settings.WhenDangerous != WhenDangerous.Automatic => NoticeKind.DangerousFound,
            Outcome.Hold when decision.Why == HoldReason.FakeSite => NoticeKind.FakeSite,
            Outcome.Hold when decision.Why == HoldReason.CannotRead => NoticeKind.CannotScan,
            Outcome.Hold when decision.Why == HoldReason.NewAbility => NoticeKind.NewAbility,
            Outcome.Hold when isHeld => NoticeKind.SuspiciousHeld,
            Outcome.Hold or Outcome.Suspicious => NoticeKind.Suspicious,
            Outcome.CleanButNew => NoticeKind.NewToVirusTotal,
            Outcome.Waiting when mod.Record.Site == SiteStanding.Unfamiliar && !mod.WasHereBefore => NoticeKind.UnfamiliarSite,
            _ => null
        };
        if (kind is not { } news || kept)
        {
            return;
        }

        // The same news once. One more engine that flags it isn't news by itself.
        string told = news + ":" + string.Join(",", decision.Flags.Select(f => (f.Serious ? "!" : "") + f.Method + "/" + f.Topic).Order(StringComparer.Ordinal));
        if (mod.Told != told)
        {
            mod.Told = told;
            Raise(mod.Record.Sha256, news, [mod.Record.Sha256], facts: news == NoticeKind.NewAbility ? Explain(mod.Record) : null);
        }
    }

    // Mods that were in use the last time.
    private void FinishQuarantine()
    {
        foreach (var mod in _quarantine.All.Where(q => q.Stage == QuarantineStage.Proved && !MustWait(q.From)).ToList())
        {
            if (_quarantine.RemoveOriginal(mod))
            {
                Files.Remove(mod.From);
                if (_held.Of(mod.From) is { } held && !ModFile.Exists(held.HeldAs))
                {
                    _held.Forget(held);
                }

                _changed = true;
            }
            else
            {
                Later(mod.From);
            }
        }
    }

    private void SaveIfChanged()
    {
        if (_changed)
        {
            _memory.Save();
            _changed = false;
        }

        SaveHistory();
    }

    // Finishes what a crash or a power cut interrupted. That can touch the user's files, so it waits until they're logged in.
    private void Recover()
    {
        if (_recovered || !UserRights.Available)
        {
            return;
        }

        _quarantine.Recover();
        _held.Recover();
        ForgetOld();
        _recovered = true;
    }

    // Files that left long ago. What the user trusts is never forgotten.
    private void ForgetOld()
    {
        foreach (string old in Mods.Where(m => Now - m.Value.Scanned > TimeSpan.FromDays(90) && m.Value.Record.Trusted is null && !HasPlace(m.Value) && !_quarantine.Has(m.Key)).Select(m => m.Key).ToList())
        {
            Mods.Remove(old);
            _changed = true;
        }
    }

    private void EmptyWorkFolder()
    {
        Directory.CreateDirectory(_work); // the folder itself stays, because the mod opener has its own permission there
        try
        {
            foreach (var left in new DirectoryInfo(_work).EnumerateFileSystemInfos())
            {
                if (left is DirectoryInfo folder)
                {
                    folder.Delete(true);
                }
                else
                {
                    left.Delete();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("couldn't empty the work folder: " + ex.Message);
        }
    }

    /// <summary>Lets something look at everything Theseus knows, while nothing changes.</summary>
    public T Show<T>(Func<Memory, HeldMods, Quarantine, T> look)
    {
        lock (_gate)
        {
            return look(_memory.Data, _held, _quarantine);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        _stop.Dispose();
        _wake.Dispose();
        _onlyOne.Dispose();
    }
}
