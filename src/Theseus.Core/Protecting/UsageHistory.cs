using System.Globalization;

namespace Theseus.Core.Protecting;

/// <summary>One two-minute reading: UTC start, percent of the PC, megabytes, and what Theseus was doing (or empty).</summary>
public sealed record UsagePoint(DateTime When, double Processor, double Memory, string Cause);

/// <summary>Last reading (one decimal, whole MB) and the last hour: 30 points, oldest first. Gaps are 0 with an empty cause.</summary>
public sealed record UsageNow(double Processor, double Memory, IReadOnlyList<UsagePoint> Hour);

/// <summary>Records Theseus's own use. Same even UTC two minutes become one point. File trouble never throws.</summary>
public sealed class UsageHistory(string file, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly List<UsagePoint> _points = Load(file, clock ?? TimeProvider.System);
    private DateTime _purged = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime.Date;
    private bool _keep, _hasLast, _open;
    private DateTime _lastWhen, _openWhen;
    private TimeSpan _lastCpu;
    private double _weighted, _weight, _nowProcessor, _nowMemory;
    private long _maxBytes;
    private string _cause = "";

    /// <summary>False writes nothing and deletes the file. The last hour stays in memory.</summary>
    public bool Keep
    {
        get { lock (_gate) { return _keep; } }
        set { lock (_gate) { _keep = value; if (!value) { Try(() => File.Delete(file)); } } }
    }

    /// <summary>Adds a reading. Processor time is the total so far and may fall after a restart.</summary>
    public void Add(TimeSpan processorTime, long memoryBytes, int processors, string cause)
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            cause ??= "";
            if (memoryBytes < 0) { memoryBytes = 0; }
            var step = 0.0;
            var weight = 0.0;
            if (_hasLast)
            {
                var elapsed = now - _lastWhen;
                var cpu = processorTime - _lastCpu;
                if (elapsed > TimeSpan.Zero && elapsed <= TimeSpan.FromMinutes(5))
                {
                    weight = elapsed.TotalSeconds;
                    if (cpu < TimeSpan.Zero || processors <= 0) { step = 0; }
                    else { step = Math.Clamp(cpu.TotalSeconds / weight / processors * 100.0, 0, 100); }
                }
            }
            _nowProcessor = Round1(step);
            _nowMemory = WholeMb(memoryBytes);
            _lastWhen = now;
            _lastCpu = processorTime;
            _hasLast = true;
            var bucket = Bucket(now);
            if (_open && bucket > _openWhen) { Finish(); }
            if (!_open) { Begin(bucket); }
            if (bucket < _openWhen) { Remember(memoryBytes, cause, 0, 0); }
            else { Remember(memoryBytes, cause, step, weight); }
            if (_purged == now.Date) { return; }
            _purged = now.Date;
            if (_points.RemoveAll(p => p.When < now.AddDays(-7)) > 0 && _keep)
            {
                Try(() => File.WriteAllLines(file, _points.ConvertAll(Line)));
            }
        }
    }

    /// <summary>The last reading, and thirty points for the last hour.</summary>
    public UsageNow Now()
    {
        lock (_gate)
        {
            var end = Bucket(_clock.GetUtcNow().UtcDateTime);
            var hour = new UsagePoint[30];
            for (var i = 0; i < 30; i++)
            {
                var when = end.AddMinutes((i - 29) * 2.0);
                hour[i] = At(when) ?? new UsagePoint(when, 0, 0, "");
            }
            return new UsageNow(_nowProcessor, _nowMemory, hour);
        }
    }

    /// <summary>Last seven days, at most 500 lines, the newest, oldest of those first. Skips minutes with nothing to tell.</summary>
    public string AsText()
    {
        lock (_gate)
        {
            var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-7);
            var rows = new List<UsagePoint>();
            foreach (var point in _points)
            {
                if (point.When >= cutoff && point.When != _openWhen && Worth(point)) { rows.Add(point); }
            }
            if (_open)
            {
                var live = Snapshot();
                if (live.When >= cutoff && Worth(live)) { rows.Add(live); }
            }
            rows.Sort(static (a, b) => a.When.CompareTo(b.When));
            if (rows.Count > 500) { rows.RemoveRange(0, rows.Count - 500); }
            var lines = new string[rows.Count];
            for (var i = 0; i < rows.Count; i++) { lines[i] = Report(rows[i]); }
            return string.Join(Environment.NewLine, lines);
        }
    }

    private void Begin(DateTime when)
    {
        _open = true; _openWhen = when; _weighted = 0; _weight = 0; _maxBytes = 0; _cause = "";
    }

    private void Remember(long bytes, string cause, double step, double weight)
    {
        if (bytes > _maxBytes) { _maxBytes = bytes; }
        if (cause.Length > 0) { _cause = cause; }
        _weighted += step * weight;
        _weight += weight;
    }

    private void Finish()
    {
        var point = Snapshot();
        _open = false;
        var index = _points.FindIndex(p => p.When == point.When);
        if (index >= 0) { _points[index] = point; }
        else { _points.Add(point); }
        if (_keep) { Try(() => File.AppendAllText(file, Line(point) + Environment.NewLine)); }
    }

    private UsagePoint Snapshot() => new(_openWhen, Round1(_weight > 0 ? _weighted / _weight : 0), WholeMb(_maxBytes), _cause);

    private UsagePoint? At(DateTime when)
    {
        if (_open && _openWhen == when) { return Snapshot(); }
        for (var i = _points.Count - 1; i >= 0; i--)
        {
            if (_points[i].When == when) { return _points[i]; }
        }
        return null;
    }
    private static List<UsagePoint> Load(string path, TimeProvider clock)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-7);
        var map = new SortedDictionary<DateTime, UsagePoint>();
        var skipped = false;
        try
        {
            if (!File.Exists(path)) { return new List<UsagePoint>(); }
            foreach (var line in File.ReadLines(path))
            {
                if (!TryParse(line, out var point) || point.When < cutoff)
                {
                    if (line.Trim().Length > 0) { skipped = true; }
                    continue;
                }
                map[point.When] = point;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new List<UsagePoint>(); }
        var list = new List<UsagePoint>(map.Values);
        if (skipped) { Try(() => File.WriteAllLines(path, list.ConvertAll(Line))); }
        return list;
    }
    private static bool TryParse(string line, out UsagePoint point)
    {
        point = new UsagePoint(default, 0, 0, "");
        var parts = line.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) { return false; }
        if (!DateTime.TryParseExact(parts[0], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when)) { return false; }
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var proc)) { return false; }
        if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var mem)) { return false; }
        point = new UsagePoint(DateTime.SpecifyKind(when, DateTimeKind.Utc), proc, mem, parts.Length == 4 ? parts[3].Trim() : "");
        return true;
    }
    private static string Line(UsagePoint point)
    {
        var text = point.When.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + " " + point.Processor.ToString("0.0", CultureInfo.InvariantCulture) + " " + point.Memory.ToString("0", CultureInfo.InvariantCulture);
        return point.Cause.Length == 0 ? text : text + " " + point.Cause;
    }
    private static string Report(UsagePoint point)
    {
        var text = FormattableString.Invariant($"{point.When:yyyy-MM-dd HH:mm}  {point.Processor:0.0}%  {point.Memory:0} MB");
        return point.Cause.Length == 0 ? text : text + "  " + point.Cause;
    }
    private static bool Worth(UsagePoint point) => point.Processor > 0 || point.Memory > 0 || point.Cause.Length > 0;
    private static double Round1(double value) => Math.Round(Math.Clamp(value, 0, 100), 1, MidpointRounding.AwayFromZero);
    private static double WholeMb(long bytes) => Math.Round(Math.Max(0, bytes) / 1048576.0, MidpointRounding.AwayFromZero);
    private static DateTime Bucket(DateTime utc) => new(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute - (utc.Minute % 2), 0, DateTimeKind.Utc);
    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
