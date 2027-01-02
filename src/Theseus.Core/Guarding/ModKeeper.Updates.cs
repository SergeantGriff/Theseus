using Theseus.Core.Online;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Updating;
using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

// Newer versions of the user's mods: finding them, scanning them before anything changes, and swapping them while Minecraft
// is closed. Whatever goes wrong, the version that's there stays.
public sealed partial class ModKeeper
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    /// <summary>
    /// A mod that more mods than this need, such as Fabric API, gets updated by itself first. Otherwise one bad update would
    /// stop nearly all of them.
    /// </summary>
    private const int Library = 5;
    private const int MostTries = 5;

    private readonly UpdateSource? _source;
    private readonly SealedTable<UpdateList> _updates;
    private readonly Swapper _swapper;
    private readonly string _staged;
    private readonly Lane _askUpdates = new(), _download = new();
    private bool _checkNow, _updatesChanged;

    private List<ModUpdate> Updates => _updates.Data.Updates;

    private void StartUpdates()
    {
        Directory.CreateDirectory(_staged);
        foreach (string left in Directory.GetFiles(_staged).Where(f => !Updates.Exists(u => u.File == Path.GetFileName(f)) && _updates.Data.Job?.Mods.Exists(m => m.From == f) != true))
        {
            File.Delete(left);
        }

        _swapper.CleanUp();
    }

    private string StagedPath(ModUpdate update) => Path.Combine(_staged, update.File);

    private bool IsStaged(string path) => HeldMods.Same(Path.GetDirectoryName(path) ?? "", _staged);

    private bool IsKeptForUpdates(string sha256) => Updates.Exists(u => u.NewSha256 == sha256) || _updates.Data.Old.Exists(o => o.Sha256 == sha256) || _updates.Data.Job?.Mods.Exists(m => m.NewSha256 == sha256) == true;

    private IEnumerable<(KnownMod Mod, string? Path, int Turn)> UpdatesToScan() =>
        Updates.Where(u => u.Step == UpdateStep.Scanning && Mods.ContainsKey(u.NewSha256)).Select(u => (Mods[u.NewSha256], (string?)StagedPath(u), 1));

    // ---- what the user can ask

    /// <summary>Asks for newer versions now, instead of tomorrow.</summary>
    public void CheckForUpdates()
    {
        lock (_gate)
        {
            _checkNow = true;
            _askUpdates.NotBefore = default;
        }

        Wake();
    }

    /// <summary>"Update": gets the new version of these mods, and of the ones that only go together with them, right away.</summary>
    public void UpdateMods(IReadOnlyCollection<string> paths)
    {
        lock (_gate)
        {
            foreach (var update in Updates.Where(u => u.Version is not null && paths.Contains(u.Path, StringComparer.OrdinalIgnoreCase)).SelectMany(Together).Distinct().ToList())
            {
                Want(update, byUser: true);
            }

            SaveUpdates();
        }

        Wake();
    }

    /// <summary>"Keep the old version": this update never comes by itself again.</summary>
    public void SkipUpdate(string path)
    {
        lock (_gate)
        {
            foreach (var update in Updates.Where(u => HeldMods.Same(u.Path, path)).ToList())
            {
                Skip(update);
            }

            SaveUpdates();
        }
    }

    private void Skip(ModUpdate update)
    {
        if (update.Version is { } version && !_updates.Data.Skipped.Contains(version.Id))
        {
            _updates.Data.Skipped.Add(version.Id);
        }

        TakeBack(update.NewSha256);
        Stop(update, "you kept the old version");
    }

    /// <summary>"Go back to the last version". Minecraft has to be closed.</summary>
    /// <param name="id">The saved version.</param>
    public void GoBack(string id)
    {
        lock (_gate)
        {
            if (Playing())
            {
                throw new InvalidOperationException("Close Minecraft first.");
            }

            FinishSwap();
            if (_updates.Data.Job is not null)
            {
                throw new InvalidOperationException("Theseus is still swapping another mod. Try again in a moment.");
            }

            var old = _updates.Data.Old.Find(o => o.Id == id) ?? throw new FileNotFoundException("That version isn't saved any more.");
            string from = _swapper.SavedMod(old);
            if (!File.Exists(from) || Fingerprint.Sha256Of(from) != old.Sha256)
            {
                throw new InvalidDataException("The saved version is damaged, so it can't be used.");
            }

            // The version that's there now leaves. One that's held stays held, and nobody is asked about it again.
            string folder = Path.GetDirectoryName(old.Path)!;
            bool IsSame(string sha256) => Mods.TryGetValue(sha256, out var mod) && mod.Record.ModIds.Intersect(old.ModIds).Any();
            var held = _held.All.Where(h => HeldMods.Same(Path.GetDirectoryName(h.Original)!, folder) && IsSame(h.Sha256)).ToList();
            var here = Files.Where(f => HeldMods.Same(Path.GetDirectoryName(f.Key)!, folder) && f.Value.Sha256 != old.Sha256 && IsSame(f.Value.Sha256)).Select(f => (Path: f.Key, f.Value.Sha256)).ToList();
            if (here.Count > 1)
            {
                throw new InvalidOperationException("There are two versions of that mod in the folder. Remove one first.");
            }

            if (!Mods.ContainsKey(old.Sha256))
            {
                Mods[old.Sha256] = new KnownMod { IsMod = true, Record = new ScanRecord { Sha256 = old.Sha256, Name = Path.GetFileName(old.Path), Size = new FileInfo(from).Length } };
            }

            _memory.Save();
            var (path, sha) = here.Count == 1 ? here[0] : ("", "");
            _updates.Data.Job = new SwapJob
            {
                IsGoingBack = true,
                Mods = [new Swap { Old = path, OldSha256 = sha, New = old.Path, NewSha256 = old.Sha256, From = from, Settings = _swapper.SavedSettings(old), Save = new OldVersion { Id = Guid.NewGuid().ToString("N"), Version = old.Version, Path = old.Path, ModIds = old.ModIds, Name = old.Name } }]
            };
            if (old.ReplacedBy.Length > 0 && !_updates.Data.Skipped.Contains(old.ReplacedBy))
            {
                _updates.Data.Skipped.Add(old.ReplacedBy);
            }

            _updates.Save();
            _later.Remove("swap");
            if (!FinishSwap(out string problem))
            {
                throw new InvalidOperationException(problem.Length > 0 ? $"The last version couldn't be put back: {problem}." : "Another program is using that mod. Theseus goes on as soon as it can.");
            }

            foreach (var away in held)
            {
                _held.KeepOut(away);
                TakeBack(away.Sha256);
            }

            SaveIfChanged();
        }

        Wake();
    }

    /// <summary>"Use my old version", when Minecraft was stopped because of a new one.</summary>
    public void UseOld(string modsFolder)
    {
        List<string> old;
        lock (_gate)
        {
            var settings = _settings();
            old = [.. StillScanningIn(modsFolder, settings).Select(m => OldOf(m.Record.Sha256)?.Id).OfType<string>().Distinct()];
            if (old.Count == 0)
            {
                throw new InvalidOperationException("There's no old version of that mod.");
            }
        }

        old.ForEach(GoBack);
        lock (_gate)
        {
            if (StillScanningIn(modsFolder, _settings()).Count == 0)
            {
                TakeBack("game:" + modsFolder);
                SaveIfChanged();
            }
        }
    }

    /// <summary>The saved version from before this mod, or null.</summary>
    public OldVersion? OldOf(string sha256)
    {
        lock (_gate)
        {
            if (!Mods.TryGetValue(sha256, out var mod))
            {
                return null;
            }

            var folders = Files.Where(f => f.Value.Sha256 == sha256).Select(f => f.Key).Concat(_held.All.Where(h => h.Sha256 == sha256).Select(h => h.Original)).Select(f => Path.GetDirectoryName(f)!).ToList();
            return _updates.Data.Old.Find(o => o.Sha256 != sha256 && o.ModIds.Intersect(mod.Record.ModIds).Any() && folders.Exists(f => HeldMods.Same(f, Path.GetDirectoryName(o.Path)!)));
        }
    }

    public T ShowUpdates<T>(Func<UpdateList, T> look)
    {
        lock (_gate)
        {
            return look(_updates.Data);
        }
    }

    // ---- for showing settings

    /// <summary>The mod in a folder with this ID, without looking at signs and capitals.</summary>
    public (string Path, ScanRecord Record)? FindByName(string modsFolder, string word)
    {
        lock (_gate)
        {
            foreach (var (path, seen) in Files)
            {
                if (IsIn(path, modsFolder) && Mods.TryGetValue(seen.Sha256, out var mod) && mod.Record.ModIds.Exists(id => Backups.SettingsFiles.Plain(id) == word))
                {
                    return (path, mod.Record.Copy());
                }
            }

            return null;
        }
    }

    /// <summary>The words in a mod's own language file. Only the mod opener reads it. Empty when that doesn't work.</summary>
    public IReadOnlyDictionary<string, string> LanguageOf(string path, string sha256)
    {
        try
        {
            using var copy = Opening.PrivateCopy.Take(path, _work);
            return copy.Print.Sha256 == sha256 ? _reader.Language(copy, _stop.Token) : new Dictionary<string, string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>The names and versions of the mods in a folder.</summary>
    public IReadOnlyList<string> NamesIn(string modsFolder)
    {
        lock (_gate)
        {
            return [.. Files.Where(f => IsIn(f.Key, modsFolder) && Mods.ContainsKey(f.Value.Sha256)).Select(f => Mods[f.Value.Sha256].Record).Select(r => r.Title.Length > 0 ? $"{r.Title} {r.Version} ({r.Name})" : r.Name).Order(StringComparer.OrdinalIgnoreCase)];
        }
    }

    // ---- every step

    private void KeepUpdated(GuardSettings settings)
    {
        if (_source is null || !_looked)
        {
            return;
        }

        FinishSwap();
        Tidy();
        foreach (var update in Updates.Where(u => u.Step == UpdateStep.Scanning || (u.Step == UpdateStep.Stopped && u.File.Length > 0)).ToList())
        {
            Weigh(update, settings);
        }

        Choose(settings);
        StopTogether();
        SwapReady(settings);
        TellAboutUpdates(settings);
        if (IsFree(_askUpdates) && _memory.Data.FirstScanDone && (_checkNow || _updates.Data.Checked is not { } last || (Now - last).Duration() >= CheckEvery))
        {
            _checkNow = false;
            var here = settings.ModsFolders.Select(f => (Folder: f, Files: Files.Where(x => IsIn(x.Key, f) && Mods.TryGetValue(x.Value.Sha256, out var m) && m is { IsMod: true, Record: { Sha512: not ("" or Link), Kind: not "modpack" } }).Select(x => (Path: x.Key, Record: Mods[x.Value.Sha256].Record.Copy())).ToList())).ToList();
            Start(_askUpdates, () => LookForUpdates(here));
        }

        if (IsFree(_download) && Updates.Find(u => u is { Wanted: true, Step: UpdateStep.Offered, Version: not null } && !MustWait("update " + u.Path)) is { } next)
        {
            Start(_download, () => Get(next));
        }

        SaveUpdates();
    }

    private void SaveUpdates()
    {
        if (_updatesChanged)
        {
            _updatesChanged = false;
            _updates.Save();
        }
    }

    // A mod that left, or that the user swapped by hand, doesn't need its update any more.
    private void Tidy()
    {
        foreach (var update in Updates.Where(u => _updates.Data.Job?.Mods.Exists(m => m.Old == u.Path) != true && Files.GetValueOrDefault(u.Path)?.Sha256 != u.Sha256).ToList())
        {
            Updates.Remove(update);
            DropStaged(update);
            _updatesChanged = true;
        }
    }

    private void DropStaged(ModUpdate update)
    {
        if (update.File.Length > 0)
        {
            try
            {
                File.Delete(StagedPath(update));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It's being read right now. What's left goes the next time Theseus starts.
            }

            update.File = "";
            _updatesChanged = true;
        }
    }

    private const string BadName = "the new file has a name that isn't allowed";

    private void Want(ModUpdate update, bool byUser)
    {
        if (update.Version is null || !ModVersion.IsSafeName(update.Version.FileName))
        {
            return; // asking again doesn't make it better
        }

        if (update.Step == UpdateStep.Stopped)
        {
            DropStaged(update);
            (update.Step, update.Problem) = (UpdateStep.Offered, "");
        }

        update.Wanted = true;
        update.ByUser |= byUser;
        _later.Remove("update " + update.Path);
        _updatesChanged = true;
    }

    private void Stop(ModUpdate update, string why, bool keepFile = false)
    {
        (update.Step, update.Problem, update.Wanted) = (UpdateStep.Stopped, why, false);
        if (!keepFile)
        {
            DropStaged(update);
        }

        _updatesChanged = true;
        _log($"the update of {update.Name} was stopped: {why}");
    }

    // The update, the ones it needs, and the ones that need it.
    private List<ModUpdate> Together(ModUpdate update)
    {
        var all = new List<ModUpdate> { update };
        for (int i = 0; i < all.Count; i++)
        {
            all.AddRange(Updates.Where(u => u.Version is not null && !all.Contains(u) && all[i].With.Contains(u.Path, StringComparer.OrdinalIgnoreCase)));
        }

        return all;
    }

    // Together means both ways. An update that only waits for a library isn't part of the library's own group.
    private List<ModUpdate> Group(ModUpdate update)
    {
        var all = new List<ModUpdate> { update };
        for (int i = 0; i < all.Count; i++)
        {
            all.AddRange(Updates.Where(u => !all.Contains(u) && GoesWith(all[i], u) && GoesWith(u, all[i])));
        }

        return all;
    }

    private static bool GoesWith(ModUpdate a, ModUpdate b) => a.With.Contains(b.Path, StringComparer.OrdinalIgnoreCase);

    private void Choose(GuardSettings settings)
    {
        if (settings.AutoUpdate != AutoUpdate.Automatic)
        {
            return;
        }

        foreach (var update in Updates.Where(u => u is { Wanted: false, Step: UpdateStep.Offered, Problem: "" } && Together(u).TrueForAll(t => t.Step != UpdateStep.Stopped && t.Problem.Length == 0 && IsDue(t, settings))).ToList())
        {
            if (update.Version is not null)
            {
                Want(update, byUser: false);
            }
        }
    }

    private bool IsDue(ModUpdate update, GuardSettings settings) =>
        update.Version is null || (Now - update.Version.Published >= settings.WaitBeforeUpdating && !_updates.Data.Skipped.Contains(update.Version.Id));

    // Both or neither.
    private void StopTogether()
    {
        foreach (var update in Updates.Where(u => u.Wanted && Together(u).Exists(t => t.Step == UpdateStep.Stopped)).ToList())
        {
            if (Together(update).Find(t => t.Step == UpdateStep.Stopped) is { } first)
            {
                Stop(update, $"it only goes together with {first.Name}");
            }
        }

        foreach (var update in Updates.Where(u => u is { Wanted: true, ByUser: false } && Together(u).Exists(t => !t.Wanted)).ToList())
        {
            (update.Wanted, update.Step) = (false, UpdateStep.Offered);
            DropStaged(update);
            update.Problem = "it waits for another mod";
        }
    }

    // ---- is the new version good

    private void Weigh(ModUpdate update, GuardSettings settings)
    {
        if (!Mods.TryGetValue(update.NewSha256, out var mod) || !File.Exists(StagedPath(update)))
        {
            // Something else took the download away, maybe an antivirus program. It isn't downloaded over and over.
            (update.Step, update.File) = (UpdateStep.Offered, "");
            _updatesChanged = true;
            Later("update " + update.Path);
            _tries["gone " + update.Path] = _tries.GetValueOrDefault("gone " + update.Path) + 1;
            if (_tries["gone " + update.Path] >= MostTries)
            {
                _tries.Remove("gone " + update.Path);
                Stop(update, "another program removed the download");
            }

            return;
        }

        if (update.Step == UpdateStep.Stopped)
        {
            if (mod.Record.Trusted is null)
            {
                return;
            }

            (update.Step, update.Problem, update.Wanted, update.ByUser) = (UpdateStep.Scanning, "", true, true); // "Update anyway"
            _updatesChanged = true;
        }

        var (now, next) = (Mods[update.Sha256].Record, mod.Record);
        var decision = Decide(mod, settings);
        if (mod.IsMod == false)
        {
            Stop(update, "the new file isn't a mod");
        }
        else if (decision.Outcome == Outcome.Quarantine)
        {
            Stop(update, "the new version is dangerous: " + Flags(decision));
        }
        else if (next.Read == ReadState.Read && now.ModIds.Count > 0 && !next.ModIds.Intersect(now.ModIds).Any())
        {
            Stop(update, "the new file is a different mod");
        }
        else if (decision is { Outcome: Outcome.Hold, Why: HoldReason.NewAbility })
        {
            Stop(update, "it can do something new", keepFile: true);
            Raise(next.Sha256, NoticeKind.NewAbility, [next.Sha256], facts: Explain(next));
        }
        else if (decision.Outcome == Outcome.Hold)
        {
            Stop(update, decision.Why == HoldReason.CannotRead ? "the new version can't be scanned" : Flags(decision));
        }
        else if (decision.Outcome != Outcome.Waiting)
        {
            Passed(update, mod, decision, settings);
        }
    }

    private static string Flags(Decision decision) => string.Join("; ", decision.Flags.Select(f => f.Text).Take(3));

    private void Passed(ModUpdate update, KnownMod mod, Decision decision, GuardSettings settings)
    {
        var before = Decide(Mods[update.Sha256], settings).Flags.Select(f => (f.Method, f.Topic)).ToHashSet();
        bool nothingNew = decision.Flags.All(f => !f.Serious && before.Contains((f.Method, f.Topic)));
        if (!nothingNew && mod.Record.Trusted is null)
        {
            Stop(update, Flags(decision));
            return;
        }

        if (!update.ByUser && decision.Outcome != Outcome.Clean)
        {
            (update.Step, update.Wanted) = (UpdateStep.Offered, false);
            update.Problem = decision.Outcome == Outcome.CleanButNew ? "VirusTotal hasn't seen it yet" : "not every scan is clean";
            DropStaged(update);
            _updatesChanged = true;
            return;
        }

        if (Missing(update, mod.Record) is { } missing)
        {
            Stop(update, missing);
            return;
        }

        update.Step = UpdateStep.Ready;
        _updatesChanged = true;
        mod.Accepted = mod.IsMod == true;
        mod.Scanned ??= Now;
        _changed = true;
        _log($"the update of {update.Name} passed every scan");
    }

    // A new version can need a mod that isn't there, or leave out something that another mod needs. Minecraft wouldn't start.
    private string? Missing(ModUpdate update, ScanRecord next)
    {
        var now = Mods[update.Sha256].Record;
        string folder = Path.GetDirectoryName(update.Path)!;
        var others = Files.Where(f => !HeldMods.Same(f.Key, update.Path) && HeldMods.Same(Path.GetDirectoryName(f.Key)!, folder) && Mods.ContainsKey(f.Value.Sha256)).Select(f => Mods[f.Value.Sha256].Record).ToList();
        var coming = Updates.Where(u => u != update && u.Wanted && Mods.ContainsKey(u.NewSha256)).SelectMany(u => Mods[u.NewSha256].Record.Gives);
        var given = others.SelectMany(o => o.Gives).Concat(next.Gives).Concat(coming).ToHashSet(StringComparer.Ordinal);
        if (next.Needs.Except(now.Needs).FirstOrDefault(n => !given.Contains(n)) is { } need)
        {
            return $"the new version also needs the mod “{need}”, which isn't here";
        }

        return now.Gives.Where(g => !given.Contains(g)).Select(g => (Id: g, By: others.Find(o => o.Needs.Contains(g)))).FirstOrDefault(x => x.By is not null) is { By: { } by }
            ? $"{(by.Title.Length > 0 ? by.Title : by.Name)} can't work with the new version" : null;
    }

    // ---- the swap

    private void SwapReady(GuardSettings settings)
    {
        if (_updates.Data.Job is not null || MustWait("swap"))
        {
            return;
        }

        foreach (var ready in Updates.Where(u => u is { Step: UpdateStep.Ready, Wanted: true }).ToList())
        {
            var group = Group(ready);
            if (!Updates.Contains(ready) || group.Exists(u => u is not { Step: UpdateStep.Ready, Wanted: true }) || group.Exists(u => Together(u).Exists(t => !group.Contains(t))))
            {
                continue; // one of them isn't ready, or a library it needs goes first
            }

            if (Playing())
            {
                return; // it goes on when Minecraft closes
            }

            SaveIfChanged(); // the new ones are known before they're in the folder
            _updates.Data.Job = new SwapJob { Mods = [.. group.Select(ToSwap)] };
            _updatesChanged = false;
            _updates.Save();
            StopPoint.Pass("u-ready");
            FinishSwap();
            if (_updates.Data.Job is not null)
            {
                return;
            }
        }
    }

    private Swap ToSwap(ModUpdate update)
    {
        var record = Mods[update.Sha256].Record;
        return new Swap
        {
            Old = update.Path,
            OldSha256 = update.Sha256,
            New = update.NewPath,
            NewSha256 = update.NewSha256,
            From = StagedPath(update),
            Save = new OldVersion { Id = Guid.NewGuid().ToString("N"), Path = update.Path, Sha256 = update.Sha256, ModIds = [.. record.ModIds], Name = update.Name, Version = update.From, ReplacedBy = update.Version!.Id, When = Now }
        };
    }

    private bool FinishSwap() => FinishSwap(out _);

    private bool FinishSwap(out string problem)
    {
        problem = "";
        if (_updates.Data.Job is not { } job || MustWait("swap") || (Playing() && job.Step == SwapStep.Preparing))
        {
            return false;
        }

        var mine = Updates.Where(u => job.Mods.Exists(m => m.Old == u.Path && m.NewSha256 == u.NewSha256)).ToList();
        try
        {
            var settings = _settings();
            job.Away = job.Mods.TrueForAll(m => ModFile.HasFolder(m.New)) ? null : job.Away ?? Now;
            bool gone = job.Away is { } since && (Now - since > TimeSpan.FromDays(7) || !job.Mods.Exists(m => settings.ModsFolders.Any(f => IsIn(m.New, f))));
            _swapper.Finish(settings.KeepOldVersions, gone);
        }
        catch (SwapStoppedException ex)
        {
            problem = ex.Message;
            foreach (var update in mine)
            {
                Stop(update, ex.Message);
            }

            _log("a swap was stopped: " + ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is not NobodyLoggedInException and (IOException or UnauthorizedAccessException or InvalidDataException))
        {
            Later("swap");
            _log("a swap has to wait: " + ex.Message);
            return false;
        }

        _later.Remove("swap");
        foreach (var mod in job.Mods)
        {
            Files.Remove(mod.Old);
            Remember(mod.New, mod.NewSha256);
            if (Mods.TryGetValue(mod.NewSha256, out var known))
            {
                known.IsMod = true;
                (known.Added, known.IsUpdate) = (Now, true);
                Write(known, HistoryColor.Green, job.IsGoingBack ? $"Went back to {mod.Save.Version}." : $"Updated to {(known.Record.Version.Length > 0 ? known.Record.Version : Path.GetFileName(mod.New))}. Clean.");
            }

            _log($"{(job.IsGoingBack ? "went back to" : "updated to")} {Path.GetFileName(mod.New)}");
        }

        foreach (var update in mine)
        {
            TakeBack(update.NewSha256);
            Updates.Remove(update);
            DropStaged(update);
        }

        _changed = true;
        _updatesChanged = false;
        _updates.Save();
        SaveIfChanged();
        return true;
    }

    // ---- finding and getting them

    private async Task LookForUpdates(List<(string Folder, List<(string Path, ScanRecord Record)> Files)> here)
    {
        var found = new List<ModUpdate>();
        foreach (var (folder, files) in here.Where(h => h.Files.Count > 0))
        {
            if (await LookIn(folder, files).ConfigureAwait(false) is not { } some)
            {
                lock (_gate)
                {
                    _askUpdates.Failed(Answer.Down, Now);
                    _checkNow = true;
                }

                return;
            }

            found.AddRange(some);
        }

        lock (_gate)
        {
            _askUpdates.Works();
            foreach (var update in found)
            {
                var known = Updates.Find(u => HeldMods.Same(u.Path, update.Path) && u.Sha256 == update.Sha256);
                if (known is not null && (known.Step is UpdateStep.Scanning or UpdateStep.Ready || (known.Version?.Id == update.Version?.Id && known.Page == update.Page && known.To == update.To)))
                {
                    known.With = update.With;
                    known.Problem = known.Step == UpdateStep.Offered ? "" : known.Problem; // VirusTotal may know it by now
                    continue;
                }

                if (known is not null)
                {
                    DropStaged(known);
                    Updates.Remove(known);
                }

                Updates.Add(update);
            }

            foreach (var old in Updates.Where(u => u is { Wanted: false, Step: UpdateStep.Offered } && !found.Exists(f => HeldMods.Same(f.Path, u.Path))).ToList())
            {
                Updates.Remove(old); // the author took it back
            }

            _updates.Data.Checked = Now;
            _updates.Save();
            _log($"looked for mod updates: {found.Count} found");
        }
    }

    // Null when Modrinth doesn't answer.
    private async Task<List<ModUpdate>?> LookIn(string folder, List<(string Path, ScanRecord Record)> files)
    {
        var now = await _source!.Now([.. files.Select(f => f.Record.Sha512).Distinct()], _stop.Token).ConfigureAwait(false);
        if (now is null)
        {
            return null;
        }

        if (GameOf(Swapper.GameOf(Path.Combine(folder, "x")), now.Values) is not { } game)
        {
            _log("can't tell which Minecraft a mods folder is for, so its mods aren't checked for updates");
            return [];
        }

        var newest = now.Count == 0 ? [] : await _source.Newest([.. now.Keys], game, _stop.Token).ConfigureAwait(false);
        if (newest is null)
        {
            return null;
        }

        var all = new List<ModUpdate>();
        foreach (var (path, record) in files)
        {
            if (now.TryGetValue(record.Sha512, out var mine) && newest.TryGetValue(record.Sha512, out var next) && next.Follows(mine, game))
            {
                var update = new ModUpdate { Path = path, Sha256 = record.Sha256, Name = Title(record), From = game.Short(mine.Number), To = game.Short(next.Number), Version = next };
                if (!ModVersion.IsSafeName(next.FileName))
                {
                    (update.Step, update.Problem) = (UpdateStep.Stopped, BadName);
                }

                all.Add(update);
            }
        }

        var elsewhere = files.Where(f => !now.ContainsKey(f.Record.Sha512) && f.Record.CurseForgePrint != 0).ToList();
        var pages = await _source.OnCurseForge([.. elsewhere.Select(f => f.Record.CurseForgePrint).Distinct()], game, _stop.Token).ConfigureAwait(false);
        all.AddRange(elsewhere.Where(f => pages.ContainsKey(f.Record.CurseForgePrint)).Select(f => new ModUpdate { Path = f.Path, Sha256 = f.Record.Sha256, Name = Title(f.Record), From = f.Record.Version, To = pages[f.Record.CurseForgePrint].File, Page = pages[f.Record.CurseForgePrint].Page }));
        Pair(all, files, now);
        return all;
    }

    private static string Title(ScanRecord record) => record.Title.Length > 0 ? record.Title : record.Name;

    // Which updates only go together: one mod needs the other, by what the files say or by what Modrinth says.
    private static void Pair(List<ModUpdate> updates, List<(string Path, ScanRecord Record)> files, Dictionary<string, ModVersion> now)
    {
        var records = files.DistinctBy(f => f.Path).ToDictionary(f => f.Path, f => f.Record);
        bool Needs(ScanRecord a, ScanRecord b) => a.Needs.Intersect(b.Gives).Any()
            || (now.TryGetValue(a.Sha512, out var from) && now.TryGetValue(b.Sha512, out var to) && from.Project != to.Project && from.Needs.Contains(to.Project));
        foreach (var update in updates.Where(u => u.Version is not null))
        {
            var mine = records[update.Path];
            bool library = files.Count(f => f.Path != update.Path && Needs(f.Record, mine)) > Library;
            foreach (var other in updates.Where(u => u != update && u.Version is not null && (Needs(records[u.Path], mine) || u.Version.Needs.Contains(update.Version!.Project))))
            {
                other.With.Add(update.Path);
                if (!library)
                {
                    update.With.Add(other.Path);
                }
            }
        }
    }

    // The game's own log knows best. It can be an old one though, so most mods have to agree with it.
    private static GameInfo? GameOf(string gameFolder, IReadOnlyCollection<ModVersion> mods)
    {
        bool Fits(ModVersion mod, GameInfo game) => mod.Games.Contains(game.Minecraft) && mod.Loaders.Intersect(game.Loaders).Any();
        if (GameInfo.FromLog(gameFolder) is { } log && mods.Count(m => Fits(m, log)) * 2 >= mods.Count)
        {
            return log;
        }

        var best = mods.SelectMany(m => m.Loaders.Where(l => l is "fabric" or "quilt" or "forge" or "neoforge").SelectMany(l => m.Games.Select(g => new GameInfo(g, l)))).Distinct()
            .Select(g => (Game: g, Count: mods.Count(m => Fits(m, g)))).Where(g => g.Count * 10 >= mods.Count * 9).OrderByDescending(g => g.Count).ToList();
        return best.Count > 0 && (best.Count == 1 || best[1].Count < best[0].Count) ? best[0].Game : null; // never a guess
    }

    private async Task Get(ModUpdate update)
    {
        var version = update.Version!;
        string file = Guid.NewGuid().ToString("N"), half = Path.Combine(_staged, file + ".part"), path = Path.Combine(_staged, file + ".jar");
        bool came = await _source!.Download(version, half, _stop.Token).ConfigureAwait(false);
        var print = came ? Fingerprint.CopyAndTake(half, path, own: true) : null;
        File.Delete(half);
        lock (_gate)
        {
            if (!Updates.Contains(update) || !update.Wanted)
            {
                File.Delete(path);
                return;
            }

            if (print is null)
            {
                // The file is the wrong size, or the internet stopped. Modrinth gets a few more chances.
                Later("update " + update.Path);
                _tries[update.Path] = _tries.GetValueOrDefault(update.Path) + 1;
                if (_tries[update.Path] >= MostTries)
                {
                    _tries.Remove(update.Path);
                    Stop(update, "the download didn't work");
                    SaveUpdates();
                }

                return;
            }

            _tries.Remove(update.Path);
            if (print.Sha512 != version.Sha512 || print.Size != version.Size)
            {
                File.Delete(path);
                Stop(update, "the download isn't the file that Modrinth says it is");
                SaveUpdates();
                return;
            }

            if (!Mods.ContainsKey(print.Sha256))
            {
                Mods[print.Sha256] = new KnownMod { Record = new ScanRecord { Sha256 = print.Sha256, Name = version.FileName, Size = print.Size } };
                _changed = true;
            }

            (update.File, update.NewSha256, update.Step) = (file + ".jar", print.Sha256, UpdateStep.Scanning);
            _updatesChanged = true;
            SaveIfChanged();
            SaveUpdates();
            StopPoint.Pass("u-downloaded");
            _log($"got the new version of {update.Name}. It gets scanned now.");
        }
    }

    private readonly Dictionary<string, int> _tries = new(StringComparer.OrdinalIgnoreCase);

    // One notification for all of them, and only when there's something new to say.
    private void TellAboutUpdates(GuardSettings settings)
    {
        var open = Updates.Where(u => u is { Wanted: false, Step: UpdateStep.Offered } && IsDue(u, settings)).ToList();
        if (open.Count == 0)
        {
            TakeBack("updates");
            return;
        }

        if (settings.AutoUpdate == AutoUpdate.Off || open.TrueForAll(u => u.Told) || (settings.AutoUpdate == AutoUpdate.Automatic && Updates.Exists(u => u.Wanted)))
        {
            return;
        }

        open.ForEach(u => u.Told = true);
        _updatesChanged = true;
        Raise("updates", NoticeKind.ModUpdates, [.. open.Select(u => u.Sha256).Distinct()], facts: new Dictionary<string, string> { ["Mods"] = string.Join("\n", open.Select(u => $"{u.Name}: {u.From} to {u.To}")) });
    }
}
