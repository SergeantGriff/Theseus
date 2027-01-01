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

        foreach (var child in all.Where(c => GetGrow(c) > 0))
        {
            child.Measure(Of(double.IsInfinity(left) ? left : Math.Max(0, left) * GetGrow(child) / grow, Cross(room)));
            used += Main(child.DesiredSize);
            widest = Math.Max(widest, Cross(child.DesiredSize));
        }

        return Of(Math.Min(used, Main(room)), widest);
    }

    protected override Size ArrangeOverride(Size room)
    {
        var all = Shown;
        double grow = all.Sum(GetGrow), left = Math.Max(0, Main(room) - (Gap * Math.Max(0, all.Count - 1)) - all.Where(c => GetGrow(c) == 0).Sum(c => Main(c.DesiredSize))), at = 0;
        foreach (var child in all)
        {
            double size = GetGrow(child) > 0 ? left * GetGrow(child) / grow : Main(child.DesiredSize);
            child.Arrange(Row ? new Rect(at, 0, size, room.Height) : new Rect(0, at, room.Width, size));
            at += size + Gap;
        }

        return room;
    }
}
