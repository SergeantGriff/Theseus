using Theseus.Core.Scanning;

namespace Theseus.Core.Guarding;

/// <param name="Allowed">Minecraft may go on.</param>
/// <param name="StillScanning">The new mods that aren't done yet.</param>
/// <param name="TimeLeft">About how long that takes. Null when nobody can say.</param>
/// <param name="FirstScan">It's the first scan after installing, so it's about every mod.</param>
/// <param name="Loaded">The fingerprints of the mods that Minecraft is about to load.</param>
public sealed record StartAnswer(bool Allowed, IReadOnlyList<string> StillScanning, TimeSpan? TimeLeft, bool FirstScan, IReadOnlyList<string> Loaded);

// What the user can choose, what Minecraft may do, and what the user gets told.
public sealed partial class ModKeeper
{
    /// <summary>"Use it anyway": trusts this exact file with the flags it has today, and lets it in.</summary>
    public void UseAnyway(string sha256) => Choose(sha256, (mod, settings) =>
    {
        Trust(mod, settings);
        _memory.Save();
        foreach (var waiting in _quarantine.All.Where(q => q.Sha256 == sha256 && q.Stage == QuarantineStage.Proved).ToList())
        {
            _quarantine.CallOff(waiting); // still in use, so it was going to be secured when Minecraft closes
        }

        Settled(sha256);
        foreach (var held in _held.All.Where(h => h.Sha256 == sha256))
        {
            held.KeptOut = false;
        }
    });

    /// <summary>"Keep it out": it stays held and Theseus stops asking.</summary>
    public void KeepOut(string sha256) => Choose(sha256, (mod, settings) =>
    {
        foreach (var place in Places(settings).Where(p => p.Mod == mod && p is { InMods: true, Held: null }))
        {
            HoldAt(place);
        }

        foreach (var update in Updates.Where(u => u.NewSha256 == sha256).ToList())
        {
            Skip(update);
        }

        SaveUpdates();

        foreach (var held in _held.All.Where(h => h.Sha256 == sha256))
        {
            _held.KeepOut(held);
        }

        Write(mod, HistoryColor.Orange, "You keep it out.");
    });

    /// <summary>The answer to "Ask me first": lock it up now.</summary>
    public void QuarantineNow(string sha256) => Choose(sha256, (mod, settings) =>
    {
        Decided(sha256);
        foreach (var place in Places(settings).Where(p => p.Mod == mod))
        {
            Secure(place, Decide(mod, settings));
        }
    });

    /// <summary>"Delete the mod". The user chose it, so every copy goes, after checking that it's really the same file.</summary>
    public void DeleteMod(string sha256) => Choose(sha256, (mod, settings) =>
    {
        foreach (var place in Places(settings).Where(p => p.Mod == mod))
        {
            using var file = ModFile.Open(place.Path, toMove: true);
            if (file.Sha256() == sha256)
            {
                file.Delete();
                Write(mod, HistoryColor.Orange, "You deleted it.");
                _log("deleted " + mod.Record.Name);
            }

            Files.Remove(place.Path);
            if (place.Held is { } held)
            {
                _held.Forget(held);
            }
        }
    });

    /// <summary>Before Theseus is uninstalled: deletes the held mods, and never a copy that isn't held.</summary>
    public void DeleteHeld()
    {
        foreach (string sha256 in Show((_, held, _) => held.All.Select(h => h.Sha256).Distinct().ToList()))
        {
            Choose(sha256, (mod, settings) =>
            {
                foreach (var place in Places(settings).Where(p => p.Mod == mod && p.Held is not null))
                {
                    using var file = ModFile.Open(place.Path, toMove: true);
                    if (file.Sha256() == sha256)
                    {
                        file.Delete();
                        _log("deleted the held mod " + mod.Record.Name);
                    }

                    Files.Remove(place.Path);
                    _held.Forget(place.Held!);
                }
            });
        }
    }

    /// <summary>
    /// "Use them for now", while VirusTotal doesn't answer: lets in the mods that the other two Scan Methods found nothing
    /// wrong with. VirusTotal still gets asked about them.
    /// </summary>
    public void UseForNow()
    {
        lock (_gate)
        {
            var settings = _settings();
            foreach (var mod in WaitingForVirusTotalOnly(settings))
            {
                mod.LetIn = true;
            }

            TakeBack("virustotal");
            _changed = true;
            Act(settings);
            SaveIfChanged();
        }

        Wake();
    }

