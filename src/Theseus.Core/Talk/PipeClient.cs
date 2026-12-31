using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using Theseus.Core.Windows;

namespace Theseus.Core.Talk;

/// <summary>The window's side of the channel. It connects again by itself. Adapted from Rempart's ServiceClient.</summary>
/// <param name="service">The path of the real service. Nothing else is believed.</param>
[SupportedOSPlatform("windows")]
public sealed class PipeClient(string service, string channel = Message.Channel) : IDisposable
{
    private readonly ConcurrentDictionary<int, TaskCompletionSource<Message>> _waiting = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private NamedPipeClientStream? _pipe;
    private int _last;

    public bool Connected { get; private set; }

    public event Action<bool>? ConnectionChanged;

    /// <summary>Something the service says by itself.</summary>
    public event Action<string, JsonElement?>? Heard;

    /// <summary>Asks for Windows' approval. False when the user said no.</summary>
    public Func<Task<bool>>? AskWindows { get; set; }

    public void Start() => Task.Run(Connect);

    private async Task Connect()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeClientStream? pipe = null;
            try
            {
                pipe = new NamedPipeClientStream(".", channel, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(1500, _stop.Token).ConfigureAwait(false);
                if (!PipeServer.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int id) || !service.Equals(Programs.PathOf(id), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("another program passes for the service");
                }

                _pipe = pipe;
                Change(true);
                while (await Message.Read(pipe, _stop.Token).ConfigureAwait(false) is { } message)
                {
                    if (message.T == "res" && _waiting.TryRemove(message.Id, out var asked))
                    {
                        asked.TrySetResult(message);
                    }
                    else if (message.T == "evt")
                    {
                        Heard?.Invoke(message.Cmd, message.Data);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidDataException or JsonException or ObjectDisposedException)
            {
                // The service isn't there right now.
            }
            catch (OperationCanceledException)
            {
                break;
            }
            finally
            {
                _pipe = null;
                pipe?.Dispose();
                Change(false);
                foreach (int id in _waiting.Keys)
                {
                    if (_waiting.TryRemove(id, out var asked))
                    {
                        asked.TrySetException(new IOException("The connection to Theseus was lost."));
                    }
                }
            }

            try
            {
                await Task.Delay(1000, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Change(bool connected)
    {
        if (Connected != connected)
        {
            Connected = connected;
            ConnectionChanged?.Invoke(connected);
        }
    }

    /// <summary>Asks the service something. If Windows has to ask the user first, it does that and asks again.</summary>
    public async Task<T?> Ask<T>(string what, object? data = null, int timeout = 20000)
    {
        try
        {
            return await Send<T>(what, data, timeout).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (ex.Message == Commands.NeedsApproval && AskWindows is not null)
        {
            return await AskWindows().ConfigureAwait(false)
                ? await Send<T>(what, data, timeout).ConfigureAwait(false)
                : throw new OperationCanceledException("It wasn't approved, so nothing changed.");
        }
    }

    private async Task<T?> Send<T>(string what, object? data, int timeout)
    {
        var pipe = _pipe ?? throw new IOException("Theseus isn't running.");
        int id = Interlocked.Increment(ref _last);
        var answer = _waiting[id] = new TaskCompletionSource<Message>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _turn.WaitAsync(_stop.Token).ConfigureAwait(false);
            try
            {
                await Message.Write(pipe, new Message { Id = id, Cmd = what, Data = Message.Pack(data) }, _stop.Token).ConfigureAwait(false);
            }
            finally
            {
                _turn.Release();
            }

            var message = await answer.Task.WaitAsync(TimeSpan.FromMilliseconds(timeout), _stop.Token).ConfigureAwait(false);
            return message.Ok ? Message.Unpack<T>(message.Data) : throw new InvalidOperationException(message.Err ?? "That didn't work.");
        }
        finally
        {
            _waiting.TryRemove(id, out _);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pipe?.Dispose();
    }
}
