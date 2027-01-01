using System.Buffers.Binary;
using System.Security.Cryptography;
using Theseus.Core.Scanning;
using Theseus.Core.Storage;

namespace Theseus.Core.Guarding;

/// <summary>A quarantined mod, and the shape of its code.</summary>
public sealed class DnaSample
{
    public string Sha256 { get; set; } = "";
    public string Name { get; set; } = "";
    public byte[] Shapes { get; set; } = [];
}

public sealed class DnaList
{
    public List<DnaSample> Samples { get; set; } = [];
}

// What Theseus learns from the mods it has seen: what earlier versions could do, what quarantined mods look like, and which
// scanning rules are wrong about the user's own mods.
public sealed partial class ModKeeper
{
    /// <summary>From here on, two mods are probably the same one. Tested on real mods.</summary>
    private const double SameMod = 0.3;

    /// <summary>With less than this, there's too little to compare.</summary>
    private const int FewestShapes = 8;
    private const int MostSamples = 200;

    private readonly SealedTable<DnaList> _dna;
    private readonly string _shapes;
    private readonly byte[] _shapesKey;
    private HashSet<string> _onTrial = [];

    // ---- the update check

    /// <summary>What an update can do that no version the user had could do. Null when it isn't an update, or nothing is new.</summary>
    private NewAbilities? FindNew(KnownMod mod, ScanRecord record)
    {
        if (mod.WasHereBefore || mod.Accepted || record.Read != ReadState.Read || record.Abilities is null)
        {
            return null;
        }

        var earlier = Mods.Values.Where(m => m != mod && m is { IsMod: true, Record: { Read: ReadState.Read, Abilities: not null } } && (m.WasHereBefore || m.Accepted)
            && m.Record.ModIds.Intersect(record.ModIds).Any() && !_quarantine.Has(m.Record.Sha256)).OrderByDescending(m => m.Scanned ?? default).Select(m => m.Record).ToList();
        if (earlier.Count == 0)
        {
            return null;
        }

        var own = record.Abilities.Except(earlier.SelectMany(e => e.Abilities!)).ToList();

        // A library can be new to this mod and still be one that the user's other mods use too.
        var known = Mods.Values.Where(m => m != mod && (m.WasHereBefore || m.Accepted) && !_quarantine.Has(m.Record.Sha256)).SelectMany(m => m.Record.Libraries).Select(l => l.Print).ToHashSet(StringComparer.Ordinal);
        var could = earlier.SelectMany(e => e.Abilities!.Concat(e.Libraries.SelectMany(l => l.Abilities))).ToHashSet(StringComparer.Ordinal);
        var libraries = record.Libraries.Where(l => !known.Contains(l.Print)).Select(l => l with { Abilities = [.. l.Abilities.Where(a => !could.Contains(a))] }).Where(l => l.Abilities.Count > 0).ToList();
        return own.Count + libraries.Count == 0 ? null
            : new NewAbilities(own, [.. record.Hosts.Except(earlier.SelectMany(e => e.Hosts))], earlier[0].Version) { Libraries = libraries };
    }

    // An update can be read before the version it replaces. During the very first scan it can even be let in before that, and then
    // it comes out again.
    private void CompareUpdates(ScanRecord earlier)
    {
        if (!_memory.Data.FirstScanDone)
        {
            foreach (var mod in Mods.Values.Where(m => m is { WasHereBefore: false, Accepted: true, Record: { New: null, Trusted: null } } && m.Record.ModIds.Intersect(earlier.ModIds).Any()))
            {
                mod.Accepted = false;
                mod.Record.New = FindNew(mod, mod.Record);
                mod.Accepted = mod.Record.New is null;
            }
        }

        foreach (var mod in Mods.Values.Where(m => m.Record is { New: null, Trusted: null } && m.Record.ModIds.Intersect(earlier.ModIds).Any()))
        {
            mod.Record.New = FindNew(mod, mod.Record);
        }
    }

    private static Dictionary<string, string> Explain(ScanRecord record) => new()
    {
        ["Version"] = record.Version,
        ["Before"] = record.New!.Before,
        ["New"] = string.Join(", ", record.New.Abilities),
        ["Connects"] = string.Join(", ", record.New.Hosts),
        ["Libraries"] = string.Join("; ", record.New.Libraries.Select(l => $"{l.Name}: {string.Join(", ", l.Abilities)}"))
    };

    // ---- Mod DNA

    private string ShapesOf(string sha256) => Path.Combine(_shapes, sha256);

