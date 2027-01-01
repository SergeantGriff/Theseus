using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Theseus.UI.Kit;

/// <summary>A flat shape with stepped corners. Everything in Theseus is made of these.</summary>
internal sealed class PixelBox : Decorator
{
    public static readonly DependencyProperty BackgroundProperty = System.Windows.Controls.Panel.BackgroundProperty.AddOwner(typeof(PixelBox), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PaddingProperty = Control.PaddingProperty.AddOwner(typeof(PixelBox), new FrameworkPropertyMetadata(default(Thickness), FrameworkPropertyMetadataOptions.AffectsMeasure));

    public Brush? Background
    {
        get => (Brush?)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>How big the steps are: 4 on buttons and 8 on panels.</summary>
    public double Step { get; set; } = 4;

    /// <summary>The colored line on top of a notification.</summary>
    public Brush? Bar { get; init; }

    protected override Size MeasureOverride(Size room)
    {
        double x = Padding.Left + Padding.Right, y = Padding.Top + Padding.Bottom;
        if (Child is null)
        {
            return new Size(x, y);
        }

        Child.Measure(new Size(Math.Max(0, room.Width - x), Math.Max(0, room.Height - y)));
        return new Size(Child.DesiredSize.Width + x, Child.DesiredSize.Height + y);
    }

    protected override Size ArrangeOverride(Size room)
    {
        Child?.Arrange(new Rect(Padding.Left, Padding.Top, Math.Max(0, room.Width - Padding.Left - Padding.Right), Math.Max(0, room.Height - Padding.Top - Padding.Bottom)));
        return room;
    }

    protected override void OnRender(DrawingContext to) => Draw(to, Background, new Size(ActualWidth, ActualHeight), Step, Bar);

    public static void Draw(DrawingContext to, Brush? fill, Size size, double step, Brush? bar = null)
    {
        if (fill is null || size.Width < step * 2 || size.Height < step * 2)
        {
            return;
        }

        var shape = new StreamGeometry();
        using (var line = shape.Open())
        {
            double w = size.Width, h = size.Height, s = step;
            line.BeginFigure(new Point(0, s), true, true);
            line.PolyLineTo([new(s, s), new(s, 0), new(w - s, 0), new(w - s, s), new(w, s), new(w, h - s), new(w - s, h - s), new(w - s, h), new(s, h), new(s, h - s), new(0, h - s)], false, false);
        }

        to.DrawGeometry(fill, null, shape);
        if (bar is not null)
        {
            to.DrawRectangle(bar, null, new Rect(step, 0, size.Width - (step * 2), 6));
        }
    }

    // Square corners with a line that runs around the outside, for whatever has the keyboard.
    public static readonly Style FocusLine = MakeFocus();

    private static Style MakeFocus()
    {
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        box.SetValue(FrameworkElement.MarginProperty, new Thickness(-4));
        box.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x7F, 0xB4, 0xFF)));
        var style = new Style();
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = box }));
        return style;
    }
}

/// <summary>A flat button that gets a little lighter under the mouse.</summary>
internal sealed class PixelButton : Button
{
    private static readonly ControlTemplate Shape = MakeTemplate();
    private Brush _fill = Brushes.Transparent;

    public PixelButton()
    {
        Template = Shape;
        Cursor = Cursors.Hand;
        FocusVisualStyle = PixelBox.FocusLine;
        SnapsToDevicePixels = true;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
    }

    public Brush Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            Background = IsMouseOver ? Hover : value;
        }
    }

    /// <summary>For something that's see-through until the mouse is on it.</summary>
    public Brush? FillOver { get; set; }

    private Brush Hover => FillOver ?? Look.Over(_fill);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Background = Hover;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Background = _fill;
    }

    private static ControlTemplate MakeTemplate()
    {
        var box = new FrameworkElementFactory(typeof(PixelBox));
        box.SetValue(PixelBox.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        box.SetValue(PixelBox.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var inside = new FrameworkElementFactory(typeof(ContentPresenter));
        inside.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        inside.SetValue(VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
        box.AppendChild(inside);
        var template = new ControlTemplate(typeof(PixelButton)) { VisualTree = box };
        var off = new Trigger { Property = IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(OpacityProperty, 0.5));
        template.Triggers.Add(off);
        return template;
    }
}

/// <summary>
/// A switch. Clicking it only asks, because turning something off can need an extra window or Windows' approval. It moves when
/// the change really happened.
/// </summary>
internal sealed class Switch : ToggleButton
{
    private readonly Action<bool> _ask;

    public Switch(string name, bool on, Action<bool> ask)
    {
        _ask = ask;
        IsChecked = on;
        Template = null;
        Width = 52;
        Height = 44;
        Cursor = Cursors.Hand;
        FocusVisualStyle = PixelBox.FocusLine;
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(this, name);
    }

    protected override void OnToggle() => _ask(IsChecked != true);

    protected override void OnRender(DrawingContext to)
    {
        bool on = IsChecked == true;
        to.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the whole height can be clicked
        to.PushTransform(new TranslateTransform(0, 9));
        PixelBox.Draw(to, on ? Look.Accent : Look.Off, new Size(52, 26), 4);
        to.DrawRectangle(on ? Look.OnAccent : Look.Solid(Look.Parse("#D3D7DE")), null, new Rect(on ? 30 : 4, 4, 18, 18));
        to.Pop();
    }
}

/// <summary>A square to tick, or a round choice in the same style.</summary>
internal sealed class Tick : ToggleButton
{
    private readonly bool _choice;
    private readonly Brush _on, _inside;

    /// <param name="choice">One of several, with a dot. Otherwise it's a box that gets filled.</param>
    public Tick(string name, bool on, bool choice, Brush fill, Brush inside, Action<bool>? changed = null)
    {
        (_choice, _on, _inside) = (choice, fill, inside);
        IsChecked = on;
        Template = null;
        Width = Height = 24;
        Cursor = Cursors.Hand;
        FocusVisualStyle = PixelBox.FocusLine;
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(this, name);
        Checked += (_, _) => changed?.Invoke(true);
        Unchecked += (_, _) => changed?.Invoke(false);
    }

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        InvalidateVisual();
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext to)
    {
        bool on = IsChecked == true;
        to.DrawRectangle(on ? _on : _choice ? Look.Off : Look.Faint, null, new Rect(0, 0, 24, 24));
        if (_choice)
        {
            to.DrawRectangle(on ? Look.OnAccent : _inside, null, new Rect(6, 6, 12, 12));
        }
        else if (!on)
        {
            to.DrawRectangle(_inside, null, new Rect(3, 3, 18, 18));
        }
    }
}
