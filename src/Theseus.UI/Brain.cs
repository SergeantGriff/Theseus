using System.IO;
using System.Text.Json;
using Theseus.Core.Talk;

namespace Theseus.UI;

/// <summary>The service, as the window sees it. The tests use a pretend one.</summary>
internal interface IBrain
{
    bool Connected { get; }
    event Action<bool>? ConnectionChanged;
    event Action<string, JsonElement?>? Heard;
    Task<T?> Ask<T>(string what, object? data = null, int timeout = 20000);
}

internal sealed class Brain : IBrain, IDisposable
{
    private readonly PipeClient _pipe = new(Path.Combine(AppContext.BaseDirectory, "Theseus.Service.exe")) { AskWindows = Program.AskWindows };

    public Brain() => _pipe.Start();

    public bool Connected => _pipe.Connected;

    public event Action<bool>? ConnectionChanged
    {
        add => _pipe.ConnectionChanged += value;
        remove => _pipe.ConnectionChanged -= value;
    }

    public event Action<string, JsonElement?>? Heard
    {
        add => _pipe.Heard += value;
        remove => _pipe.Heard -= value;
    }

    public Task<T?> Ask<T>(string what, object? data = null, int timeout = 20000) => _pipe.Ask<T>(what, data, timeout);

    public void Dispose() => _pipe.Dispose();
}
