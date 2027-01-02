using Theseus.Core.Scanning;
using Theseus.Core.Storage;
using Theseus.Core.Windows;

namespace Theseus.Core.Guarding;

// What the window shows: the mods, the scan that's running, files the user asked about, and the history.
public sealed partial class ModKeeper
{
    private sealed class ScanRun
    {
        public string Kind { get; init; } = "";
        public bool IsWeekly { get; init; }
        public DateTime Started { get; init; }
        public HashSet<string> All { get; init; } = [];
    }

    private sealed class Asked
    {
        public string Path { get; init; } = "";
        public string Sha256 { get; set; } = "";
        public string Problem { get; set; } = "";
    }

    private const int KeepDays = 90, MostLines = 5000, MostAsked = 500;

    private readonly SealedTable<HistoryList> _history;
    private readonly List<Asked> _asked = [];
    private ScanRun? _scan;
    private bool _historyChanged;
    private DateTime? _waitingSince;

    /// <summary>True while the PC is busy and "Adjust by itself" is on. Then only new mods are scanned.</summary>
    public Func<bool> Busy { get; set; } = () => false;

    /// <summary>True while a scan that isn't about a new mod is running.</summary>
    public bool Working
    {
        get
        {
            lock (_gate)
            {
                return _scan is not null || IsBusy(_read);
            }
        }
    }

    /// <summary>VirusTotal or Modrinth didn't answer the last time, or the Theseus scanner couldn't start.</summary>
    public (bool VirusTotal, bool Modrinth, bool BadKey, bool Scanner) Troubles
    {
        get
        {
            lock (_gate)
            {
                return (_askVirusTotal.DownSince is not null, _askModrinth.DownSince is not null, _askVirusTotal.Trouble == Answer.BadKey, _read.DownSince is not null);
            }
        }
    }

    /// <summary>When the next re-check of any mod is due.</summary>
    public DateTime? NextScan
    {
        get
        {
            lock (_gate)
            {
                return _settings().RecheckAfter is { } after ? Mods.Values.Where(m => m is { IsMod: true, Scanned: not null } && HasPlace(m)).Select(m => m.Scanned + after).Min() : null;
            }
        }
    }

    // ---- history

    private void Write(KnownMod mod, HistoryColor color, string text) => Write(mod.Record.Sha256, NameOf(mod.Record), color, text);

    /// <summary>Adds a line to the History page.</summary>
    public void Write(string sha256, string name, HistoryColor color, string text)
    {
        lock (_gate)
        {
            _history.Data.Lines.Add(new HistoryLine(Now, sha256, name, color, text));
            _historyChanged = true;
        }
    }

    private void SaveHistory()
    {
        if (_historyChanged)
        {
            _historyChanged = false;
            var lines = _history.Data.Lines;
            lines.RemoveAll(l => Now - l.When > TimeSpan.FromDays(KeepDays));
            lines.RemoveRange(0, Math.Max(0, lines.Count - MostLines));
            _history.Save();
        }
    }

    public IReadOnlyList<HistoryLine> History()
    {
        lock (_gate)
        {
            return [.. _history.Data.Lines.AsEnumerable().Reverse()];
        }
    }

    // A new mod got its result. The ones that were there before Theseus are in the line about the first scan.
    private void WriteResult(KnownMod mod, Decision decision, List<Place> places)
    {
        string text = decision.Outcome switch
        {
            Outcome.Clean => "Scanned. Clean.",
            Outcome.CleanButNew => "Scanned. New to VirusTotal.",
            Outcome.Suspicious => "Suspicious. It's in your mods folder.",
            Outcome.Hold when places.Exists(p => p.Held is not null) => decision.Why == HoldReason.CannotRead ? "Couldn't be scanned. Held until you choose." : "Suspicious. Held until you choose.",
            Outcome.Quarantine when _settings().WhenDangerous != WhenDangerous.Automatic => "Dangerous. It needs your choice.",
            _ => ""
        };
        if (text.Length == 0 || mod.Written == text || mod.Record.Trusted is not null)
        {
            return;
        }

        bool silent = mod.Written.Length == 0 && ((mod.WasHereBefore && decision.Outcome is Outcome.Clean or Outcome.CleanButNew) || mod.IsUpdate);
        mod.Written = text;
        _changed = true;
        if (!silent)
        {
            Write(mod, decision.Outcome switch { Outcome.Clean or Outcome.CleanButNew => HistoryColor.Green, Outcome.Quarantine => HistoryColor.Red, _ => HistoryColor.Orange }, text);
        }
    }

    // ---- the scan that's running