    private void SaveShapes(ScanRecord record)
    {
        if (record.Shapes.Length == 0)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(ShapesOf(record.Sha256), [.. HMACSHA256.HashData(_shapesKey, record.Shapes), .. record.Shapes]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"couldn't save the shape of {record.Name}: {ex.Message}"); // the scan itself still counts
        }
    }

    private byte[] LoadShapes(string sha256)
    {
        string file = ShapesOf(sha256);
        if (!File.Exists(file))
        {
            return [];
        }

        byte[] all = File.ReadAllBytes(file);
        return all.Length > 32 && CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_shapesKey, all.AsSpan(32)), all.AsSpan(0, 32)) ? all[32..] : [];
    }

    private static HashSet<ulong> Read(byte[] shapes)
    {
        var all = new HashSet<ulong>(shapes.Length / 8);
        for (int at = 0; at + 8 <= shapes.Length; at += 8)
        {
            all.Add(BinaryPrimitives.ReadUInt64BigEndian(shapes.AsSpan(at)));
        }

        return all;
    }

    private void Learn(KnownMod mod)
    {
        string sha256 = mod.Record.Sha256;
        var samples = _dna.Data.Samples;
        if (samples.Exists(s => s.Sha256 == sha256) || LoadShapes(sha256) is not { Length: >= FewestShapes * 8 } shapes)
        {
            return;
        }

        samples.Add(new DnaSample { Sha256 = sha256, Name = mod.Record.Name, Shapes = shapes });
        if (samples.Count > MostSamples)
        {
            samples.RemoveAt(0);
        }

        _dna.Save();
        _log($"learned what the code of {mod.Record.Name} looks like");
    }

    // The user trusts it, so looking like it isn't a clue any more.
    private void Unlearn(ScanRecord record)
    {
        if (_dna.Data.Samples.RemoveAll(s => s.Sha256 == record.Sha256) == 0)
        {
            return;
        }

        _dna.Save();
        foreach (var mod in Mods.Values.Where(m => m.Record.LooksLike == record.Name && !_dna.Data.Samples.Exists(s => s.Name == record.Name)))
        {
            mod.Record.LooksLike = "";
        }
    }

    /// <summary>The name of the quarantined mod that this code looks like, or nothing.</summary>
    private string LooksLike(ScanRecord record)
    {
        if (_dna.Data.Samples.Count == 0 || record.Shapes.Length == 0)
        {
            return "";
        }

        // Code that's also in the user's clean mods says nothing. That's taken away now, because those can have come later.
        var clean = new HashSet<ulong>();
        foreach (var mod in Mods.Values.Where(m => m.Record.Sha256 != record.Sha256 && (m.WasHereBefore || m.Accepted) && m.Record.LooksLike.Length == 0 && !_quarantine.Has(m.Record.Sha256)))
        {
            clean.UnionWith(Read(LoadShapes(mod.Record.Sha256)));
        }

        var own = Read(record.Shapes);
        string best = "";
        double most = 0;
        foreach (var sample in _dna.Data.Samples.Where(s => s.Sha256 != record.Sha256))
        {
            var typical = Read(sample.Shapes);
            typical.ExceptWith(clean);
            double same = typical.Count < FewestShapes ? 0 : typical.Count(own.Contains) / (double)typical.Count;
            if (same >= SameMod && same > most)
            {
                (best, most) = (sample.Name, same);
            }
        }

        if (best.Length > 0)
        {
            _log($"{most:P0} of the code of {best} is also in {record.Name}");
        }

        return best;
    }

    // ---- the rule trial

    // The rules changed, so they first run on the mods that were fine with the old ones. New mods wait for that.
    private void StartTrial(GuardSettings settings)
    {
        if (!settings.Scan.UseTheseusScanner)
        {
            return;
        }

        string now;
        try
        {
            now = _reader.RulesVersion;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // a file is being repaired
        }

        string before = _memory.Data.RulesVersion;
        if (now == before)
        {
            return;
        }

        _memory.Data.RulesVersion = now;
        _changed = true;
        if (before.Length == 0)
        {
            return; // just installed
        }

        int count = 0;
        foreach (var mod in Mods.Values.Where(m => m is { IsMod: true, Record.Read: ReadState.Read } && m.Record.Sha512 != Link && (WasFine(m.Record.OwnFlags) || _memory.Data.Trial.Values.Any(t => t.Contains(m.Record.Sha256))) && HasPlace(m)))
        {
            mod.ReadAgain = mod.OnTrial = true;
            count++;
        }

        _log($"the scanning rules changed, so they're tried on {count} mods that were fine first");
    }

    private static bool WasFine(List<Flag> flags) => !flags.Exists(f => f.Serious);

    // The same file, read again. Only the rules can make a difference.
    private void Tried(KnownMod mod, List<Flag> before, List<Flag> after)
    {
        bool wasFine = WasFine(before) || _memory.Data.Trial.Values.Any(t => t.Contains(mod.Record.Sha256));
        Decided(mod.Record.Sha256); // what the last rules said about it doesn't count any more
        if (wasFine && !WasFine(after))
        {
            foreach (string rule in after.Where(f => f.Serious).SelectMany(f => f.Rules ?? []).Distinct())
            {
                if (!_memory.Data.Trial.TryGetValue(rule, out var mods))
                {
                    _memory.Data.Trial[rule] = mods = [];
                }

                if (!mods.Contains(mod.Record.Sha256))
                {
                    mods.Add(mod.Record.Sha256);
                    _log($"the rule {rule} suddenly flags {mod.Record.Name}, so it can only warn for now");
                }
            }

            _onTrial = [.. _memory.Data.Trial.Keys];
        }
    }

    // The user decided about this mod, or it's gone. A rule with no open question is a normal rule again.
    private void Decided(string sha256)
    {
        foreach (var (rule, mods) in _memory.Data.Trial.ToList())
        {
            if (mods.Remove(sha256))
            {
                _changed = true;
                if (mods.Count == 0)
                {
                    _memory.Data.Trial.Remove(rule);
                    _log($"the rule {rule} counts fully again");
                }
            }
        }

        _onTrial = [.. _memory.Data.Trial.Keys];
    }

    private void EndTrials()
    {
        foreach (string gone in _memory.Data.Trial.Values.SelectMany(m => m).Distinct().Where(s => !Mods.TryGetValue(s, out var mod) || !HasPlace(mod)).ToList())
        {
            Decided(gone);
        }
    }
}
