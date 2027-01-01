using System.Windows;
using System.Windows.Controls;

namespace Theseus.UI.Kit;

/// <summary>
/// Puts things next to each other or below each other, with the same space in between. Whatever has <see cref="GrowProperty"/>
/// shares what's left, so the pages can be laid out the way they're drawn.
/// </summary>
internal sealed class Flex : Panel
{
    public static readonly DependencyProperty GrowProperty = DependencyProperty.RegisterAttached("Grow", typeof(double), typeof(Flex), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public bool Row { get; init; }
    public double Gap { get; init; }

    /// <summary>Whatever grows is never smaller than what's in it, as long as there's room for everything.</summary>
    public bool Keep { get; init; }

    public static double GetGrow(UIElement of) => (double)of.GetValue(GrowProperty);

    public static void SetGrow(UIElement of, double value) => of.SetValue(GrowProperty, value);

    private double Main(Size s) => Row ? s.Width : s.Height;

    private double Cross(Size s) => Row ? s.Height : s.Width;

    private Size Of(double main, double cross) => Row ? new Size(main, cross) : new Size(cross, main);

    private List<UIElement> Shown => [.. InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed)];

    protected override Size MeasureOverride(Size room)
    {
        var all = Shown;
        double left = Main(room) - (Gap * Math.Max(0, all.Count - 1)), used = Gap * Math.Max(0, all.Count - 1), widest = 0, grow = all.Sum(GetGrow);
        foreach (var child in all.Where(c => GetGrow(c) == 0))
        {
            child.Measure(Of(Math.Max(0, left), Cross(room)));
            left -= Main(child.DesiredSize);
            used += Main(child.DesiredSize);
            widest = Math.Max(widest, Cross(child.DesiredSize));
        }

        var shares = Keep && !double.IsInfinity(left) ? _shares = Share([.. all.Where(c => GetGrow(c) > 0)], left, Cross(room)) : _shares = null;
        foreach (var child in all.Where(c => GetGrow(c) > 0))
        {
            child.Measure(Of(double.IsInfinity(left) ? left : shares is not null ? shares[child] : Math.Max(0, left) * GetGrow(child) / grow, Cross(room)));
            used += Main(child.DesiredSize);
            widest = Math.Max(widest, Cross(child.DesiredSize));
        }

        return Of(Math.Min(used, Main(room)), widest);
    }

    private Dictionary<UIElement, double>? _shares;

    // Everyone gets the same, except for whoever needs more.
    private Dictionary<UIElement, double> Share(List<UIElement> all, double room, double cross)
    {
        var needs = new Dictionary<UIElement, double>();
        foreach (var child in all)
        {
            child.Measure(Of(double.PositiveInfinity, cross));
            needs[child] = Main(child.DesiredSize);
        }

        double whole = needs.Values.Sum();
        if (whole >= room)
        {
            return needs.ToDictionary(n => n.Key, n => n.Value * Math.Max(0, room) / Math.Max(1, whole));
        }

        var open = all.ToList();
        double left = room;
        while (open.FirstOrDefault(c => needs[c] > left / open.Count) is { } big)
        {
            left -= needs[big];
            open.Remove(big);
        }

        return needs.ToDictionary(n => n.Key, n => open.Contains(n.Key) ? left / open.Count : n.Value);
    }

    protected override Size ArrangeOverride(Size room)
    {
        var all = Shown;
        double grow = all.Sum(GetGrow), left = Math.Max(0, Main(room) - (Gap * Math.Max(0, all.Count - 1)) - all.Where(c => GetGrow(c) == 0).Sum(c => Main(c.DesiredSize))), at = 0;
        foreach (var child in all)
        {
            double size = GetGrow(child) > 0 ? _shares?.GetValueOrDefault(child) * left / Math.Max(1, _shares?.Values.Sum() ?? 1) ?? left * GetGrow(child) / grow : Main(child.DesiredSize);
            child.Arrange(Row ? new Rect(at, 0, size, room.Height) : new Rect(0, at, room.Width, size));
            at += size + Gap;
        }

        return room;
    }
}

/// <summary>Shows everything smaller when there isn't enough room for it, so nothing gets squeezed.</summary>
internal sealed class Fit : Decorator
{
    public double Least { get; init; }

    protected override Size MeasureOverride(Size room)
    {
        double scale = Scale(room.Width);
        Child?.Measure(new Size(room.Width / scale, room.Height / scale));
        return Child is null ? default : new Size(Child.DesiredSize.Width * scale, Child.DesiredSize.Height * scale);
    }

    protected override Size ArrangeOverride(Size room)
    {
        double scale = Scale(room.Width);
        if (Child is not null)
        {
            Child.RenderTransform = scale < 1 ? new System.Windows.Media.ScaleTransform(scale, scale) : System.Windows.Media.Transform.Identity;
            Child.Arrange(new Rect(0, 0, room.Width / scale, room.Height / scale));
        }

        return room;
    }

    private double Scale(double width) => double.IsInfinity(width) || width >= Least ? 1 : Math.Max(0.1, width / Least);
}
