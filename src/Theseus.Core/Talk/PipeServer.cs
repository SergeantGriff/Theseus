using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Theseus.Core.Windows;

namespace Theseus.Core.Talk;

/// <summary>Who's asking.</summary>
[SupportedOSPlatform("windows")]
public sealed class Caller : IDisposable
{
    internal Caller(NamedPipeServerStream pipe, SafeProcessHandle program, int id, string path)
    {
        Pipe = pipe;
        Program = program;
        Id = id;
        Path = path;
    }

    internal NamedPipeServerStream Pipe { get; }
    internal SafeProcessHandle Program { get; }
    internal SemaphoreSlim Turn { get; } = new(1, 1);
    internal DateTime ApprovedUntil { get; set; }
    internal DateTime AskedForApproval { get; set; }

    public int Id { get; }

    /// <summary>The path of the program's file.</summary>
    public string Path { get; }

    /// <summary>Windows gave it administrator rights, after asking the user.</summary>
    public bool Elevated => IsElevated(Program);

    internal Func<SafeProcessHandle, bool> IsElevated { get; init; } = Programs.IsElevated;

    public void Dispose()
    {
        Pipe.Dispose();
        Program.Dispose();
    }
}

/// <summary>What the channel needs from the service.</summary>
[SupportedOSPlatform("windows")]
public sealed record PipeRules
{
    public string Channel { get; init; } = Message.Channel;

    /// <summary>The only programs that are listened to, by full path.</summary>
    public required IReadOnlyList<string> Trusted { get; init; }

    /// <summary>The Windows number (SID) of the only user who is listened to. Others need administrator rights. Empty is everyone.</summary>
    public Func<string> Owner { get; init; } = () => "";

    /// <summary>The path of the service's own program. Another one that answers in its place is an impostor.</summary>
    public required string Own { get; init; }

    /// <summary>The folder where all of Theseus's code is.</summary>
    public required string Folder { get; init; }

    /// <summary>Whether a request lowers the protection, so Windows has to ask the user first.</summary>
    public required Func<string, JsonElement?, bool> NeedsApproval { get; init; }

    /// <summary>Does what's asked, and returns the answer.</summary>
    public required Func<Caller, string, JsonElement?, object?> Do { get; init; }

    /// <summary>Something tried to pass for Theseus. Gets what happened, and the program.</summary>
    public required Action<string, string> Attack { get; init; }

    public required Action<string> Log { get; init; }
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Whether a program has administrator rights. Only tests change it.</summary>
    public Func<SafeProcessHandle, bool> IsElevated { get; init; } = Programs.IsElevated;
}

