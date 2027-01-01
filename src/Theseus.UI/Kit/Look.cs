using System.Globalization;
using System.IO;
using System.Windows.Media;
using Theseus.Core.Settings;

namespace Theseus.UI.Kit;

/// <summary>
/// The colors, fonts and text sizes from the drawings. Red, orange and green always keep their meaning, whatever color the user
/// picks for the buttons.
/// </summary>
internal static class Look
{
    /// <summary>Where the pictures and fonts are: inside this program.</summary>
    public static readonly string Home = $"pack://application:,,,/{typeof(Look).Assembly.GetName().Name};component/";

    private static readonly FontFamily BuiltIn = new(new Uri(Home), "./Fonts/#Minecraft, Segoe UI, Segoe UI Symbol");
    private static bool _light;
    private static double _size = 1;

    public static Brush Back { get; private set; } = null!;
    public static Brush Side { get; private set; } = null!;
    public static Brush Panel { get; private set; } = null!;
    public static Brush Pop { get; private set; } = null!;
    public static Brush PopPanel { get; private set; } = null!;
    public static Brush Menu { get; private set; } = null!;
    public static Brush Field { get; private set; } = null!;
    public static Brush Chosen { get; private set; } = null!;
    public static Brush Line { get; private set; } = null!;
    public static Brush Button { get; private set; } = null!;
    public static Brush ButtonText { get; private set; } = null!;
    public static Brush Title { get; private set; } = null!;
    public static Brush Text { get; private set; } = null!;
    public static Brush Quiet { get; private set; } = null!;
    public static Brush Faint { get; private set; } = null!;
    public static Brush Off { get; private set; } = null!;
    public static Brush Accent { get; private set; } = null!;
    public static Brush OnAccent { get; private set; } = null!;
    public static Brush AccentText { get; private set; } = null!;
    public static Brush AccentPanel { get; private set; } = null!;
    public static Brush Red { get; private set; } = null!;
    public static Brush RedText { get; private set; } = null!;
    public static Brush Orange { get; private set; } = null!;
    public static Brush OrangeText { get; private set; } = null!;
    public static Brush OrangePanel { get; private set; } = null!;
    public static Brush Green { get; private set; } = null!;
    public static Brush GreenText { get; private set; } = null!;
    public static Brush Bars { get; private set; } = null!;

    public static FontFamily Main { get; private set; } = BuiltIn;
    public static FontFamily Counts { get; private set; } = BuiltIn;
    public static bool IsLight => _light;

    static Look() => Use(new AppSettings());

    /// <summary>A size from the drawings, in the text size that the user chose.</summary>
    public static double Size(double drawn) => Math.Round(drawn * _size, 1);

    public static void Use(AppSettings settings)
    {
        _light = settings.LightTheme;
        _size = settings.TextSize switch { TextSize.Small => 0.88, TextSize.Large => 1.18, _ => 1 };
        Brush B(string dark, string light) => Solid(Parse(_light ? light : dark));
        Back = B("#1B1D24", "#F1F2F6");
        Side = B("#15161C", "#E3E5EC");
        Panel = B("#262932", "#FFFFFF");
        Pop = B("#343844", "#FFFFFF");
        PopPanel = B("#262932", "#F1F2F6");
        Menu = B("#323642", "#FFFFFF");
        Field = B("#1B1D24", "#E8EAF0");
        Chosen = B("#343844", "#E8EAF0");
        Line = B("#363A46", "#D6D9E2");
        Button = B("#434856", "#D9DCE5");
        ButtonText = B("#FFFFFF", "#1B1D24");
        Title = B("#FFFFFF", "#15161C");
        Text = B("#D3D7DE", "#343842");
        Quiet = B("#A9AEB9", "#5A5F6C");
        Faint = B("#8F95A3", "#666B78");
        Off = B("#555966", "#A3A8B5");
        Red = B("#E0483E", "#D63A30");
        RedText = B("#FF8B80", "#B3261E");
        Orange = B("#FF9A4D", "#E87A22");
        OrangeText = B("#FFB877", "#93450A");
        OrangePanel = B("#3A2F22", "#FFE9D6");
        Green = B("#5FD08A", "#2E9E5B");
        GreenText = B("#7FE0A0", "#1B7340");
        Bars = B("#5A6072", "#B9BECA");
        var accent = Parse(settings.Color);
        Accent = Solid(accent);
        OnAccent = Solid(Parse(Brightness(accent) > 0.36 ? "#1C1508" : "#FFFFFF"));
        AccentText = Solid(_light ? Mix(accent, Colors.Black, 0.52) : Mix(accent, Colors.White, 0.35));
        AccentPanel = Solid(Mix(Parse(_light ? "#FFFFFF" : "#262932"), accent, _light ? 0.16 : 0.1));
        Main = Font(settings.MainFont);
        Counts = Font(settings.CountFont);
    }

    /// <summary>A font file that the user picked. When it's gone or broken, the built-in one.</summary>
    private static FontFamily Font(string file)
    {
        try
        {
            if (file.Length > 0 && File.Exists(file) && new GlyphTypeface(new Uri(file)) is { } font && font.Win32FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-US"), out string? name))
            {
                return new FontFamily(new Uri(Path.GetDirectoryName(file) + "/"), $"./#{name}, Segoe UI, Segoe UI Symbol");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or UriFormatException)
        {
            // Not a font that Windows can read.
        }

        return BuiltIn;
    }

    public static bool IsFont(string file) => Font(file) != BuiltIn;

    public static Color Parse(string color)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(color);
        }
        catch (FormatException)
        {
            return (Color)ColorConverter.ConvertFromString(AppSettings.Gold);
        }
    }

    public static Brush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Color Mix(Color a, Color b, double part) =>
        Color.FromRgb((byte)(a.R + ((b.R - a.R) * part)), (byte)(a.G + ((b.G - a.G) * part)), (byte)(a.B + ((b.B - a.B) * part)));

    /// <summary>A little lighter or darker, for a button under the mouse.</summary>
    public static Brush Over(Brush brush) => brush is SolidColorBrush { Color.A: 255 } solid ? Solid(Mix(solid.Color, _light ? Colors.Black : Colors.White, 0.1)) : brush;

    private static double Brightness(Color c)
    {
        static double Part(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
    }
}