    private void FollowScan(GuardSettings settings)
    {
        if (_scan is null)
        {
            if (!_memory.Data.FirstScanDone && Mods.Values.Any(m => m.WasHereBefore))
            {
                _scan = new ScanRun { Kind = "First scan", Started = Now, All = [.. Mods.Values.Where(m => m is { WasHereBefore: true, IsMod: true }).Select(m => m.Record.Sha256)] };
            }

            return;
        }

        if (_scan.Kind == "First scan")
        {
            _scan.All.UnionWith(Mods.Values.Where(m => m is { WasHereBefore: true, IsMod: true }).Select(m => m.Record.Sha256));
        }

        if (_scan.All.Any(s => !IsDone(s, settings)))
        {
            return;
        }

        int bad = _scan.All.Count(s => Mods.TryGetValue(s, out var mod) && Decide(mod, settings).Outcome == Outcome.Quarantine), held = _scan.All.Count(s => _held.All.Any(h => h.Sha256 == s && !h.KeptOut));
        if (_scan.All.Count > 0)
        {
            string found = bad > 0 ? $"{bad} dangerous." : held > 0 ? $"{held} held." : _scan.Kind == "First scan" ? "None are dangerous." : "Nothing new.";
            Write("", _scan.Kind, bad > 0 ? HistoryColor.Red : held > 0 ? HistoryColor.Orange : HistoryColor.Green, $"{_scan.All.Count} {(_scan.All.Count == 1 ? "mod" : "mods")} scanned. {found}");
        }

        if (_scan.Kind != "Folder scan")
        {
            _memory.Data.LastFullScan = Now;
            _changed = true;
        }

        _log($"{_scan.Kind.ToLowerInvariant()} done: {_scan.All.Count} mods");
        LastResults = [.. _scan.All];
        _scan = null;
    }

    private bool IsDone(string sha256, GuardSettings settings) => !Mods.TryGetValue(sha256, out var mod) || (!mod.Rechecking && Decide(mod, settings).Outcome != Outcome.Waiting) || (!HasPlace(mod) && !_quarantine.Has(sha256));

    /// <summary>The mods of the last scan that finished.</summary>
    private List<string> LastResults { get; set; } = [];

