using System.Net;
using System.Text;

namespace Theseus.Tests;

/// <summary>Counts what passed and what failed. No test library, so the tests also run where nothing can be downloaded.</summary>
internal static class Checks
{
    public static int Passed { get; private set; }
    public static List<string> Failures { get; } = [];

    public static void Section(string name) => Console.WriteLine($"\n{name}");

    public static bool That(string what, bool ok, string note = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}{(ok || note.Length == 0 ? "" : "  -> " + note)}");
        if (ok)
        {
            Passed++;
        }
        else
        {
            Failures.Add(what + (note.Length == 0 ? "" : " -> " + note));
        }

        return ok;
    }
}

/// <summary>A pretend internet, so no test ever goes online. It remembers every question.</summary>
internal sealed class PretendInternet(Func<HttpRequestMessage, (int Code, string Body)> answer) : HttpMessageHandler
{
    public List<(string Address, string Body)> Asked { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Asked.Add((request.RequestUri!.ToString(), body));
        var (code, text) = answer(request);
        return code == 0 ? throw new HttpRequestException("no answer") : new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

/// <summary>A clock that jumps ahead whenever something wants to wait, so tests never do.</summary>
internal sealed class PretendClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public TimeSpan Waited { get; private set; }

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime > TimeSpan.Zero)
        {
            Now += dueTime;
            Waited += dueTime;
        }

        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new Done();
    }

    private sealed class Done : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
