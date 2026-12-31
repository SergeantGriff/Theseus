using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Theseus.Core.Storage;

/// <summary>Named places where a test can stop Theseus dead, the way a power cut would.</summary>
public static class StopPoint
{
    public static Action<string>? Reached { get; set; }

    public static void Pass(string name) => Reached?.Invoke(name);
}

public static class SafeFiles
{
    /// <summary>Writes a new copy first and then swaps it in, keeping the last good one. It's never half written.</summary>
    public static void Replace(string path, byte[] data)
    {
        string next = path + ".new";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(data);
            file.Flush(flushToDisk: true);
        }

        StopPoint.Pass("save-written");
        if (File.Exists(path))
        {
            File.Replace(next, path, path + ".bak");
        }
        else
        {
            File.Move(next, path);
        }

        StopPoint.Pass("save-swapped");
    }
}

/// <summary>
/// A saved table with a seal, so a change made by anything other than Theseus is noticed. If the file is damaged, the last
/// good copy is used. Adapted from the tested prototype.
/// </summary>
public sealed class SealedTable<T> where T : class, new()
{
    private readonly string _path;
    private readonly byte[] _key;
    private readonly Lock _gate = new();

    public SealedTable(string path, byte[] key)
    {
        _path = path;
        _key = key;
        if (Read(path) is { } data)
        {
            Data = data;
        }
        else if (Read(path + ".bak") is { } saved)
        {
            // Repaired right away. Otherwise the next save would replace the good copy with the damaged one.
            Data = saved;
            Problem = $"used the saved copy of {Path.GetFileName(path)}";
            File.Delete(path);
            Save();
        }
        else
        {
            Data = new T();
            Problem = File.Exists(path) ? $"couldn't read {Path.GetFileName(path)}, so it starts fresh" : null;
        }
    }

    public T Data { get; private set; }

    /// <summary>What went wrong while opening it, for the log. Null when nothing did.</summary>
    public string? Problem { get; private set; }

    public void Save()
    {
        lock (_gate)
        {
            string body = JsonSerializer.Serialize(Data);
            SafeFiles.Replace(_path, Encoding.UTF8.GetBytes(Seal(body) + "\n" + body));
        }
    }

    private T? Read(string path)
    {
        try
        {
            string all = File.ReadAllText(path);
            if (all.Length < 66 || all[64] != '\n')
            {
                return null;
            }

            string body = all[65..];
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Seal(body)), Encoding.ASCII.GetBytes(all[..64]))
                ? JsonSerializer.Deserialize<T>(body)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private string Seal(string body) => Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(body)));
}