    /// <summary>Puts a mod back and trusts that exact file. Returns where it is.</summary>
    public string Restore(string id)
    {
        lock (_gate)
        {
            var settings = _settings();
            var locked = _quarantine.Find(id) ?? throw new FileNotFoundException("It isn't in Quarantine any more");
            if (!Mods.TryGetValue(locked.Sha256, out var mod))
            {
                Mods[locked.Sha256] = mod = new KnownMod { Record = locked.Record ?? new ScanRecord { Sha256 = locked.Sha256, Name = locked.Name } };
            }

            var (trusted, accepted) = (mod.Record.Trusted, mod.Accepted);
            Trust(mod, settings);
            _memory.Save(); // before the file is back, or it would be caught again
            try
            {
                string to = _quarantine.CallOff(locked) ? locked.From : _quarantine.Restore(locked);
                if (settings.ModsFolders.Concat(settings.DownloadFolders).Any(f => IsIn(to, f)))
                {
                    Remember(to, locked.Sha256);
                }

                Settled(locked.Sha256);
                Write(mod, HistoryColor.Gold, "You restored it from Quarantine.");
                SaveIfChanged();
                return to;
            }
            catch
            {
                (mod.Record.Trusted, mod.Accepted) = (trusted, accepted);
                _memory.Save();
                throw;
            }
        }
    }

    /// <summary>Deletes a mod from Quarantine for good.</summary>
    public void Delete(string id)
    {
        lock (_gate)
        {
            if (_quarantine.Find(id) is { } locked)
            {
                _quarantine.Delete(locked);
                Write(locked.Sha256, locked.Name, HistoryColor.Orange, "You deleted it from Quarantine.");
                Settled(locked.Sha256);
                SaveIfChanged();
            }
        }
    }

