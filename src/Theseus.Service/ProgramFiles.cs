using System.IO.Compression;
using System.Security.Cryptography;
using Theseus.Core;
using Theseus.Core.Storage;

namespace Theseus.Service;

/// <summary>The fingerprints of every file of this version of Theseus.</summary>
public sealed class FileList
{
    public string Version { get; set; } = "";

    /// <summary>By name inside the Theseus folder.</summary>
    public Dictionary<string, string> Files { get; set; } = [];
}

/// <summary>
/// Keeps Theseus's own files the way they were installed. While the service runs, it holds every one of them open, so Windows
/// lets nobody change or delete them. It also keeps a spare copy, and puts back any file that was changed while it was off.
/// </summary>
public sealed class ProgramFiles : IDisposable
{
    private readonly string _folder, _spare;
    private readonly SealedTable<FileList> _list;
    private readonly Action<string> _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FileStream> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _repairs = new(StringComparer.OrdinalIgnoreCase);

    public ProgramFiles(string programFolder, string dataFolder, MasterKey key, Action<string> log)
    {
        _folder = programFolder;
        _spare = Path.Combine(dataFolder, "spare.zip");
        _log = log;
        _list = new SealedTable<FileList>(Path.Combine(dataFolder, "program.txt"), key.For("program files"));
    }

    public int Count => _list.Data.Files.Count;

    /// <summary>This version was just installed.</summary>
    public bool IsNew => _list.Data.Version != Product.Version || !File.Exists(_spare);

    /// <summary>
    /// Checks every file against its fingerprint and repairs what's different. The first time a version runs, it takes the
    /// fingerprints and makes the spare copy. Returns the names of the files that were put back.
    /// </summary>
    public IReadOnlyList<string> Check()
    {
        lock (_gate)
        {
            if (IsNew)
            {
                Learn();
                return [];
            }

            var bad = _list.Data.Files.Where(f => PrintOf(Path.Combine(_folder, f.Key)) != f.Value).Select(f => f.Key).ToList();
            return bad.Count == 0 ? [] : Repair(bad);
        }
    }

    private void Learn()
    {
        var files = new Dictionary<string, string>();
        string next = _spare + ".new";
        File.Delete(next);
        using (var file = new FileStream(next, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string path in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
                {
                    string name = Path.GetRelativePath(_folder, path);
                    using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var to = zip.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Fastest).Open();
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var part = new byte[1 << 17];
                    int n;
                    while ((n = from.Read(part)) > 0)
                    {
                        hash.AppendData(part, 0, n);
                        to.Write(part, 0, n);
                    }

                    files[name] = Convert.ToHexStringLower(hash.GetHashAndReset());
                }
            }

            file.Flush(flushToDisk: true);
        }

        File.Move(next, _spare, overwrite: true);
        _list.Change(new FileList { Version = Product.Version, Files = files }, bothCopies: true);
        _log($"made a spare copy of the {files.Count} files of version {Product.Version}");
    }

    private List<string> Repair(List<string> bad)
    {
        var done = new List<string>();
        using var zip = ZipFile.OpenRead(_spare);
        foreach (string name in bad)
        {
            // Something that keeps changing the same file, such as another security program, isn't fought forever.
            _repairs[name] = _repairs.GetValueOrDefault(name) + 1;
            if (_repairs[name] > 5)
            {
                continue;
            }

            string path = Path.Combine(_folder, name), next = path + ".new";
            try
            {
                var entry = zip.GetEntry(name.Replace('\\', '/')) ?? throw new InvalidDataException("the spare copy doesn't have it");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var from = entry.Open())
                using (var to = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    from.CopyTo(to);
                    to.Flush(flushToDisk: true);
                }

                if (PrintOf(next) != _list.Data.Files[name])
                {
                    throw new InvalidDataException("the spare copy is damaged too");
                }

                if (_held.Remove(name, out var held))
                {
                    held.Dispose();
                }

                if (File.Exists(path))
                {
                    string aside = path + ".changed-" + Guid.NewGuid().ToString("N")[..6];
                    File.Move(path, aside); // Windows allows this even while the file is in use
                    TryDelete(aside);
                }

                File.Move(next, path);
                done.Add(name);
                _log($"put back {name}, which was changed or missing");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                TryDelete(next);
                _log($"couldn't put back {name}: {ex.Message}");
            }
        }

        return done;
    }

    /// <summary>Holds every file open. Reading them stays possible for everyone.</summary>
    public void Hold()
    {
        lock (_gate)
        {
            foreach (string name in _list.Data.Files.Keys.Where(n => !_held.ContainsKey(n)))
            {
                try
                {
                    _held[name] = new FileStream(Path.Combine(_folder, name), FileMode.Open, FileAccess.Read, FileShare.Read, 1);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log($"can't hold {name}: {ex.Message}");
                }
            }
        }
    }

    public void LetGo()
    {
        lock (_gate)
        {
            foreach (var file in _held.Values)
            {
                file.Dispose();
            }

            _held.Clear();
        }
    }

    /// <summary>A quick look whether one of them is gone after all.</summary>
    public bool AllThere() => _list.Data.Files.Keys.All(n => File.Exists(Path.Combine(_folder, n)));

    private static string? PrintOf(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexStringLower(SHA256.HashData(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use. The next install or uninstall removes it.
        }
    }

    public void Dispose() => LetGo();
}
