using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Theseus.UI.Kit;

namespace Theseus.UI;

/// <summary>A small window with the shield, a question and its answers. It looks like a notification, and Escape closes it.</summary>
internal class SmallWindow : Window
{
    private string _title;
    private readonly Brush? _bar;
    private readonly Func<Action, IEnumerable<UIElement?>> _inside;
    private readonly double _titleSize;

    /// <param name="bar">The color on top. Null for none.</param>
    /// <param name="inside">What's in it, below the title. It gets a way to close the window.</param>
    public SmallWindow(string title, Brush? bar, Func<Action, IEnumerable<UIElement?>> inside, double titleSize = 27)
    {
        (_title, _bar, _inside, _titleSize) = (title, bar, inside, titleSize);
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, title);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        Draw();
    }

    /// <summary>The same window goes on with something else.</summary>
    protected void Rename(string title)
    {
        Title = _title = title;
        AutomationProperties.SetName(this, title);
    }

    /// <summary>Draws it again, for when a choice in it changes what it says.</summary>
    public void Draw()
    {
        var body = Body(_title, _bar, _inside(Close), _titleSize);
        body.Width = 640;
        body.Margin = new Thickness(40);
        body.Effect = Shadow();
        double most = SystemParameters.WorkArea.Height - 20;
        var view = Ui.Scroll(body);
        view.MaxHeight = most;
        Content = view;
    }

    public static DropShadowEffect Shadow() => new() { BlurRadius = 26, ShadowDepth = 10, Direction = 270, Opacity = Look.IsLight ? 0.3 : 0.6, Color = Colors.Black };

    public static PixelBox Body(string title, Brush? bar, IEnumerable<UIElement?> inside, double titleSize) => new()
    {
        Background = Look.Pop, Step = 8, Bar = bar, Padding = new Thickness(28, 32, 28, 26),
        Child = Ui.Col(20, [Ui.Row(16, Ui.Shield(48), Ui.Grow(Ui.H1(title, titleSize))), .. inside])
    };

    /// <summary>A darker part inside a window or a notification.</summary>
    public static PixelBox Inner(UIElement what, double x = 20, double y = 6) => Ui.Box(Look.PopPanel, 4, Ui.Pad(x, y), what);

    /// <summary>Buttons next to each other, equally wide unless one needs more.</summary>
    public static Flex Buttons(params UIElement[] buttons)
    {
        var all = new Flex { Row = true, Gap = 12, Keep = true };
        foreach (var button in buttons)
        {
            all.Children.Add(Ui.Grow(button));
        }

        return all;
    }
}
