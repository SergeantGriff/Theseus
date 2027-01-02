using Theseus.Core;
using Theseus.Core.Protecting;
using Theseus.Core.Storage;
using Theseus.Core.Windows;

namespace Theseus.Guard;

internal static class Program
{
    public static int Main()
    {
        if (new GuardService().Run())
        {
            return 0;
        }

        Console.Error.WriteLine("The guard helper of Theseus. Windows starts it by itself.");
        return 1;
    }
}

/// <summary>
/// Waits for the service to end. When nobody at Theseus meant it to, it starts the service again and writes down when that
/// happened and which program did it, so the user can be told. It has no equivalent in Rempart.
/// </summary>
internal sealed class GuardService() : WindowsService(Product.Guard)
{
    /// <summary>How long an update may take before Theseus is started again.</summary>
    private const int UpdateMinutes = 10;

    /// <summary>The service says every 10 seconds that it's still moving. Sleep doesn't count.</summary>
    private const int FrozenMinutes = 2;

    private readonly ManualResetEvent _stop = new(false);
    private Thread? _thread;
    private LogFile? _log;
    private KillWatch? _kills;
    private readonly AutoResetEvent _leave = new(false), _alive = new(false);
    private SealedTable<StopNote>? _note;
    private string _data = "";
    private MasterKey? _key;

    protected override void OnStart()
    {
        if (Programs.SafeMode)
        {
            End(); // so the PC can always be repaired
            return;
        }

        _data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Product.Name);
        string? problem = DataFolder.Prepare(_data);
        _log = new LogFile(Path.Combine(_data, "logs"), "guard");
        _log.Write($"guard helper {Product.Version} started, closed off: {Programs.CloseOff()}");
        if (problem is not null)
        {
            _log.Write(problem);
        }

