using System.Runtime.Versioning;
using Theseus.Core.Windows;

namespace Theseus.Core.Protecting;

/// <param name="Name">The file name of the program that ended another one.</param>
/// <param name="StartedBy">The file name of the program that started it, or "".</param>
public sealed record Killer(string Name, string StartedBy);

/// <summary>Remembers which program ended which. Windows reports it, but only while it happens.</summary>
[SupportedOSPlatform("windows")]
public sealed class KillWatch : IDisposable
{
    private const int Most = 2000;

    private readonly EventWatch _watch;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, (string Path, int By)> _started = [];
    private readonly Queue<int> _order = [];
    private readonly Dictionary<int, Killer> _killed = [];

    public KillWatch(string name, Action<string> log) => _watch = new EventWatch(name, Happened, log, WindowsReporter.ProgramStarts, WindowsReporter.ProgramKills);

    public bool Works => _watch.Works;

    private void Happened(WindowsEvent e)
    {
        lock (_gate)
        {
            if (e.Source == WindowsReporter.ProgramStarts.Source)
            {
                // Something like taskkill is gone again by the time anyone asks who it was.
                _started[e.About] = (e.ProgramPath() ?? "", e.By);
                _order.Enqueue(e.About);
                if (_order.Count > Most)
                {
                    _started.Remove(_order.Dequeue());
                }
            }
            else if (e.About != e.By)
            {
                if (_killed.Count > Most)
                {
                    _killed.Clear();
                }

                _killed[e.About] = new Killer(NameOf(e.By), _started.TryGetValue(e.By, out var killer) ? NameOf(killer.By) : "");
            }
        }
    }

    private string NameOf(int id) => Path.GetFileName((_started.TryGetValue(id, out var known) ? known.Path : Programs.PathOf(id)) ?? "");

    /// <summary>Who ended this program, or null when no other program did, as far as Windows says.</summary>
    public Killer? WhoEnded(int id)
    {
        for (int i = 0; i < 20; i++)
        {
            lock (_gate)
            {
                if (_killed.Remove(id, out var killer))
                {
                    return killer;
                }
            }

            Thread.Sleep(25); // it's reported a few hundredths of a second later
        }

        return null;
    }

    public void Dispose() => _watch.Dispose();
}
