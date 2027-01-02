using Theseus.Core.Online;
using Theseus.Core.Opening;
using Theseus.Core.Scanning;

namespace Theseus.Core.Guarding;

// The scans themselves: one mod being read, one question to VirusTotal and one to Modrinth at a time, next to each other.
public sealed partial class ModKeeper
{
    private sealed class Lane
    {
        public Task? Job { get; set; }
        public DateTime NotBefore { get; set; }
        public DateTime? DownSince { get; set; }
        public TimeSpan Retry { get; set; } = FirstRetry;
        public Answer Trouble { get; set; }

        public void Failed(Answer why, DateTime now)
        {
            Trouble = why;
            DownSince ??= now;
            NotBefore = now + Retry;
            Retry = Retry * 2 > LongestRetry ? LongestRetry : Retry * 2;
        }

        public void Works()
        {
            Trouble = Answer.None;
            DownSince = null;
            Retry = FirstRetry;
        }
    }

    private readonly Lane _read = new(), _askVirusTotal = new(), _askModrinth = new();
    private TimeSpan _usualRead = TimeSpan.FromSeconds(4);

    /// <summary>True while a full scan is paused. New mods are still scanned.</summary>
    public bool FullScanPaused { get; set; }

    /// <summary>The user changed a website's key, so there's no reason to wait before trying again.</summary>
    public void KeyChanged()
    {
        lock (_gate)
        {
            foreach (var (lane, name) in new[] { (_askVirusTotal, "virustotal"), (_askModrinth, "modrinth") })
            {
                lane.NotBefore = default;
                foreach (string waiting in _later.Keys.Where(k => k.StartsWith(name + " ", StringComparison.Ordinal)).ToList())
                {
                    _later.Remove(waiting);
                }
            }

            _toldAboutKey = false;
            TakeBack("key");
            SaveIfChanged();
        }

        Wake();
    }

    /// <summary>Waits for whatever is being read or asked right now.</summary>
    internal async Task Jobs()
    {
        Task[] jobs;
        lock (_gate)
        {
            jobs = [.. new[] { _read.Job, _askVirusTotal.Job, _askModrinth.Job, _askUpdates.Job, _download.Job }.OfType<Task>()];
        }

        await Task.WhenAll(jobs).ConfigureAwait(false);
    }

    /// <summary>Scans every mod again: reads each file from start to end, and asks VirusTotal and Modrinth about it.</summary>
    /// <param name="folder">Only the mods in this folder, or null for all of them.</param>
    public void FullScan(string? folder = null)
    {
        lock (_gate)
        {
            var settings = _settings();
            FullScanPaused = false;
            Look(settings, null, readAll: true);
            var mods = Places(settings).Where(p => folder is null || IsIn(p.Path, folder)).Select(p => p.Mod).Where(m => m.IsMod == true).Distinct().ToList();
            _scan = new ScanRun { Kind = folder is null ? "Full scan" : "Folder scan", Started = Now, All = [.. mods.Select(m => m.Record.Sha256)] };
            foreach (var mod in mods)
            {
                mod.ReadAgain = settings.Scan.UseTheseusScanner && mod.Record.Read is ReadState.Read or ReadState.CannotRead && mod.Record.Sha512 != Link;
                AskAgain(mod, settings);
            }

            _log("full scan");
            SaveIfChanged();
        }

        Wake();
    }

    public void StopFullScan()
    {
        lock (_gate)
        {
            foreach (var mod in Mods.Values)
            {
                mod.ReadAgain = mod.OnTrial; // that isn't part of it
                mod.AskVirusTotalAgain = mod.AskModrinthAgain = false;
            }

            FullScanPaused = false;
            _scan = null;
            _changed = true;
        }

        Wake();
    }

    private void AskAgain(KnownMod mod, GuardSettings settings)
    {
        mod.AskVirusTotalAgain = settings.Scan.UseVirusTotal && mod.Record.VirusTotal is Answer.Known or Answer.NeverSeen;
        mod.AskModrinthAgain = settings.Scan.UseModrinth && mod.Record.Modrinth is Answer.Known or Answer.NeverSeen;
        _changed = true;
    }

