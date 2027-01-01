using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Theseus.UI.Kit;

/// <summary>The parts that every page, notification and window is put together from.</summary>
internal static class Ui
{
    // ---- layout

    public static Flex Row(double gap, params UIElement?[] inside) => Fill(new Flex { Row = true, Gap = gap }, inside);

    public static Flex Col(double gap, params UIElement?[] inside) => Fill(new Flex { Gap = gap }, inside);

    private static Flex Fill(Flex panel, UIElement?[] inside)
    {
        foreach (var child in inside.OfType<UIElement>())
        {
            if (panel.Row && child is FrameworkElement { VerticalAlignment: VerticalAlignment.Stretch } one and not PixelBox)
            {
                one.VerticalAlignment = VerticalAlignment.Center;
            }

            panel.Children.Add(child);
        }

        return panel;
    }

    /// <summary>It takes what's left.</summary>
    public static T Grow<T>(T what, double part = 1) where T : UIElement
    {
        Flex.SetGrow(what, part);
        return what;
    }

    public static T Top<T>(T what) where T : FrameworkElement
    {
        what.VerticalAlignment = VerticalAlignment.Top;
        return what;
    }

    public static T At<T>(T what, HorizontalAlignment side) where T : FrameworkElement
    {
        what.HorizontalAlignment = side;
        return what;
    }

    public static FrameworkElement Space() => Grow(new FrameworkElement());

