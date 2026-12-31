using System.Diagnostics;
using Theseus.Core.Games;

namespace Theseus.Tests;

internal static class Measure
{
    public static void Run()
    {
        string java = Path.Combine(Environment.GetEnvironmentVariable("JAVA_HOME_17_X64")!, "bin", "java.exe");
        foreach (var (what, mode, every, hand) in new[]
        {
            ("ms flag 100", 0x110, 100, 0), ("1 second", 0x100, 1, 0), ("ms flag, one buffer list", 0x10000110, 100, 0), ("by hand 100", 0x100, 1, 100),
            ("by hand 100, one buffer list", 0x10000100, 1, 100), ("by hand 50, one buffer list", 0x10000100, 1, 50), ("by hand 25, one buffer list", 0x10000100, 1, 25)
        })
        {
            (JavaStarts.Mode, JavaStarts.FlushEvery, JavaStarts.FlushByHand) = (mode, every, hand);
            var late = new List<double>();
            using var me = Process.GetCurrentProcess();
            using (new JavaStarts("Theseus-Measure", id =>
            {
                using var program = new WindowsPrograms().Open(id);
                lock (late) { late.Add(program is null ? -1 : (DateTime.UtcNow - program.Started).TotalMilliseconds); }
            }, Console.WriteLine))
            {
                Thread.Sleep(1000);
                for (int i = 0; i < 15; i++)
                {
                    using var p = Process.Start(new ProcessStartInfo(java, "-version") { UseShellExecute = false, RedirectStandardError = true })!;
                    p.WaitForExit();
                    Thread.Sleep(200 + i * 13);
                }

                Thread.Sleep(3000);
                me.Refresh();
                var before = me.TotalProcessorTime;
                Thread.Sleep(5000);
                me.Refresh();
                late.Sort();
                Console.WriteLine($"MEASURE {what}: {late.Count} seen, middle {late[late.Count / 2]:0} ms, most {late[^1]:0} ms, idle cost {(me.TotalProcessorTime - before).TotalMilliseconds / 50 / Environment.ProcessorCount:0.000}% | {string.Join(" ", late.Select(l => l.ToString("0")))}");
            }
        }
    }
}
