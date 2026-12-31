using System.Runtime.Versioning;
using Theseus.Core.Windows;

namespace Theseus.Core.Games;

/// <summary>Hears about every java.exe and javaw.exe that starts, about 20 thousandths of a second later.</summary>
[SupportedOSPlatform("windows")]
public sealed class JavaStarts(string name, Action<int> started, Action<string> log) : IDisposable
{
    private readonly EventWatch _watch = new(name, e =>
    {
        if (IsJava(e))
        {
            started(e.About);
        }
    }, log, WindowsReporter.ProgramStarts);

    /// <summary>False when Windows stopped reporting. Then it has to be started again.</summary>
    public bool Works => _watch.Works;

    private static bool IsJava(WindowsEvent e) =>
        e.ProgramPath() is { } path && (path.EndsWith("\\java.exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith("\\javaw.exe", StringComparison.OrdinalIgnoreCase));

    public void Dispose() => _watch.Dispose();
}
