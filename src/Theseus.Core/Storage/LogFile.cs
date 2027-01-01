using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Theseus.Core.Storage;

/// <summary>
/// What Theseus did, one line at a time. A thread of its own writes it, so the disk never slows anything down, and nothing is
/// ever written with somebody else's rights. The logs stay on this PC.
/// </summary>
public sealed class LogFile : IDisposable
{
    private const int KeepDays = 30;
    private const long MostBytes = 10 << 20;

    private readonly string _folder, _name;
    private readonly BlockingCollection<string> _lines = new(10000);
    private readonly Thread _thread;
    private readonly TimeProvider _clock;

    /// <summary>The user can switch logs off.</summary>
    public bool Keep { get; set; } = true;

    public LogFile(string folder, string name, TimeProvider? clock = null)
    {
        _folder = folder;
        _name = name;
        _clock = clock ?? TimeProvider.System;
        Directory.CreateDirectory(folder);
        _thread = new Thread(WriteAll) { IsBackground = true, Name = "Theseus, log" };
        _thread.Start();
    }

    public void Write(string line)
    {
        if (Keep && !_lines.IsAddingCompleted)
        {
            _ = _lines.TryAdd($"{_clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {line.ReplaceLineEndings(" | ")}\r\n");
        }
    }

    private void WriteAll()
    {
        string day = "";
        foreach (string first in _lines.GetConsumingEnumerable())
        {
            var text = new StringBuilder(first);
            while (_lines.TryTake(out string? next))
            {
                text.Append(next);
            }

            try
            {
                string today = _clock.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (today != day)
                {
                    day = today;
                    DeleteOld();
                }

                var file = new FileInfo(Path.Combine(_folder, $"{_name}-{day}.log"));
                if (!file.Exists || file.Length < MostBytes)
                {
                    File.AppendAllText(file.FullName, text.ToString());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A full disk must never stop Theseus.
            }
        }
    }

    /// <summary>"Delete all logs now".</summary>
    public void DeleteAll()
    {
        foreach (var file in new DirectoryInfo(_folder).GetFiles("*.log"))
        {
            try
            {
                file.Delete();
            }
            catch (IOException)
            {
                // The guard helper is writing in its own one right now.
            }
        }
    }

    /// <summary>The last lines of today's and yesterday's logs, for a report.</summary>
    public IReadOnlyList<string> Last(int most)
    {
        var lines = new List<string>();
        foreach (var file in new DirectoryInfo(_folder).GetFiles("*.log").OrderBy(f => f.LastWriteTimeUtc).TakeLast(4))
        {
            try
            {
                using var read = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                lines.AddRange(read.ReadToEnd().Split("\r\n", StringSplitOptions.RemoveEmptyEntries));
            }
            catch (IOException)
            {
                // Just deleted.
            }
        }

        return [.. lines.Order(StringComparer.Ordinal).TakeLast(most)];
    }

    private void DeleteOld()
    {
        foreach (var old in new DirectoryInfo(_folder).GetFiles("*.log").Where(f => _clock.GetUtcNow().UtcDateTime - f.LastWriteTimeUtc > TimeSpan.FromDays(KeepDays)))
        {
            old.Delete();
        }
    }

    public void Dispose()
    {
        _lines.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(5));
    }
}
