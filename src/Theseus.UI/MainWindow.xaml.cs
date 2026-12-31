using System.Text.Json;
using System.Windows;
using Theseus.Core;
using Theseus.Core.Talk;

namespace Theseus.UI;

public partial class MainWindow : Window
{
    private readonly PipeClient _service;

    public MainWindow(PipeClient service)
    {
        InitializeComponent();
        _service = service;
        VersionText.Text = $"Version {Product.Version}, unfinished";
        _service.ConnectionChanged += Changed;
        _service.Heard += Heard;
        Closed += (_, _) =>
        {
            _service.ConnectionChanged -= Changed;
            _service.Heard -= Heard;
        };
        Changed(_service.Connected);
    }

    private void Changed(bool connected) => Dispatcher.BeginInvoke(async () =>
    {
        if (!connected)
        {
            StatusText.Text = "Theseus isn't running in the background.";
            return;
        }

        try
        {
            Show(await _service.Ask<StatusAnswer>(Commands.Status));
        }
        catch (Exception ex) when (ex is System.IO.IOException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            StatusText.Text = ex.Message;
        }
    });

    private void Heard(string what, JsonElement? data)
    {
        if (what == Commands.StatusEvent)
        {
            Dispatcher.BeginInvoke(() => Show(Message.Unpack<StatusAnswer>(data)));
        }
        else if (what == Commands.NoticeEvent)
        {
            Changed(true);
        }
    }

    private void Show(StatusAnswer? status) => StatusText.Text = status is null ? "" : status.Paused ? "Protection is paused."
        : status.Broken.Count > 0 ? "Not working right now: " + string.Join(", ", status.Broken) + "."
        : $"You're protected. {status.InQuarantine} in Quarantine, {status.Held} held.";
}