    /// <summary>The names of the mods in the same folder that can't work without this one.</summary>
    public IReadOnlyList<string> NeededBy(string sha256)
    {
        lock (_gate)
        {
            if (!Mods.TryGetValue(sha256, out var mod))
            {
                return [];
            }

            var folders = _quarantine.All.Where(q => q.Sha256 == sha256).Select(q => q.Original)
                .Concat(_held.All.Where(h => h.Sha256 == sha256).Select(h => h.Original))
                .Concat(Files.Where(f => f.Value.Sha256 == sha256).Select(f => f.Key)).Select(Path.GetDirectoryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var others = Files.Where(f => f.Value.Sha256 != sha256 && folders.Contains(Path.GetDirectoryName(f.Key)) && Mods.ContainsKey(f.Value.Sha256)).Select(f => Mods[f.Value.Sha256].Record).ToList();
            var missing = mod.Record.Gives.Except(others.SelectMany(o => o.Gives)).ToHashSet(StringComparer.Ordinal);
            return [.. others.Where(o => o.Needs.Any(missing.Contains)).Select(o => o.Name).Distinct()];
        }
    }

    private void Choose(string sha256, Action<KnownMod, GuardSettings> choice)
    {
        lock (_gate)
        {
            if (Mods.TryGetValue(sha256, out var mod))
            {
                var settings = _settings();
                TakeBack(sha256);
                choice(mod, settings);
                _changed = true;
                Act(settings);
                SaveIfChanged();
            }
        }

        Wake();
    }

    private void Trust(KnownMod mod, GuardSettings settings)
    {
        Unlearn(mod.Record);
        Decided(mod.Record.Sha256);
        mod.Record.Trusted = Judge.TrustNow(mod.Record, settings.Scan, Now);
        mod.Accepted = true;
        mod.IsMod = true;
        _changed = true;
        Write(mod, HistoryColor.Gold, "You chose to trust it.");
        _log("trusted " + mod.Record.Name);
    }

    // ---- Minecraft

    /// <summary>The scanned mods folder that belongs to a game folder, or null when Theseus doesn't scan it.</summary>
    public string? ModsFolderOf(string gameFolder)
    {
        if (gameFolder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return _settings().ModsFolders.FirstOrDefault(f => HeldMods.Same(Path.TrimEndingDirectorySeparator(f), Path.Combine(gameFolder, "mods"))); // never opens a network folder just because a program names it
        }

        string mods = ModFile.RealFolder(Path.Combine(gameFolder, "mods"));
        return _settings().ModsFolders.FirstOrDefault(f => HeldMods.Same(ModFile.RealFolder(f), mods));
    }

    /// <summary>
    /// Minecraft is about to load the mods in this folder. Makes sure each one is still the file that was scanned, and stops
    /// the game while a new one is still being scanned.
    /// </summary>
    public StartAnswer MayStart(string modsFolder)
    {
        StartAnswer answer;
        lock (_gate)
        {
            var settings = _settings();
            _later.Remove("swap");
            FinishSwap(); // one that a power cut stopped halfway
            Look(settings, modsFolder, readAll: true);
            Act(settings);
            var pending = StillScanningIn(modsFolder, settings);
            bool comingIn = ComingInto(modsFolder);
            string key = "game:" + modsFolder;
            if (settings.BlockDuringScan && (pending.Count > 0 || comingIn))
            {
                var names = pending.Select(m => m.Record.Sha256).ToList();
                Raise(key, NoticeKind.MinecraftStopped, names, modsFolder);
                answer = new StartAnswer(false, names, TimeLeft(pending, settings), !_memory.Data.FirstScanDone && pending.Any(m => m.WasHereBefore), []);
            }
            else
            {
                TakeBack(key);
                var loaded = LoadedIn(modsFolder);
                foreach (string sha256 in loaded)
                {
                    Mods[sha256].Ran = Now;
                }

                _changed = true;
                answer = new StartAnswer(true, [], TimeSpan.Zero, false, loaded);
            }

            try
            {
                SaveIfChanged();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log("couldn't save what was found: " + ex.Message); // maybe the disk is full, and that doesn't change the answer
            }
        }

        Wake();
        return answer;
    }

    /// <summary>Minecraft was already running when Theseus started.</summary>
    /// <param name="also">Mods that aren't in the folder any more, but were when the game loaded it.</param>
    public IReadOnlyList<string> AlreadyPlaying(string modsFolder, DateTime since, IReadOnlyList<string>? also = null)
    {
        lock (_gate)
        {
            Look(_settings(), modsFolder);
            List<string> loaded = [.. LoadedIn(modsFolder).Union((also ?? []).Where(Mods.ContainsKey))];
            foreach (string sha256 in loaded)
            {
                Mods[sha256].Ran = since;
            }

            _changed = true;
            SaveIfChanged();
            return loaded;
        }
    }

    /// <summary>Minecraft closed, so mods that were in use can be secured now.</summary>
    public void GameClosed()
    {
        lock (_gate)
        {
            _later.Clear();
            _lookNow = true;
        }

        Wake();
    }

    /// <summary>"Play with this mod": lets the new mods in before their scans are done. The scans go on.</summary>
    public void PlayWith(string modsFolder)
    {
        lock (_gate)
        {
            _memory.Data.PlayAnyway.AddRange(ClosedIn(modsFolder));
        }

        AboutToPlay(modsFolder, mod => mod.LetIn = true);
    }

    // Mods that are still being written, or that another program keeps closed.
    private List<string> ClosedIn(string modsFolder) => [.. _unfinished.Concat(_cannotOpen).Distinct(StringComparer.OrdinalIgnoreCase).Where(f => IsIn(f, modsFolder) && !_memory.Data.PlayAnyway.Contains(f, StringComparer.OrdinalIgnoreCase))];

    private bool ComingInto(string modsFolder) => ClosedIn(modsFolder).Count > 0;

    /// <summary>"Play without this mod": keeps the new mods held, and stops blocking Minecraft because of them.</summary>
    public void PlayWithout(string modsFolder) => AboutToPlay(modsFolder, mod => mod.PlayWithout = !mod.WasHereBefore);

    private void AboutToPlay(string modsFolder, Action<KnownMod> choice)
    {
        lock (_gate)
        {
            var settings = _settings();
            foreach (var mod in StillScanningIn(modsFolder, settings))
            {
                choice(mod);
            }

            TakeBack("game:" + modsFolder);
            _changed = true;
            Act(settings);
            SaveIfChanged();
        }

        Wake();
    }

    /// <summary>Which of these mods are dangerous, with how many engines flag them.</summary>
    internal List<(KnownMod Mod, Decision Decision)> Dangerous(IEnumerable<string> loaded)
    {
        lock (_gate)
        {
            var settings = _settings();
            return [.. loaded.Where(Mods.ContainsKey).Select(s => (Mods[s], Decide(Mods[s], settings))).Where(x => x.Item2.Outcome == Outcome.Quarantine)];
        }
    }

    private List<string> LoadedIn(string modsFolder) =>
        [.. Files.Where(f => f.Value.Sha256.Length > 0 && IsIn(f.Key, modsFolder) && Mods.ContainsKey(f.Value.Sha256)).Select(f => f.Value.Sha256).Distinct()];

    private List<KnownMod> StillScanningIn(string modsFolder, GuardSettings settings) =>
        [.. Places(settings).Where(p => p.InMods && IsIn(p.Path, modsFolder) && p.Held is not { KeptOut: true }).Select(p => p.Mod).Distinct()
            .Where(m => m is { LetIn: false, PlayWithout: false, Accepted: false } && (!m.WasHereBefore || !_memory.Data.FirstScanDone) && StillScanning(Decide(m, settings), settings))];

    // ---- what the user gets told

    /// <summary>The user closed a notice.</summary>
    public void CloseNotice(string key)
    {
        lock (_gate)
        {
            TakeBack(key);
            SaveIfChanged();
        }
    }

    private void TakeBack(string key) => _changed |= _memory.Data.Notices.RemoveAll(n => n.Key == key) > 0;

    /// <summary>For things that aren't about a mod, such as Theseus itself.</summary>
    public void Tell(string key, NoticeKind kind, Dictionary<string, string> facts)
    {
        lock (_gate)
        {
            Raise(key, kind, [], facts: facts);
            SaveIfChanged();
        }
    }

    /// <summary>What an open notice says, or null when it isn't open.</summary>
    public Notice? Open(string key)
    {
        lock (_gate)
        {
            return _memory.Data.Notices.Find(n => n.Key == key);
        }
    }

    // The mod was restored or deleted, so there's nothing left to say about it.
    private void Settled(string sha256)
    {
        TakeBack(sha256);
        foreach (var notice in _memory.Data.Notices.Where(n => n.Mods.Remove(sha256) && n.Mods.Count == 0).ToList())
        {
            TakeBack(notice.Key);
        }

        _changed = true;
    }

    internal void Raise(string key, NoticeKind kind, IReadOnlyList<string> mods, string folder = "", bool whenMinecraftCloses = false, Dictionary<string, string>? facts = null)
    {
        lock (_gate)
        {
            var notice = new Notice { Key = key, Kind = kind, Mods = [.. mods], Folder = folder, When = Now, WhenMinecraftCloses = whenMinecraftCloses, Facts = facts ?? [] };
            _memory.Data.Notices.RemoveAll(n => n.Key == key);
            _memory.Data.Notices.Add(notice);
            _changed = true;
            _log($"notice: {kind}, {string.Join(", ", mods.Select(m => Mods.TryGetValue(m, out var known) ? known.Record.Name : "a mod").Concat(notice.Facts.Select(f => $"{f.Key}: {f.Value}")))}");
            NoticeChanged?.Invoke(notice);
        }
    }

    // Everything that was caught shares one notice for as long as the user leaves it open.
    private void TellAboutQuarantine()
    {
        const string key = "dangerous";
        var open = _memory.Data.Notices.Find(n => n.Key == key);
        var secured = _quarantine.All.Where(q => q.Stage is QuarantineStage.Kept or QuarantineStage.Proved).ToList();
        var untold = secured.Where(q => !q.Told).ToList();
        bool waiting = secured.Any(q => q.Stage == QuarantineStage.Proved);
        if (untold.Count == 0 && (open is null || open.WhenMinecraftCloses == waiting))
        {
            return;
        }

        var mods = (open?.Mods ?? []).Concat(untold.Select(q => q.Sha256)).Distinct().ToList();
        foreach (string mod in mods)
        {
            TakeBack(mod); // this one takes its place
        }

        bool ran = open?.Kind == NoticeKind.DangerousRan || untold.Any(q => q.Ran);
        Raise(key, ran ? NoticeKind.DangerousRan : NoticeKind.DangerousBlocked, mods, whenMinecraftCloses: waiting);
        SaveIfChanged();
        foreach (var mod in untold)
        {
            mod.Told = true;
        }

        _quarantine.Save();
    }

    private List<KnownMod> WaitingForVirusTotalOnly(GuardSettings settings) =>
        [.. _held.All.Where(h => !h.KeptOut && Mods.ContainsKey(h.Sha256)).Select(h => Mods[h.Sha256]).Distinct()
            .Where(m => !m.PlayWithout && Decide(m, settings) is { Outcome: Outcome.Waiting, Flags.Count: 0, WaitingFor: [ScanMethod.VirusTotal] })];

    private void TellAboutVirusTotal(GuardSettings settings)
    {
        if (_askVirusTotal.DownSince is not { } since || !settings.Scan.UseVirusTotal)
        {
            TakeBack("virustotal");
            TakeBack("key");
            _toldAboutKey = _toldItsDown = false;
            return;
        }

        if (_askVirusTotal.Trouble == Answer.BadKey && !_toldAboutKey)
        {
            _toldAboutKey = true;
            Raise("key", NoticeKind.KeyStopped, []);
        }

        if (Now - since >= DownNotice && !_toldItsDown && WaitingForVirusTotalOnly(settings) is { Count: > 0 } held)
        {
            _toldItsDown = true;
            Raise("virustotal", NoticeKind.VirusTotalDown, [.. held.Select(m => m.Record.Sha256)]);
        }
    }

    private bool _toldAboutKey, _toldItsDown;

    // "Ready to play" only comes after Minecraft was stopped for a scan.
    private void FinishStopped(GuardSettings settings)
    {
        foreach (var stopped in _memory.Data.Notices.Where(n => n.Kind == NoticeKind.MinecraftStopped).ToList())
        {
            if (StillScanningIn(stopped.Folder, settings).Count == 0 && !ComingInto(stopped.Folder))
            {
                Raise(stopped.Key, NoticeKind.ReadyToPlay, stopped.Mods, stopped.Folder);
            }
        }
    }
}