    // Goes by the time since each mod's own last scan, because the PC isn't always on.
    private void StartRechecks(GuardSettings settings)
    {
        if (settings.RecheckAfter is not { } after)
        {
            return;
        }

        bool playing = Playing() || Busy();
        var due = new List<string>();
        foreach (var mod in Mods.Values.Where(m => m.IsMod == true && m is { Rechecking: false, Scanned: not null } && Now - m.Scanned >= after))
        {
            if ((!playing || Now - mod.Scanned >= after + TooLate) && (HasPlace(mod) || _quarantine.Has(mod.Record.Sha256)))
            {
                AskAgain(mod, settings);
                if (mod.Rechecking)
                {
                    due.Add(mod.Record.Sha256);
                }
                else
                {
                    mod.Scanned = Now; // VirusTotal and Modrinth are both off, so there's nothing to ask again
                }
            }
        }

        if (due.Count > 0 && _scan is null or { IsWeekly: true })
        {
            _scan ??= new ScanRun { Kind = settings.RecheckAfter switch { { Days: 1 } => "Daily scan", { Days: 7 } => "Weekly scan", _ => "Monthly scan" }, IsWeekly = true, Started = Now };
            _scan.All.UnionWith(due);
        }
    }

    // Held mods go first, then other new ones, then re-checks.
    private IEnumerable<(KnownMod Mod, string? Path)> Queue(GuardSettings settings)
    {
        var here = Places(settings).GroupBy(p => p.Mod).Select(g => (Mod: g.Key, Path: (string?)g.First().Path, Turn: g.Key.OnTrial ? -1 : g.Any(p => p.Held is not null) ? 0 : g.Key.Rechecking ? 3 : g.Any(p => p.InMods) ? 1 : 2));
        var lockedUp = _quarantine.All.Select(q => q.Sha256).Distinct().Where(s => Mods.ContainsKey(s)).Select(s => (Mod: Mods[s], Path: (string?)null, Turn: 4));
        return here.Concat(lockedUp).Concat(AskedToScan()).Concat(UpdatesToScan().Select(u => (u.Mod, u.Path, u.Turn))).Where(x => !((FullScanPaused || Busy()) && x.Turn >= 3)).OrderBy(x => x.Turn).Select(x => (x.Mod, x.Path));
    }

    private static bool NeedsReading(KnownMod mod, GuardSettings settings) =>
        mod.IsMod is null || (mod.IsMod == true && (mod.Record.Sha512.Length == 0 || mod.ReadAgain
            || (settings.Scan.UseTheseusScanner && mod.Record.Read is ReadState.NotYet or ReadState.FailedOnce)));

    private static bool NeedsVirusTotal(KnownMod mod, GuardSettings settings) =>
        settings.Scan.UseVirusTotal && mod.IsMod == true && (mod.AskVirusTotalAgain || mod.Record.VirusTotal is not (Answer.Known or Answer.NeverSeen));

    // Modrinth's answer can depend on the mod's ID, so the mod gets read first.
    private static bool NeedsModrinth(KnownMod mod, GuardSettings settings) =>
        settings.Scan.UseModrinth && mod.IsMod == true && mod.Record.Sha512.Length > 0
        && (!settings.Scan.UseTheseusScanner || mod.Record.Read is ReadState.Read or ReadState.CannotRead)
        && (mod.AskModrinthAgain || mod.Record.Modrinth is not (Answer.Known or Answer.NeverSeen));

    private void StartJobs(GuardSettings settings)
    {
        StartRechecks(settings);
        var queue = Queue(settings).ToList();
        if (IsFree(_read) && queue.FirstOrDefault(x => x.Path is not null && !MustWait("read " + x.Path) && NeedsReading(x.Mod, settings)) is { Path: { } path, Mod: var unread })
        {
            Start(_read, () => ReadOne(unread, path, settings));
        }

        if (IsFree(_askModrinth) && queue.FirstOrDefault(x => !MustWait("modrinth " + x.Mod.Record.Sha256) && NeedsModrinth(x.Mod, settings)).Mod is { } unknown)
        {
            Start(_askModrinth, () => AskModrinth(unknown));
        }

        if (IsFree(_askVirusTotal) && queue.FirstOrDefault(x => !MustWait("virustotal " + x.Mod.Record.Sha256) && NeedsVirusTotal(x.Mod, settings)).Mod is { } unasked)
        {
            var wait = _virusTotal.UsedUpToday ? TimeSpan.Zero : _virusTotal.Wait();
            if (wait > TimeSpan.Zero)
            {
                _askVirusTotal.NotBefore = Now + wait;
            }
            else
            {
                Start(_askVirusTotal, () => AskVirusTotal(unasked));
            }
        }
    }

    private static bool IsBusy(Lane lane) => lane.Job is { IsCompleted: false };

    // If the PC's clock was set back, a wait that looks far too long is over.
    private bool IsFree(Lane lane) => !IsBusy(lane) && (Now >= lane.NotBefore || lane.NotBefore - Now > LongestRetry) && !_stop.IsCancellationRequested;

    // One file that a website stumbles over never keeps the others waiting: it goes to the back of the line.
    private void Works(Lane lane, string name)
    {
        if (lane.DownSince is not null)
        {
            foreach (string waiting in _later.Keys.Where(k => k.StartsWith(name + " ", StringComparison.Ordinal)).ToList())
            {
                _later.Remove(waiting);
            }
        }

        lane.Works();
    }