        ServiceControl.RestartAfter(Product.Guard, 5, 10, 30);
        _thread = new Thread(Watch) { IsBackground = true, Name = "Theseus, guard" };
        _thread.Start();
    }

    protected override void OnOrder(uint order) => (order == ServiceControl.MakeRoom ? _leave : _alive).Set();

    protected override void OnEnd(EndReason reason)
    {
        _stop.Set();
        _thread?.Join(TimeSpan.FromSeconds(5));
        _kills?.Dispose();
        _log?.Write("guard helper ended: " + reason);
        _log?.Dispose();
    }

    protected override void Failed(Exception problem) => _log?.Write("a problem: " + problem);

    private bool Stopping => _stop.WaitOne(0) || Programs.ShuttingDown;

    private void Watch()
    {
        var began = DateTime.UtcNow;
        int gone = 0;
        while (!Stopping)
        {
            try
            {
                if (_kills is not { Works: true })
                {
                    _kills?.Dispose();
                    _kills = new KillWatch("Theseus-Guard", l => _log!.Write(l));
                }

                int? id = ServiceControl.ProgramOf(Product.Service);
                gone = id is null ? gone + 1 : 0;
                if (gone == 10)
                {
                    _log!.Write("the service was removed, so there's nothing left to guard");
                    End();
                    return;
                }

                if (id is > 0)
                {
                    WaitFor(id.Value);
                }
                else if (id == 0 && ShouldRun(began))
                {
                    _log!.Write("starting the service: " + ServiceControl.Start(Product.Service));
                }
            }
            catch (Exception ex)
            {
                _log!.Write("a problem: " + ex);
            }

            _stop.WaitOne(500);
        }
    }

    // The service decides whether both are locked. When the user turns Self-protection off, this one can be stopped too.
    private void FollowLock()
    {
        bool locked = ServiceControl.GetRights(Product.Guard) is not { } rights || ServiceControl.IsLocked(rights);
        if (Locked != locked)
        {
            Locked = locked;
            _log!.Write(locked ? "locked again" : "unlocked");
        }
    }

    private void WaitFor(int id)
    {
        using var service = Programs.Open(id);
        if (service.IsInvalid)
        {
            return; // it ended just now
        }

        using var ended = new ProgramWait(service);
        var moved = DateTime.UtcNow;
        WaitHandle[] news = [_stop, _leave, ended, _alive];
        int Next()
        {
            int next = WaitHandle.WaitAny(news, TimeSpan.FromMinutes(FrozenMinutes));

            // The whole PC may have stood still. Then the service gets a moment to say something too.
            return next == WaitHandle.WaitTimeout ? WaitHandle.WaitAny(news, TimeSpan.FromSeconds(15)) : next;
        }

        int what;
        while ((what = Next()) == 3)
        {
            moved = DateTime.UtcNow;
            FollowLock();
        }

        if (what == WaitHandle.WaitTimeout)
        {
            Note(new StopNote { Boot = Boot.Now, At = moved, Frozen = true });
            _log!.Write($"the service stood still for {FrozenMinutes} minutes, so it's ended and started again");
            Programs.Kill(id);
            ended.WaitOne(TimeSpan.FromSeconds(10));
            return;
        }

        if (what == 1)
        {
            Leave();
            return;
        }

        if (what != 2 || Stopping)
        {
            return;
        }

        var at = DateTime.UtcNow;
        if (Runs() is { Ended: not "" } meant)
        {
            _log!.Write("the service ended, and that was meant to happen: " + meant.Ended);
            return;
        }

        uint code = Programs.ExitCodeOf(service);
        var killer = _kills!.WhoEnded(id);
        if (Stopping)
        {
            return;
        }

        // Windows gives a program that crashed a code from this range. Programs that end others use small numbers, or -1.
        bool crashed = killer is null && code is >= 0x80000000 and not 0xFFFFFFFF;
        Note(new StopNote { Boot = Boot.Now, At = at, ExitCode = code, Crashed = crashed, By = killer?.Name ?? "", StartedBy = killer?.StartedBy ?? "" });
        _log!.Write(crashed ? $"the service crashed (0x{code:X8})" : $"the service was stopped by {killer?.Name ?? "something that Windows can't name"} (code {code})");
        if (crashed)
        {
            _stop.WaitOne(TimeSpan.FromSeconds(8)); // Windows starts it again by itself
        }
    }

    // The run record and the notes are sealed, so another program can't talk the guard out of its work.
    private RunRecord? Runs()
    {
        string file = Path.Combine(_data, RunRecord.File);
        if (!File.Exists(file))
        {
            return null; // the service has never run
        }

        _key ??= MasterKey.Open(_data);
        return SealedTable<RunRecord>.Peek(file, _key.For(RunRecord.Key)) is { } runs && Boot.IsThis(runs.Boot, runs.Started) ? runs : null;
    }

    private void Note(StopNote note)
    {
        _key ??= MasterKey.Open(_data);
        _note ??= new SealedTable<StopNote>(Path.Combine(_data, StopNote.File), _key.For(StopNote.Key));
        _note.Change(note);
    }

    private bool ShouldRun(DateTime began)
    {
        switch (Runs())
        {
            case { Ended: "" }:
                return true; // it should be running
            case { Ended: "maintenance", EndedAt: var at } when DateTime.UtcNow - at > TimeSpan.FromMinutes(UpdateMinutes):
                Note(new StopNote { Boot = Boot.Now, At = at ?? began, Abandoned = true });
                _log!.Write("it was stopped for an update that never came");
                return true;
            case { Ended: "shutdown", EndedAt: var at } when DateTime.UtcNow - at > TimeSpan.FromMinutes(2):
                return true; // the PC was going to shut down, and is still here
            case not null:
                return false; // the user stopped it, or it's being updated
            default:
                // The PC only just started. Windows starts the service itself, unless the user doesn't want that.
                return DateTime.UtcNow - began > TimeSpan.FromMinutes(1) && ServiceControl.StartsWithWindows(Product.Service);
        }
    }

    // For an update. If that never comes, Windows starts the guard again, and the guard starts Theseus.
    private void Leave()
    {
        _log!.Write("making room for an update");
        ServiceControl.RestartAfter(Product.Guard, UpdateMinutes * 60 + 5);
        End(1);
    }
}
