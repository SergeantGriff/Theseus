using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using Theseus.Core.Protecting;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Windows;

namespace Theseus.UI.Pages;

internal sealed class PerformancePage(Shell shell) : Page(shell)
{
    private UsageNow _usage = new(0, 0, []);

    protected override async Task<object?> Ask()
    {
        _usage = await Brain.Ask<UsageNow>(Commands.Usage) ?? _usage;
        return _usage;
    }

    protected override UIElement Build()
    {
        var now = Shell.Settings;
        var speed = Ui.Panel(Ui.Col(6, Ui.H2("Speed"), Ui.Rows(0, 12, [Ui.Row(16, Ui.Grow(Ui.Two("Adjust by itself", now.AdjustByItself ? "Slows Theseus down while your PC is busy." : "Scans can slow down your games.")), Ui.OnOff("Adjust by itself", now.AdjustByItself, on => Shell.Set(s => s with { AdjustByItself = on })))])));
        var history = Ui.Panel(Ui.Col(6, Ui.H2("Usage history"), Ui.Rows(0, 12,
        [
            Ui.Row(16, Ui.Grow(Ui.Two("Save usage history", now.SaveUsage ? "Records what Theseus uses, for the graphs above." : "The graphs start empty every time your PC starts.")), Ui.OnOff("Save usage history", now.SaveUsage, on => Shell.Set(s => s with { SaveUsage = on }))),
            Ui.Row(16, Ui.Grow(Ui.Two("Did Theseus slow your PC?", "Send this history with a report.")), Ui.Button("Report a problem", () => Shell.Show(new ReportWindow(Shell))))
        ])));
        double memory = _usage.Hour.Count == 0 ? 0 : _usage.Hour.Max(p => p.Memory);
        return Ui.Col(24, Ui.Head("Performance", "What Theseus is using on your PC."),
            Ui.Halves(24, true, Graph("Processor", _usage.Processor.ToString("0.#", CultureInfo.InvariantCulture), "%", p => p.Processor, Math.Max(5, _usage.Hour.Count == 0 ? 0 : _usage.Hour.Max(p => p.Processor))), Graph("Memory", _usage.Memory.ToString("0", CultureInfo.InvariantCulture), " MB", p => p.Memory, Math.Max(150, memory))),
            Ui.Halves(24, false, speed, history));
    }

    private PixelBox Graph(string name, string number, string unit, Func<UsagePoint, double> value, double most)
    {
        var big = new TextBlock { FontSize = Look.Size(27), VerticalAlignment = VerticalAlignment.Center };
        string[] parts = number.Split('.');
        big.Inlines.Add(Ui.Count(parts[0], Look.Title));
        big.Inlines.Add(new Run((parts.Length > 1 ? "." : "")) { Foreground = Look.Title, FontFamily = Look.Main });
        if (parts.Length > 1)
        {
            big.Inlines.Add(Ui.Count(parts[1], Look.Title));
        }

        big.Inlines.Add(new Run(unit) { Foreground = Look.Title, FontFamily = Look.Main });
        var bars = new Grid { Height = 130, Margin = new Thickness(0, 16, 0, 0) };
        string cause = "";
        foreach (var point in _usage.Hour)
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            cause = point.Cause.Length > 0 ? point.Cause : cause;
            var bar = new Border { Background = point.Cause.Length > 0 ? Look.Accent : Look.Bars, Height = value(point) <= 0 ? 0 : Math.Max(3, 130 * Math.Min(1, value(point) / most)), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2, 0, 2, 0) };
            Grid.SetColumn(bar, bars.Children.Count);
            bars.Children.Add(bar);
        }

        AutomationProperties.SetName(bars, $"{name} over the last hour");
        var below = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        below.Children.Add(Ui.At(Ui.Text("An hour ago", Look.Quiet), HorizontalAlignment.Left));
        below.Children.Add(Ui.At(Ui.Text(cause.Length > 0 ? "Raised: " + cause : "", Look.Quiet), HorizontalAlignment.Center));
        below.Children.Add(Ui.At(Ui.Text("Now", Look.Quiet), HorizontalAlignment.Right));
        return Ui.Panel(Ui.Col(0, Ui.Row(16, Ui.Grow(Ui.H2(name)), big), bars, below), bottom: 16);
    }
}
