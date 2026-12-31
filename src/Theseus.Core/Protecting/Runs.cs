using System.Globalization;
using System.Runtime.InteropServices;

namespace Theseus.Core.Protecting;

/// <summary>What the service writes down about itself, so that the next start knows how the last one ended.</summary>
public sealed class RunRecord
{
    public const string File = "run.txt", Key = "run";

    /// <summary>Which start of the PC it belongs to.</summary>
    public string Boot { get; set; } = "";
    public DateTime Started { get; set; }

    /// <summary>Why it ended, when that was meant to happen: "shutdown", "asked" or "maintenance".</summary>
    public string Ended { get; set; } = "";
    public DateTime? EndedAt { get; set; }
}

/// <summary>What the guard helper writes down when the service ended and shouldn't have.</summary>
public sealed class StopNote
{
    public const string File = "stopped.txt", Key = "stopped";

    public string Boot { get; set; } = "";
    public DateTime At { get; set; }
    public uint ExitCode { get; set; }

    /// <summary>It ended by itself, because of a mistake in it.</summary>
    public bool Crashed { get; set; }

    /// <summary>The file name of the program that ended it, when Windows could say.</summary>
    public string By { get; set; } = "";

    /// <summary>The program that started that one, which often says more.</summary>
    public string StartedBy { get; set; } = "";

    /// <summary>It didn't end, but it stood still, and the guard helper ended it.</summary>
    public bool Frozen { get; set; }

    /// <summary>It was stopped for an update that never came.</summary>
    public bool Abandoned { get; set; }
}

/// <summary>
/// Tells one start of the PC from the next, so a power cut or a restart never looks as if another program stopped Theseus.
/// Windows counts its starts, and no program can change that number.
/// </summary>
public static class Boot
{
    // KUSER_SHARED_DATA.BootId. Every program has this page at the same place, since Windows 10.
    private const long Place = 0x7FFE02C4;

    /// <summary>The number of this start of the PC.</summary>
    public static string Now { get; } = OperatingSystem.IsWindows() ? ((uint)Marshal.ReadInt32((IntPtr)Place)).ToString(CultureInfo.InvariantCulture) : "1";

    /// <summary>
    /// Whether something that started then belongs to this start of the PC. After a power cut the number can come again, so the
    /// time has to fit too. Windows may still correct its clock by a few minutes.
    /// </summary>
    public static bool IsThis(string boot, DateTime started) => boot == Now && started > DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64) - TimeSpan.FromMinutes(10);
}
