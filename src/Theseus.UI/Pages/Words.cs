using System.Windows.Media;
using Theseus.Core.Guarding;
using Theseus.UI.Kit;

namespace Theseus.UI.Pages;

/// <summary>How a mod's result is said and colored, the same everywhere.</summary>
internal static class Words
{
    public static (string Word, Brush Color) Rating(ModView mod) => mod.Rating switch
    {
        ModRating.Dangerous => ("Dangerous", Look.RedText),
        ModRating.Suspicious => ("Suspicious", Look.OrangeText),
        ModRating.CannotScan => ("Not scanned", Look.OrangeText),
        ModRating.Trusted => ("Trusted by you", Look.AccentText),
        ModRating.Scanning => ("Scanning", Look.Quiet),
        _ => ("Clean", Look.GreenText)
    };

    /// <summary>The line below a mod's name.</summary>
    public static string Below(ModView mod) => mod switch
    {
        { Held: true, KeptOut: true } => "You keep it out.",
        { Held: true, Rating: ModRating.Scanning } => "Held while Theseus scans it.",
        { Held: true } => "Held. It needs your choice.",
        { Rating: ModRating.Dangerous } => "It needs your choice.",
        _ => (mod.Version.Length > 0 ? mod.Version + ", " : "") + (mod.Added is { } day ? (mod.IsUpdate ? "updated " : "added ") + When.On(day) : "added before Theseus")
    };

    /// <summary>The colored sentence at the top of a mod's details.</summary>
    public static (string Text, Brush Color) Sentence(ModView mod) => mod switch
    {
        { Rating: ModRating.Dangerous } => ("Dangerous. " + mod.ThreatDoes, Look.RedText),
        { Held: true, KeptOut: true } => ("You keep it out. It can't load.", Look.OrangeText),
        { Rating: ModRating.Scanning } => (mod.Held ? "Theseus is scanning it. It can't load yet." : "Theseus is scanning it.", Look.Quiet),
        { Rating: ModRating.CannotScan } => ("Theseus couldn't read this file." + (mod.Held ? " Held until you choose." : ""), Look.OrangeText),
        { Rating: ModRating.Suspicious, Held: true } => ("Suspicious. Held until you choose.", Look.OrangeText),
        { Rating: ModRating.Suspicious } => ("Suspicious. One Scan Method flagged it.", Look.OrangeText),
        { Rating: ModRating.Trusted } => ("You trust this exact file.", Look.AccentText),
        { Rating: ModRating.NewToVirusTotal } => ("Clean, but new to VirusTotal.", Look.GreenText),
        _ => ("Clean. " + (mod.Engines is null ? "Nothing was found." : "All three Scan Methods passed."), Look.GreenText)
    };

    public static Brush Color(HistoryColor color) => color switch { HistoryColor.Red => Look.RedText, HistoryColor.Orange => Look.OrangeText, HistoryColor.Gold => Look.AccentText, _ => Look.GreenText };

    public static System.Windows.UIElement Method(MethodView method) => Ui.Text(method.Text, method.Flagged ? Look.OrangeText : Look.Text, line: 25);

    public static System.Windows.UIElement Engines(ModView mod, string ending = "")
    {
        bool red = mod.Rating == ModRating.Dangerous;
        return mod.Engines switch
        {
            null => Ui.Text("No answer yet", line: 25),
            0 => Ui.Text("Never seen it", line: 25),
            { } all => mod.EnginesFlagged == 0 ? Ui.Mixed(null, 25, Ui.Count(0), $" of {all} engines{ending}") : Ui.Mixed(red ? null : Look.OrangeText, 25, Ui.Count(mod.EnginesFlagged, red ? Look.RedText : null), $" of {all} engines{ending}")
        };
    }
}
