using System.Globalization;

namespace Theseus.Tests;

/// <summary>Checks for usage history.</summary>
internal static class UsageHistoryTests
{
    private static string Work = "";

    /// <summary>Runs the checks. work is a folder for test files.</summary>
    public static void Run(string work)
    {
        Work = work;
        Checks.Section("Usage history");
        QuietFirstReading();
        ProcessorPercent();
        RestartGapAndJumpBack();
        SameTwoMinutes();
        LastHourShape();
        KeepAndTheFile(work);
        OldDaysAndTheReport(work);
        FileTroubleDoesNotThrow(work);
        SeveralThreads(work);
    }

    private static void QuietFirstReading()
    {
        var history = New(out var clock);
        clock.Now = At(12, 0, 0);
        history.Add(TimeSpan.Zero, 36L * 1024 * 1024 + 1000, 4, "");
        var now = history.Now();
        Checks.That("the first reading has no processor use yet and memory in whole MB", now.Processor == 0 && now.Memory == 36);
    }

    private static void ProcessorPercent()
    {
        var history = New(out var clock);
        clock.Now = At(12, 0, 0);
        history.Add(TimeSpan.Zero, 0, 4, "");
        clock.Now = At(12, 0, 10);
        history.Add(TimeSpan.FromSeconds(2), 0, 4, "");
        Checks.That("processor use is the change divided by the time passed and by the processors", history.Now().Processor == 5);
        clock.Now = At(12, 0, 20);
        history.Add(TimeSpan.FromSeconds(2 + 100), 0, 4, "");
        Checks.That("processor use never goes over 100", history.Now().Processor == 100);
    }

    private static void RestartGapAndJumpBack()
    {
        var history = New(out var clock);
        clock.Now = At(12, 0, 0);
        history.Add(TimeSpan.FromSeconds(10), 0, 1, "");
        clock.Now = At(12, 0, 10);
        history.Add(TimeSpan.FromSeconds(1), 0, 1, "");
        Checks.That("a restart, when processor time goes down, counts as no use", history.Now().Processor == 0);
        clock.Now = At(12, 0, 10).AddMinutes(5);
        history.Add(TimeSpan.FromSeconds(1 + 15), 0, 1, "");
        Checks.That("a gap of five minutes still counts", history.Now().Processor == 5);
        clock.Now = At(12, 0, 10).AddMinutes(5).AddMinutes(6);
        history.Add(TimeSpan.FromSeconds(1 + 15 + 60), 0, 1, "");
        Checks.That("a gap of more than five minutes counts as no use", history.Now().Processor == 0);
        var threw = false;
        try
        {
            clock.Now = At(11, 0, 0);
            history.Add(TimeSpan.FromSeconds(1), Mb(4), 1, "");
            _ = history.Now();
        }
        catch
        {
            threw = true;
        }
        Checks.That("the clock jumping back does not throw", !threw && history.Now().Hour.Count == 30);
    }

    private static void SameTwoMinutes()
    {
        var history = New(out var clock);
        clock.Now = At(12, 0, 0);
        history.Add(TimeSpan.Zero, Mb(10), 1, "");
        clock.Now = At(12, 0, 10);
        history.Add(TimeSpan.FromSeconds(1), Mb(50), 1, "");
        clock.Now = At(12, 0, 30);
        history.Add(TimeSpan.FromSeconds(7), Mb(30), 1, "a scan");
        clock.Now = At(12, 0, 30);
        history.Add(TimeSpan.FromSeconds(7), Mb(1), 1, "");
        var point = history.Now().Hour[^1];
        var merged = point.When == new DateTime(2027, 1, 15, 12, 0, 0, DateTimeKind.Utc)
            && point.Processor == 23.3
            && point.Memory == 50
            && point.Cause == "a scan";
        Checks.That("readings in the same two even minutes average processor, keep the highest memory, and keep a cause", merged);
        Checks.That("the numbers shown now are the last reading, not the two-minute average", history.Now().Processor == 0 && history.Now().Memory == 1);
    }

    private static void LastHourShape()
    {
        var history = New(out var clock);
        clock.Now = At(12, 3, 30);
        history.Add(TimeSpan.Zero, Mb(8), 2, "a scan");
        var hour = history.Now().Hour;
        var end = new DateTime(2027, 1, 15, 12, 2, 0, DateTimeKind.Utc);
        var shape = hour.Count == 30
            && hour[0].When == end.AddMinutes(-58)
            && hour[29].When == end
            && hour[29].Memory == 8
            && hour[29].Cause == "a scan"
            && hour.Take(29).All(p => p.Processor == 0 && p.Memory == 0 && p.Cause == "");
        Checks.That("the last hour is thirty points, one every two minutes, oldest first, and empty minutes are zero", shape);
    }

