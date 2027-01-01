using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Theseus.Core.Windows;

/// <summary>How busy the whole PC is, between one look and the next.</summary>
[SupportedOSPlatform("windows")]
public sealed class PcLoad
{
    private (long Idle, long All)? _last;

    /// <summary>From 0 to 1. The first time it's 0.</summary>
    public double Look()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
        {
            return 0;
        }

        long all = kernel + user; // Windows counts the idle time in "kernel" too
        double load = _last is { } last && all > last.All ? 1 - ((idle - last.Idle) / (double)(all - last.All)) : 0;
        _last = (idle, all);
        return Math.Clamp(load, 0, 1);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