    /// <param name="all">Every result, not only the flagged ones.</param>
    public ScanView Scan(bool all)
    {
        lock (_gate)
        {
            var settings = _settings();
            var mods = _scan?.All.ToList() ?? LastResults;
            var done = mods.Where(s => _scan is null || IsDone(s, settings)).Where(Mods.ContainsKey).Select(s => View(Mods[s], settings)).ToList();
            var left = mods.Where(s => !IsDone(s, settings)).Select(s => Mods[s]).ToList();
            bool Flagged(ModView m) => m.Rating is ModRating.Suspicious or ModRating.Dangerous or ModRating.CannotScan;
            return new ScanView
            {
                Kind = _scan?.Kind ?? "",
                Paused = FullScanPaused,
                All = mods.Count,
                Done = mods.Count - left.Count,
                Current = left.Count == 0 ? "" : NameOf(Queue(settings).Where(q => left.Contains(q.Mod)).Select(q => q.Mod).FirstOrDefault(left[0]).Record),
                SecondsLeft = TimeLeft(left, settings) is { } time ? (int)time.TotalSeconds : null,
                Clean = done.Count(m => !Flagged(m)),
                Suspicious = done.Count(m => m.Rating is ModRating.Suspicious or ModRating.CannotScan),
                Dangerous = done.Count(m => m.Rating == ModRating.Dangerous),
                Results = [.. done.Where(m => all || Flagged(m)).OrderByDescending(m => m.Rating).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)]
            };
        }
    }

    /// <summary>About how long a full scan would take.</summary>
    public (int Mods, int? Seconds) FullScanTime()
    {
        lock (_gate)
        {
            var settings = _settings();
            int mods = Places(settings).Select(p => p.Mod).Where(m => m.IsMod == true).Distinct().Count();
            var asking = settings.Scan.UseVirusTotal ? TimeSpan.FromMinutes(mods / (double)Online.VirusTotal.PerMinute) : TimeSpan.Zero;
            var reading = settings.Scan.UseTheseusScanner ? _usualRead * mods : TimeSpan.Zero;
            return (mods, (int)(asking > reading ? asking : reading).TotalSeconds);
        }
    }

    public WaitView? Waiting(string modsFolder)
    {
        lock (_gate)
        {
            var settings = _settings();
            var mods = StillScanningIn(modsFolder, settings);
            var closed = ClosedIn(modsFolder).Select(f => Path.GetFileName(f)).ToList();
            if (mods.Count + closed.Count == 0)
            {
                _waitingSince = null;
                return null;
            }

            _waitingSince ??= Now;
            var left = mods.Count == 0 ? null : TimeLeft(mods, settings);
            double gone = (Now - _waitingSince.Value).TotalSeconds;
            return new WaitView([.. mods.Select(m => View(m, settings))], left is { } time ? Math.Max(1, (int)time.TotalSeconds) : null,
                left is { } rest ? Math.Clamp(gone / (gone + rest.TotalSeconds + 1), 0.05, 0.95) : 0.5, mods.Count > 0 && mods.TrueForAll(m => OldOf(m.Record.Sha256) is not null), !_memory.Data.FirstScanDone && mods.Exists(m => m.WasHereBefore), closed);
        }
    }

    // ---- files the user asked about

    private IEnumerable<(KnownMod Mod, string? Path, int Turn)> AskedToScan() =>
        _asked.Where(a => a.Sha256.Length > 0 && Mods.ContainsKey(a.Sha256)).Select(a => (Mods[a.Sha256], (string?)a.Path, 0));

    /// <summary>"Scan a file": scans mods, modpacks or folders, and only says what it finds. They stay where they are.</summary>
    public void ScanFiles(IReadOnlyCollection<string> paths)
    {
        var found = new List<Asked>();
        foreach (string path in paths.Take(MostAsked))
        {
            try
            {
                if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    throw new IOException("Theseus only scans files on this PC");
                }

                var files = UserRights.Run(() => Directory.Exists(path)
                    ? new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                        .Where(f => f.Extension.ToLowerInvariant() is ".jar" or ".mrpack" or ".zip").Take(MostAsked).Select(f => f.FullName).ToList() : [path]);
                if (files.Count == 0)
                {
                    throw new IOException("there are no mods in it");
                }

                found.AddRange(files.Take(MostAsked - found.Count).Select(f =>
                {
                    var asked = new Asked { Path = f };
                    try
                    {
                        asked.Sha256 = ModFile.Sha256Of(f);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        asked.Problem = "It can't be opened right now";
                    }

                    return asked;
                }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                found.Add(new Asked { Path = path, Problem = ex is NobodyLoggedInException ? "You aren't logged in" : char.ToUpperInvariant(ex.Message[0]) + ex.Message[1..] });
            }
        }

        lock (_gate)
        {
            _asked.Clear();
            _asked.AddRange(found);
            foreach (var asked in _asked.Where(a => a.Sha256.Length > 0 && !Mods.ContainsKey(a.Sha256)))
            {
                Mods[asked.Sha256] = new KnownMod { Added = Now, Record = new ScanRecord { Sha256 = asked.Sha256, Name = Path.GetFileName(asked.Path), SiteName = UserRights.Run(() => DownloadNote.SiteOf(asked.Path)) } };
                _changed = true;
            }

            _log($"the user asked to scan {found.Count} files");
            SaveIfChanged();
        }

        Wake();
    }

    public IReadOnlyList<AskedView> AskedFiles()
    {
        lock (_gate)
        {
            var settings = _settings();
            return [.. _asked.Select(a => !Mods.TryGetValue(a.Sha256, out var mod) ? new AskedView(a.Path, a.Problem, null)
                : mod.IsMod == false ? new AskedView(a.Path, "It isn't a mod", null) : new AskedView(a.Path, "", View(mod, settings) with { Path = a.Path }))];
        }
    }

    // ---- mods

    private static string NameOf(ScanRecord record) => record.Title.Length > 0 ? record.Title : record.Name;

    /// <summary>Every mod in the mods folders, held ones first. Mods in Downloads aren't installed, so they aren't here.</summary>
    public IReadOnlyList<ModView> Installed()
    {
        lock (_gate)
        {
            var settings = _settings();
            return [.. Places(settings).Where(p => p.InMods && p.Mod.IsMod != false).Select(p => View(p.Mod, settings, p)).OrderByDescending(m => m is { Held: true, KeptOut: false }).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>One mod, wherever it is. Null when Theseus doesn't know it.</summary>
    public ModView? About(string sha256)
    {
        lock (_gate)
        {
            if (!Mods.TryGetValue(sha256, out var mod))
            {
                return null;
            }

            var settings = _settings();
            var places = Places(settings).Where(p => p.Mod == mod).ToList();
            return places.Count > 0 ? View(mod, settings, places[0]) : View(mod, settings);
        }
    }

    public IReadOnlyList<QuarantineView> InQuarantine()
    {
        lock (_gate)
        {
            var settings = _settings();
            return [.. _quarantine.All.Where(q => q.Stage != QuarantineStage.Noted).OrderByDescending(q => q.When).Select(q =>
            {
                var mod = Mods.TryGetValue(q.Sha256, out var known) ? known : new KnownMod { Record = q.Record ?? new ScanRecord { Sha256 = q.Sha256, Name = q.Name } };
                return new QuarantineView(q.Id, NameOf(mod.Record), q.When, q.Ran, q.NoLongerFlagged, View(mod, settings) with { Threat = q.Threat, Rating = ModRating.Dangerous }, NeededBy(q.Sha256));
            })];
        }
    }

    /// <summary>"Trust", for a mod that's already in.</summary>
    public void TrustMod(string sha256) => UseAnyway(sha256);

    /// <summary>"Scan again", for one mod.</summary>
    public void ScanAgain(string sha256)
    {
        lock (_gate)
        {
            if (Mods.TryGetValue(sha256, out var mod))
            {
                var settings = _settings();
                mod.ReadAgain = settings.Scan.UseTheseusScanner && mod.Record.Read is ReadState.Read or ReadState.CannotRead && mod.Record.Sha512 != Link;
                AskAgain(mod, settings);
                SaveIfChanged();
            }
        }

        Wake();
    }

    private ModView View(KnownMod mod, GuardSettings settings, Place? place = null)
    {
        var r = mod.Record;
        var d = Decide(mod, settings);
        var old = place is { } at ? OldOf(r.Sha256) : null;
        var held = place?.Held;
        string path = place?.Original ?? "";
        string checker = d.Flags.FirstOrDefault(f => f.Method == ScanMethod.TheseusScanner)?.Text ?? r.OwnFlags.FirstOrDefault()?.Text ?? "";
        string modrinth = d.Flags.FirstOrDefault(f => f.Method == ScanMethod.ModrinthRecords)?.Text ?? "";
        var threat = Threats.Of(r, d.Flags.FirstOrDefault()?.Text ?? "");
        return new ModView
        {
            Sha256 = r.Sha256,
            Name = NameOf(r),
            File = r.Name,
            Path = path,
            Folder = settings.ModsFolders.FirstOrDefault(f => path.Length > 0 && IsIn(path, f)) ?? "",
            Version = r.Version,
            Rating = Rate(r, d),
            Held = held is not null,
            KeptOut = held is { KeptOut: true },
            Why = d.Why,
            Reasons = [.. d.Flags.Select(f => f.Text)],
            Threat = threat.Name,
            ThreatDoes = threat.Does,
            ThreatMayHaveDone = threat.MayHaveDone,
            Methods = d.Methods,
            Scanner = !settings.Scan.UseTheseusScanner ? new("Turned off", false) : checker.Length > 0 ? new(checker, true) : r.Read switch { ReadState.Read => new("Nothing found", false), ReadState.CannotRead => new("Couldn't read this file", true), _ => new("Scanning", false) },
            Modrinth = !settings.Scan.UseModrinth ? new("Turned off", false) : modrinth.Length > 0 ? new(modrinth, true)
                : r.Modrinth switch { Answer.Known => new("Official file", false), Answer.NeverSeen => new(r.CameFromCurseForge ? "From CurseForge" : "No record of it", false), Answer.None => new("Waiting", false), _ => new("No answer yet", false) },
            EnginesFlagged = r.EnginesFlagged,
            Engines = !settings.Scan.UseVirusTotal ? null : r.VirusTotal switch { Answer.Known => r.Engines, Answer.NeverSeen => 0, _ => null },
            CameFrom = r.SiteName.Length > 0 ? r.SiteName : place is { InMods: false } ? "Downloads folder" : "Not known",
            ImitatedSite = r.ImitatedSite,
            Added = mod.Added,
            IsUpdate = mod.IsUpdate,
            Ran = mod.Ran is not null,
            LastScan = mod.Scanned,
            Update = path.Length == 0 ? null : Updates.Find(u => HeldMods.Same(u.Path, path)),
            OldId = old?.Id ?? "",
            OldVersion = old?.Version ?? "",
            ModId = r.ModIds.FirstOrDefault() ?? ""
        };
    }

    private static ModRating Rate(ScanRecord record, Decision decision) => decision.Outcome switch
    {
        Outcome.Quarantine => ModRating.Dangerous,
        Outcome.Hold => decision.Why == HoldReason.CannotRead ? ModRating.CannotScan : ModRating.Suspicious,
        _ when record.Trusted is not null => ModRating.Trusted,
        Outcome.Suspicious => ModRating.Suspicious,
        Outcome.Waiting => ModRating.Scanning,
        Outcome.CleanButNew => ModRating.NewToVirusTotal,
        _ => ModRating.Clean
    };
}