    private static void KeepAndTheFile(string work)
    {
        var path = Path.Combine(work, "usage-keep.txt");
        var clock = new PretendClock(At(12, 0, 0));
        var history = new Theseus.Core.Protecting.UsageHistory(path, clock);
        history.Add(TimeSpan.Zero, Mb(4), 1, "");
        clock.Now = At(12, 0, 10);
        history.Add(TimeSpan.FromSeconds(1), Mb(4), 1, "a scan");
        clock.Now = At(12, 2, 0);
        history.Add(TimeSpan.FromSeconds(1), Mb(4), 1, "");
        Checks.That("with keeping off, a finished point is not written", !File.Exists(path) && history.Now().Hour.Any(p => p.Cause == "a scan"));
        history.Keep = true;
        clock.Now = At(12, 4, 0);
        history.Add(TimeSpan.FromSeconds(1), Mb(9), 1, "");
        var saved = File.Exists(path) && File.ReadAllText(path).Contains("2027-01-15T12:02:00Z", StringComparison.Ordinal);
        history.Keep = false;
        var still = history.Now().Hour.Any(p => p.Memory == 9);
        Checks.That("keeping on appends a finished point, and turning it off deletes the file but keeps the hour", saved && !File.Exists(path) && still);

        var reloadPath = Path.Combine(work, "usage-reload.txt");
        File.WriteAllText(reloadPath, "not a point\n2027-01-15T12:00:00Z 4.0 12 a scan\n2027-01-15T11:00:00Z bad\n");
        clock.Now = At(12, 2, 0);
        var reloaded = new Theseus.Core.Protecting.UsageHistory(reloadPath, clock);
        var text = reloaded.AsText();
        var file = File.ReadAllText(reloadPath);
        Checks.That("a saved point is read back and a damaged line is skipped", text.Contains("2027-01-15 12:00  4.0%  12 MB  a scan", StringComparison.Ordinal) && !file.Contains("not a point", StringComparison.Ordinal) && !text.Contains("bad", StringComparison.Ordinal));
    }

    private static void OldDaysAndTheReport(string work)
    {
        var path = Path.Combine(work, "usage-days.txt");
        var lines = new List<string> { "2027-01-07T12:00:00Z 9.0 9 old" };
        var start = new DateTime(2027, 1, 14, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 501; i++)
        {
            var when = start.AddMinutes(i * 2);
            lines.Add(when.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + " 1.0 2");
        }
        lines.Add("2027-01-14T20:00:00Z 0.0 0");
        File.WriteAllLines(path, lines);
        var clock = new PretendClock(new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var history = new Theseus.Core.Protecting.UsageHistory(path, clock);
        var report = history.AsText().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var newest = start.AddMinutes(500 * 2).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var oldest = start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var opened = report.Length == 500
            && report[0].StartsWith("2027-01-14 00:02  1.0%  2 MB", StringComparison.Ordinal)
            && report[^1].StartsWith(newest, StringComparison.Ordinal)
            && !history.AsText().Contains(oldest, StringComparison.Ordinal)
            && !File.ReadAllText(path).Contains("2027-01-07", StringComparison.Ordinal)
            && !history.AsText().Contains("2027-01-14 20:00", StringComparison.Ordinal);
        Checks.That("points older than seven days are dropped, quiet minutes are left out, and the report keeps the newest 500", opened);

        history.Keep = true;
        clock.Now = new DateTimeOffset(2027, 1, 23, 12, 0, 0, TimeSpan.Zero);
        history.Add(TimeSpan.Zero, 0, 1, "");
        Checks.That("points older than seven days are dropped again once a day", !File.ReadAllText(path).Contains("2027-01-14", StringComparison.Ordinal));
    }

    private static void FileTroubleDoesNotThrow(string work)
    {
        var path = Path.Combine(work, "usage-locked.txt");
        File.WriteAllText(path, "2027-01-15T12:00:00Z 1.0 1 a scan\n");
        var threw = false;
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            try
            {
                var history = new Theseus.Core.Protecting.UsageHistory(path, new PretendClock(At(12, 2, 0)));
                history.Keep = true;
                history.Add(TimeSpan.Zero, 0, 1, "");
                history.Keep = false;
                _ = locked.Length;
            }
            catch
            {
                threw = true;
            }
        }
        var readOnly = Path.Combine(work, "usage-readonly.txt");
        File.WriteAllText(readOnly, "keep\n");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        try
        {
            var history = new Theseus.Core.Protecting.UsageHistory(readOnly, new PretendClock(At(12, 0, 0)));
            history.Keep = false;
        }
        catch
        {
            threw = true;
        }
        foreach (string left in new[] { readOnly, path }.Where(File.Exists))
        {
            File.SetAttributes(left, FileAttributes.Normal);
            File.Delete(left);
        }

        Checks.That("a locked or protected file does not throw", !threw);
    }

    private static void SeveralThreads(string work)
    {
        var history = new Theseus.Core.Protecting.UsageHistory(Path.Combine(work, "usage-threads.txt"), new PretendClock(At(12, 0, 0)));
        var errors = 0;
        Parallel.For(0, 8, i =>
        {
            try
            {
                history.Add(TimeSpan.FromSeconds(i), Mb(i + 1), 4, i % 2 == 0 ? "" : "a scan");
                _ = history.Now();
                _ = history.AsText();
                history.Keep = i % 2 == 0;
            }
            catch
            {
                Interlocked.Increment(ref errors);
            }
        });
        Checks.That("several threads can record and read at once", errors == 0 && history.Now().Hour.Count == 30);
    }

    private static Theseus.Core.Protecting.UsageHistory New(out PretendClock clock)
    {
        clock = new PretendClock(At(12, 0, 0));
        return new Theseus.Core.Protecting.UsageHistory(Path.Combine(Work, "usage-memory-only.txt"), clock);
    }

    private static DateTimeOffset At(int hour, int minute, int second) => new(2027, 1, 15, hour, minute, second, TimeSpan.Zero);

    private static long Mb(int megabytes) => megabytes * 1024L * 1024L;
}