/// <summary>
/// The local channel between the service and the window. Only Theseus's own programs are listened to, and a request that
/// lowers the protection also needs a yes that the user gave to Windows itself. Adapted from Rempart's PipeServer.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PipeServer : IDisposable
{
    /// <summary>How long one yes lasts.</summary>
    public static readonly TimeSpan ApprovalLasts = TimeSpan.FromMinutes(10);

    private readonly PipeRules _rules;
    private readonly ConcurrentDictionary<Caller, byte> _callers = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _waiting;
    private HashSet<string> _refused = [];
    private DateTime _refusedAt;

    public PipeServer(PipeRules rules)
    {
        _rules = rules;
        _waiting = Task.Run(Wait);
    }

    /// <summary>How many Theseus programs are connected.</summary>
    public int Connected => _callers.Count;

    /// <summary>The numbers of the connected programs.</summary>
    public IReadOnlyList<int> Callers => [.. _callers.Keys.Select(c => c.Id)];

    private DateTime Now => _rules.Clock.GetUtcNow().UtcDateTime;

    private NamedPipeServerStream Open(bool first)
    {
        var rights = new PipeSecurity();
        void Rule(WellKnownSidType who, PipeAccessRights what, AccessControlType kind) => rights.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(who, null), what, kind));
        Rule(WellKnownSidType.NetworkSid, PipeAccessRights.FullControl, AccessControlType.Deny);
        Rule(WellKnownSidType.LocalSystemSid, PipeAccessRights.FullControl, AccessControlType.Allow);
        Rule(WellKnownSidType.AuthenticatedUserSid, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow);
        using (var identity = WindowsIdentity.GetCurrent())
        {
            rights.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        }

        return NamedPipeServerStreamAcl.Create(_rules.Channel, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0), 1 << 16, 1 << 16, rights);
    }

    // There's always a free place open before the last one is given away. Otherwise another program could take the channel's
    // name and tell the window that everything is fine.
    private async Task Wait()
    {
        NamedPipeServerStream? next = null;
        bool open = false;
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = next ?? Open(first: !open);
                open = true;
                next = null;
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                next = Open(first: false);
                if (Check(pipe, out bool leaves) is not { } caller)
                {
                    if (!leaves)
                    {
                        await pipe.DisposeAsync().ConfigureAwait(false);
                    }

                    continue;
                }

                _callers[caller] = 0;
                _ = Task.Run(() => Listen(caller));
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch (Exception ex) when (!open && ex is UnauthorizedAccessException or IOException)
            {
                pipe?.Dispose();
                Unmask();
                await Pause(2000).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                _rules.Log("the channel had a problem: " + ex.Message);
                await Pause(500).ConfigureAwait(false);
            }
        }

        next?.Dispose();
    }

    private async Task Pause(int milliseconds)
    {
        try
        {
            await Task.Delay(milliseconds, _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // It's over.
        }
    }

    // Nobody waits for this. The other side might be a program that stands still on purpose.
    private static async Task SayGoodbye(NamedPipeServerStream pipe)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                using var limit = new CancellationTokenSource(2000);
                await Message.Write(pipe, new Message { T = "evt", Cmd = Commands.OtherUser }, limit.Token).ConfigureAwait(false);
                await Task.Delay(2000).ConfigureAwait(false); // time to read it
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                // It's gone already.
            }
        }
    }

    /// <param name="leaves">It gets one more message, and is closed after that.</param>
    private Caller? Check(NamedPipeServerStream pipe, out bool leaves)
    {
        leaves = false;
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int id))
        {
            return null;
        }

        var program = Programs.Open(id);
        string? path = program.IsInvalid ? null : Programs.PathOf(program);
        if (path is null || !_rules.Trusted.Contains(path, StringComparer.OrdinalIgnoreCase) || !IsItself(id))
        {
            Refused($"refused {path ?? "a program that can't be checked"} on the channel");
            program.Dispose();
            return null;
        }

        // Another user of this PC has the same window, but the mods and the choices aren't theirs.
        if (_rules.Owner() is { Length: > 0 } owner && Programs.UserOf(program) != owner && !_rules.IsElevated(program))
        {
            Refused("refused the window of another user of this PC");
            program.Dispose();
            _ = SayGoodbye(pipe);
            leaves = true;
            return null;
        }

        return new Caller(pipe, program, id, path) { IsElevated = _rules.IsElevated };
    }

    // A program that tries over and over can't fill the log.
    private void Refused(string what)
    {
        if ((Now - _refusedAt).Duration() > TimeSpan.FromMinutes(1))
        {
            (_refused, _refusedAt) = ([], Now);
        }

        if (_refused.Count < 5 && _refused.Add(what))
        {
            _rules.Log(what);
        }
    }

    // Checked when it connects, and again before anything that lowers the protection.
    private bool IsItself(int id)
    {
        if (Programs.ForeignCode(id, _rules.Folder) is not { } foreign)
        {
            return true;
        }

        _rules.Attack("another program added its code to the window of Theseus, so that window isn't listened to", foreign);
        return false;
    }

    // Another program took the channel's name before Theseus.
    private void Unmask()
    {
        try
        {
            using var probe = new NamedPipeClientStream(".", _rules.Channel, PipeDirection.InOut);
            probe.Connect(500);
            string? path = GetNamedPipeServerProcessId(probe.SafePipeHandle, out int id) ? Programs.PathOf(id) : null;
            if (path is null || !path.Equals(_rules.Own, StringComparison.OrdinalIgnoreCase))
            {
                _rules.Attack("another program passes for the Theseus service", path ?? "a program that can't be checked");
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            _rules.Log("the channel's name is taken: " + ex.Message);
        }
    }

    private async Task Listen(Caller caller)
    {
        try
        {
            while (!_stop.IsCancellationRequested && await Message.Read(caller.Pipe, _stop.Token).ConfigureAwait(false) is { } message)
            {
                if (message.T == "req")
                {
                    _ = Task.Run(() => Answer(caller, message));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or JsonException or InvalidDataException)
        {
            // It's gone, or it doesn't talk like Theseus does.
        }
        finally
        {
            _callers.TryRemove(caller, out _);
            caller.Dispose();
        }
    }

    private async Task Answer(Caller caller, Message message)
    {
        var answer = new Message { T = "res", Id = message.Id, Cmd = message.Cmd };
        try
        {
            answer.Data = Message.Pack(Do(caller, message));
        }
        catch (Exception ex)
        {
            answer.Ok = false;
            answer.Err = ex.Message;
            if (ex.Message != Commands.NeedsApproval)
            {
                _rules.Log($"{message.Cmd} didn't work: {ex.Message}");
            }
        }

        await Send(caller, answer).ConfigureAwait(false);
    }

    private object? Do(Caller caller, Message message)
    {
        if (message.Cmd == Commands.Approve)
        {
            // From "Theseus.exe --approve", which Windows only starts after the user said yes. It counts for the window that
            // asked just now, and for nothing else.
            if (!caller.Elevated)
            {
                throw new InvalidOperationException("Windows has to ask first.");
            }

            int window = Message.Unpack<Approval>(message.Data)?.Window ?? 0;
            var asked = _callers.Keys.Where(c => c.Id == window && Now - c.AskedForApproval < TimeSpan.FromMinutes(5)).ToList();
            asked.ForEach(c => c.ApprovedUntil = Now + ApprovalLasts);
            return asked.Count > 0;
        }

        if (_rules.NeedsApproval(message.Cmd, message.Data))
        {
            if (!IsItself(caller.Id))
            {
                throw new InvalidOperationException("Another program added its code to this window.");
            }

            if (Now > caller.ApprovedUntil && !caller.Elevated)
            {
                caller.AskedForApproval = Now;
                throw new InvalidOperationException(Commands.NeedsApproval);
            }
        }

        return _rules.Do(caller, message.Cmd, message.Data);
    }

    /// <summary>Tells every window something.</summary>
    public void Tell(string what, object? data)
    {
        if (_callers.IsEmpty)
        {
            return;
        }

        var message = new Message { T = "evt", Cmd = what, Data = Message.Pack(data) };
        foreach (var caller in _callers.Keys)
        {
            _ = Send(caller, message);
        }
    }

    private async Task Send(Caller caller, Message message)
    {
        try
        {
            await caller.Turn.WaitAsync(_stop.Token).ConfigureAwait(false);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                await Message.Write(caller.Pipe, message, limit.Token).ConfigureAwait(false);
            }
            finally
            {
                caller.Turn.Release();
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            await caller.Pipe.DisposeAsync().ConfigureAwait(false); // the listening side cleans up
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        foreach (var caller in _callers.Keys)
        {
            caller.Pipe.Dispose();
        }

        _ = _waiting.Wait(TimeSpan.FromSeconds(3));
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);
}