    private void Start(Lane lane, Func<Task> job) => lane.Job = Task.Run(async () =>
    {
        try
        {
            await job().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Theseus is stopping. The mod is still waiting, so it's scanned next time.
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                lane.Failed(Answer.Down, Now);
                _log("a scan step failed: " + ex.Message);
            }
        }

        Wake();
    });

    private DateTime? JobsWaitUntil(GuardSettings settings)
    {
        var waiting = new[] { _askVirusTotal, _askModrinth, _read, _askUpdates, _download }.Where(l => !IsBusy(l) && l.NotBefore > Now).Select(l => l.NotBefore).ToList();
        if (settings.RecheckAfter is { } after && Mods.Values.Where(m => m.Scanned is not null && !m.Rechecking).Select(m => m.Scanned + after).Min() is { } next && next > Now)
        {
            waiting.Add(next);
        }

        return waiting.Count == 0 ? null : waiting.Min();
    }

    private Task ReadOne(KnownMod mod, string path, GuardSettings settings)
    {
        ScanRecord record;
        bool? isMod;
        bool again;
        lock (_gate)
        {
            record = mod.Record.Copy();
            isMod = mod.IsMod;
            again = mod.ReadAgain;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            bool own = IsStaged(path);
            if (!own && ModFile.LinkOf(path) is not null)
            {
                throw new LeadsElsewhereException(path);
            }

            using var copy = PrivateCopy.Take(path, _work, own);
            if (copy.Print.Sha256 != record.Sha256)
            {
                throw new FileNotFoundException("it isn't the same file any more");
            }

            record.Sha512 = copy.Print.Sha512;
            record.CurseForgePrint = copy.Print.CurseForge;
            record.Size = copy.Print.Size;
            isMod ??= _reader.IsMod(copy, _stop.Token);
            if (isMod == true && settings.Scan.UseTheseusScanner)
            {
                record.Read = again ? ReadState.NotYet : record.Read;
                _reader.Read(copy, record, _stop.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate)
            {
                if (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    Files.Remove(path);
                    _lookNow = _changed = true; // it left, or it changed while it was being read
                }

                else if (_later.TryGetValue("read " + path, out var tried) && tried.Wait >= TimeSpan.FromSeconds(4) && !CanOpen(path))
                {
                    // Tried a few times, and it's the file itself, not a full disk. The user has to choose.
                    (mod.Record.Read, mod.Record.ReadProblem) = (ReadState.CannotRead, ex.Message);
                    _changed = true;
                }

                Later("read " + path);
                _log($"couldn't copy {record.Name} to scan it: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        lock (_gate)
        {
            _changed = true;
            _read.Works();
            _later.Remove("read " + path);
            mod.IsMod ??= isMod;
            var to = mod.Record;
            (to.Sha512, to.CurseForgePrint, to.Size) = (record.Sha512, record.CurseForgePrint, record.Size);
            mod.ReadAgain = mod.OnTrial = false;
            Answered(mod);
            if (isMod != true)
            {
                _log($"{record.Name} isn't a mod, so it's left alone");
            }
            else if (settings.Scan.UseTheseusScanner)
            {
                _usualRead = (_usualRead * 3 + clock.Elapsed) / 4;
                if (again && record.Read != ReadState.Read)
                {
                    return Task.CompletedTask; // the earlier result still counts
                }

                if (record.Read == ReadState.Read)
                {
                    if (again)
                    {
                        Tried(mod, to.OwnFlags, record.OwnFlags);
                    }

                    SaveShapes(record);
                    to.LooksLike = LooksLike(record);
                    (to.Title, to.Version, to.Abilities, to.Libraries, to.Hosts) = (record.Title, record.Version, record.Abilities, record.Libraries, record.Hosts);
                    to.New = again ? to.New : FindNew(mod, record);
                }

                (to.Read, to.ReadProblem, to.Kind, to.ModIds, to.Gives, to.Needs) = (record.Read, record.ReadProblem, record.Kind, record.ModIds, record.Gives, record.Needs);
                (to.CheckerLevel, to.CheckerLabel, to.CheckerWhy, to.CheckerScore, to.CheckerFound) = (record.CheckerLevel, record.CheckerLabel, record.CheckerWhy, record.CheckerScore, record.CheckerFound);
                (to.OwnFlags, to.KnownMalware) = (record.OwnFlags, record.KnownMalware);
                if (!again && !IsStaged(path) && (mod.WasHereBefore || mod.Accepted))
                {
                    CompareUpdates(to);
                }

                _log($"the Theseus scanner {(to.Read == ReadState.Read ? "read" : "couldn't read")} {to.Name}: {(to.OwnFlags.Count == 0 ? "nothing found" : string.Join("; ", to.OwnFlags.Select(f => f.Text)))}");
            }
        }

        return Task.CompletedTask;
    }

    private static bool CanOpen(string path)
    {
        try
        {
            ModFile.Sha256Of(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task AskModrinth(KnownMod mod)
    {
        ScanRecord record;
        lock (_gate)
        {
            record = mod.Record.Copy();
        }

        record.Modrinth = Answer.None; // so an answer that's kept from before can't pass for a new one
        await _records.Ask(record, _stop.Token).ConfigureAwait(false);
        lock (_gate)
        {
            var to = mod.Record;
            if (record.Modrinth is not (Answer.Known or Answer.NeverSeen))
            {
                _askModrinth.Failed(record.Modrinth, Now);
                Later("modrinth " + to.Sha256);
                to.Modrinth = to.Modrinth is Answer.Known or Answer.NeverSeen ? to.Modrinth : record.Modrinth;
                return;
            }

            Works(_askModrinth, "modrinth");
            (to.Modrinth, to.CurseForge, to.ModrinthNote, to.Imposter) = (record.Modrinth, record.CurseForge, record.ModrinthNote, record.Imposter);
            mod.AskModrinthAgain = false;
            Answered(mod);
        }
    }

    private async Task AskVirusTotal(KnownMod mod)
    {
        ScanRecord record;
        lock (_gate)
        {
            record = mod.Record.Copy();
        }

        record.VirusTotal = Answer.None;
        await _virusTotal.Ask(record, _stop.Token).ConfigureAwait(false);
        lock (_gate)
        {
            var to = mod.Record;
            if (record.VirusTotal == Answer.None)
            {
                return; // it wasn't its turn yet
            }

            if (record.VirusTotal is not (Answer.Known or Answer.NeverSeen))
            {
                if (_askVirusTotal.Trouble != record.VirusTotal)
                {
                    _log("VirusTotal: " + record.VirusTotal);
                }

                _askVirusTotal.Failed(record.VirusTotal, Now);
                Later("virustotal " + to.Sha256);
                to.VirusTotal = to.VirusTotal is Answer.Known or Answer.NeverSeen ? to.VirusTotal : record.VirusTotal;
                return;
            }

            if (_askVirusTotal.DownSince is not null)
            {
                _log("VirusTotal answers again");
            }

            Works(_askVirusTotal, "virustotal");
            int before = to.EnginesFlagged;
            (to.VirusTotal, to.EnginesFlagged, to.Engines) = (record.VirusTotal, record.EnginesFlagged, record.Engines);
            mod.AskVirusTotalAgain = false;
            Answered(mod);
            LookAgainInQuarantine(mod, before);
        }
    }

    private void Answered(KnownMod mod)
    {
        _changed = true;
        if (mod is { Scanned: not null, Rechecking: false })
        {
            mod.Scanned = Now;
        }
    }

    // A mod in Quarantine that the antivirus programs changed their minds about. Theseus says so, and never restores it by itself.
    private void LookAgainInQuarantine(KnownMod mod, int before)
    {
        bool still = Decide(mod, _settings()).Outcome == Outcome.Quarantine;
        bool news = false;
        foreach (var locked in _quarantine.All.Where(q => q.Sha256 == mod.Record.Sha256))
        {
            if (still ? locked.NoLongerFlagged : !locked.NoLongerFlagged && mod.Record.EnginesFlagged < before)
            {
                locked.NoLongerFlagged = !still;
                news = true;
            }
        }

        if (news)
        {
            _quarantine.Save();
            if (!still)
            {
                Raise(mod.Record.Sha256, NoticeKind.NoLongerFlagged, [mod.Record.Sha256]);
            }
        }
    }

    // About how long until these mods are done. Null when nobody can say, because VirusTotal doesn't answer.
    private TimeSpan? TimeLeft(IReadOnlyCollection<KnownMod> mods, GuardSettings settings)
    {
        int questions = settings.Hold == HoldNewMods.UntilScanned ? 0 : mods.Count(m => NeedsVirusTotal(m, settings)), unread = mods.Count(m => NeedsReading(m, settings));
        if (questions > 0 && _askVirusTotal.DownSince is not null)
        {
            return null;
        }

        var reading = _usualRead * unread;
        var asking = questions == 0 ? TimeSpan.Zero : (IsBusy(_askVirusTotal) ? TimeSpan.Zero : _virusTotal.Wait()) + TimeSpan.FromMinutes((questions - 1) / VirusTotal.PerMinute) + TimeSpan.FromSeconds(2);
        return reading > asking ? reading : asking;
    }
}