    /// <summary>Columns next to each other, as high as the highest one or each as high as it needs.</summary>
    public static Grid Columns(double gap, bool sameHeight, params (GridLength Width, UIElement What)[] columns)
    {
        var grid = new Grid();
        for (int i = 0; i < columns.Length; i++)
        {
            if (i > 0)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            }

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columns[i].Width });
            Grid.SetColumn(columns[i].What, i * 2);
            if (!sameHeight && columns[i].What is FrameworkElement one)
            {
                one.VerticalAlignment = VerticalAlignment.Top;
            }

            grid.Children.Add(columns[i].What);
        }

        return grid;
    }

    public static Grid Halves(double gap, bool sameHeight, params UIElement[] parts) => Columns(gap, sameHeight, [.. parts.Select(p => (new GridLength(1, GridUnitType.Star), p))]);

    public static PixelBox Box(Brush fill, double step, Thickness padding, UIElement? inside) => new() { Background = fill, Step = step, Padding = padding, Child = inside };

    public static Thickness Pad(double x, double y) => new(x, y, x, y);

    /// <summary>A panel on a page.</summary>
    public static PixelBox Panel(UIElement inside, double x = 22, double top = 18, double bottom = 12) => Box(Look.Panel, 8, new Thickness(x, top, x, bottom), inside);

    /// <summary>Rows with a line between them.</summary>
    public static StackPanel Rows(double x, double y, IEnumerable<UIElement?> rows)
    {
        var all = new StackPanel();
        foreach (var row in rows.OfType<UIElement>())
        {
            all.Children.Add(new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(0, all.Children.Count > 0 ? 2 : 0, 0, 0), Padding = Pad(x, y), Child = row });
        }

        return all;
    }

    /// <summary>A quiet name on the left and what belongs to it on the right.</summary>
    public static Grid Fact(string name, UIElement value, double width = 130, double gap = 12)
    {
        var grid = Columns(gap, false, (new GridLength(Math.Max(width, Look.Size(width))), Text(name, Look.Quiet, line: 25)), (new GridLength(1, GridUnitType.Star), value));
        AutomationProperties.SetName(grid, name);
        return grid;
    }

    public static Border Dot(Brush color) => new() { Width = 12, Height = 12, Background = color, VerticalAlignment = VerticalAlignment.Center };

    public static Border Divider() => new() { Height = 2, Background = Look.Line, Margin = new Thickness(12, 6, 12, 6) };

    // ---- words

    /// <param name="line">How far apart its lines are.</param>
    public static TextBlock Text(string text, Brush? color = null, double size = 18, double line = 0, bool bold = false)
    {
        var block = new TextBlock
        {
            Text = text, Foreground = color ?? Look.Text, FontSize = Look.Size(size), FontFamily = bold ? Look.Counts : Look.Main, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
        if (line > 0)
        {
            block.LineHeight = Look.Size(line);
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        }

        return block;
    }

    /// <summary>Words in several colors. Use <see cref="In"/> and <see cref="Count"/> for the parts.</summary>
    public static TextBlock Mixed(Brush? color, double line, params object[] parts)
    {
        var block = Text("", color, line: line);
        foreach (object part in parts)
        {
            block.Inlines.Add(part as Inline ?? new Run((string)part));
        }

        return block;
    }

    public static Run In(Brush color, string text) => new(text) { Foreground = color };

    /// <summary>A number that matters.</summary>
    public static Run Count(object number, Brush? color = null)
    {
        var run = new Run(Convert.ToString(number, System.Globalization.CultureInfo.InvariantCulture)) { FontFamily = Look.Counts, FontWeight = FontWeights.Bold };
        if (color is not null)
        {
            run.Foreground = color;
        }

        return run;
    }

    public static LineBreak Break() => new();

    /// <summary>A name, with something quiet below it.</summary>
    public static TextBlock Two(string name, string? below, Brush? belowColor = null) =>
        below is null or "" ? Text(name, Look.Title, line: 25) : Mixed(Look.Title, 25, name, Break(), In(belowColor ?? Look.Quiet, below));

    public static TextBlock H1(string text, double size = 54)
    {
        var h = Text(text, Look.Title, size);
        AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level1);
        return h;
    }

    public static TextBlock H2(string text)
    {
        var h = Text(text, Look.Title, 27);
        AutomationProperties.SetHeadingLevel(h, AutomationHeadingLevel.Level2);
        return h;
    }

    /// <summary>The top of a page.</summary>
    public static FrameworkElement Head(string title, string? below, UIElement? right = null)
    {
        var words = Col(10, H1(title), below is null ? null : Text(below, Look.Quiet, line: 27));
        return right is null ? words : Row(20, Grow(words), right);
    }

    public static Image Picture(string file, double width, double height, bool sharp)
    {
        var image = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Theseus;component/Assets/" + file)), Width = width, Height = height, Stretch = Stretch.Fill, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, sharp ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        return image;
    }

    public static Image Shield(double size) => Picture("shield.png", size, size, sharp: size >= 100);

    // ---- things to click

    public static PixelButton Button(string text, Action click, bool gold = false, double height = 40, double x = 16)
    {
        var button = new PixelButton
        {
            Content = new TextBlock { Text = text, Foreground = gold ? Look.OnAccent : Look.ButtonText, FontFamily = Look.Main, FontSize = Look.Size(18), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            Fill = gold ? Look.Accent : Look.Button, MinHeight = height, Padding = Pad(x, 0), VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Words that open something.</summary>
    public static PixelButton Link(string text, Action click, Brush? color = null)
    {
        var button = new PixelButton { Content = Text(text, color ?? Look.Quiet), Fill = Brushes.Transparent, FillOver = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A whole row that can be clicked.</summary>
    public static PixelButton RowButton(string name, UIElement inside, Thickness padding, bool chosen, Action click)
    {
        var button = new PixelButton { Content = inside, Padding = padding, Fill = chosen ? Look.Chosen : Brushes.Transparent, FillOver = Look.Chosen, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    public static Flex OnOff(string name, bool on, Action<bool> ask) => Row(14, Text(on ? "On" : "Off", on ? Look.AccentText : Look.Quiet), new Switch(name, on, ask));

    /// <summary>A setting with one of several answers.</summary>
    public static PixelButton Choice(string name, IReadOnlyList<string> answers, int now, Action<int> choose)
    {
        string current = now >= 0 && now < answers.Count ? answers[now] : "";
        var arrow = new System.Windows.Shapes.Polygon { Points = [new(0, 2), new(10, 2), new(5, 9)], Fill = Look.Quiet, VerticalAlignment = VerticalAlignment.Center };
        var button = new PixelButton { Content = Row(12, Text(current, Look.Title), arrow), Fill = Look.Field, MinHeight = 40, Padding = Pad(14, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, $"{name}: {current}");
        button.Click += (_, _) =>
        {
            var list = new StackPanel();
            var popup = new Popup { PlacementTarget = button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4, Child = Box(Look.Menu, 8, new Thickness(8), list) };
            for (int i = 0; i < answers.Count; i++)
            {
                int at = i;
                var answer = new PixelButton { Content = Text(answers[i], at == now ? Look.OnAccent : Look.Text), Fill = at == now ? Look.Accent : Brushes.Transparent, FillOver = at == now ? null : Look.Button, Padding = new Thickness(16, 10, 16, 10), HorizontalContentAlignment = HorizontalAlignment.Left, MinWidth = button.ActualWidth - 16 };
                AutomationProperties.SetName(answer, answers[i]);
                answer.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    if (at != now)
                    {
                        choose(at);
                    }
                };
                list.Children.Add(answer);
            }

            KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Cycle);
            popup.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    popup.IsOpen = false;
                    button.Focus();
                    e.Handled = true;
                }
            };
            popup.Opened += (_, _) => list.Children[Math.Clamp(now, 0, answers.Count - 1)].Focus();
            popup.IsOpen = true;
        };
        return button;
    }

    /// <summary>A place to type in.</summary>
    public static (PixelBox Box, TextBox Text) Input(string name, string hint, string text, Brush fill, double height = 40, bool many = false)
    {
        var box = new TextBox
        {
            Text = text, Background = Brushes.Transparent, BorderThickness = default, Foreground = Look.Title, CaretBrush = Look.Title, FontFamily = Look.Main, FontSize = Look.Size(18), FocusVisualStyle = null,
            VerticalContentAlignment = many ? VerticalAlignment.Top : VerticalAlignment.Center, AcceptsReturn = many, TextWrapping = many ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalScrollBarVisibility = many ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
        };
        AutomationProperties.SetName(box, name);
        var shown = Text(hint, many ? Look.Quiet : Look.Faint, line: many ? 27 : 0);
        shown.IsHitTestVisible = false;
        shown.TextWrapping = many ? TextWrapping.Wrap : TextWrapping.NoWrap;
        shown.Margin = new Thickness(2, 0, 0, 0);
        shown.VerticalAlignment = many ? VerticalAlignment.Top : VerticalAlignment.Center;
        shown.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        box.TextChanged += (_, _) => shown.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        var both = new Grid();
        both.Children.Add(shown);
        both.Children.Add(box);
        var around = Box(fill, 4, many ? new Thickness(18, 14, 18, 14) : Pad(14, 0), both);
        around.Height = height;
        return (around, box);
    }

    public static Grid Progress(double part, double height, string name)
    {
        var bar = new Grid { Height = height, Background = Look.Field };
        part = Math.Clamp(part, 0, 1);
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - part, GridUnitType.Star) });
        bar.Children.Add(new Border { Background = Look.Accent });
        AutomationProperties.SetName(bar, $"{name}: {part:P0}");
        return bar;
    }

    // ---- scrolling

    private const string Bar = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollBar">
          <Grid Background="Transparent" Width="14"><Track x:Name="PART_Track" IsDirectionReversed="True">
            <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="{TemplateBinding Background}" Margin="4,0,2,0" /></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
          </Track></Grid>
        </ControlTemplate>
        """;

    public static ScrollViewer Scroll(UIElement inside)
    {
        var thumb = new Style(typeof(Thumb));
        thumb.Setters.Add(new Setter(Control.BackgroundProperty, Look.Off));
        var bar = new Style(typeof(ScrollBar));
        bar.Setters.Add(new Setter(Control.TemplateProperty, XamlReader.Parse(Bar)));
        bar.Setters.Add(new Setter(FrameworkElement.WidthProperty, 14.0));
        var view = new ScrollViewer { Content = inside, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        view.Resources.Add(typeof(Thumb), thumb);
        view.Resources.Add(typeof(ScrollBar), bar);
        return view;
    }
}
