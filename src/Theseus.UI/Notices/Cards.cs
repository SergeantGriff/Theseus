using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Theseus.Core.Guarding;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Pages;
using Theseus.UI.Windows;

namespace Theseus.UI.Notices;

/// <summary>One notification, ready to be drawn.</summary>
/// <param name="Mild">It closes by itself after a while.</param>
/// <param name="Small">The small one that only shows how far a scan is.</param>
internal sealed record Card(string Title, Brush Bar, bool Mild, IReadOnlyList<UIElement?> Inside, bool Small = false);

/// <summary>What a notification is about, with everything it needs.</summary>
internal sealed record News(Notice Notice, IReadOnlyList<ModView> Mods, WaitView? Wait)
{
    public ModView? Mod => Mods.Count > 0 ? Mods[0] : null;
    public string Fact(string name) => Notice.Facts.GetValueOrDefault(name, "");
}

/// <summary>The words and buttons of every notification. The gold button is always the recommended choice.</summary>
internal static class Cards
{
    /// <param name="details">The user pressed Details.</param>
    /// <param name="flip">Shows or hides the details.</param>
    /// <param name="close">Closes it for good.</param>
    public static Card? Make(Shell shell, News news, bool details, Action flip, Action close)
    {
        var n = news.Notice;
        var mod = news.Mod;
        string name = mod is null ? "A mod" : mod.Name + (news.Mods.Count > 1 ? $" and {n.Mods.Count - 1} more" : "");
        var choice = new ModChoice(mod?.Sha256 ?? "");

        // ---- small helpers
        PixelButton Plain(string text, Action click, double height = 40) => Ui.Button(text, click, height: height, x: 14);
        PixelButton Gold(string text, Action click, double height = 40) => Ui.Button(text, click, gold: true, height: height, x: 14);
        PixelButton Details(double height = 40) => Plain(details ? "Hide details" : "Details", flip, height);
        PixelButton Rat(double height = 40) => Plain("Scan on RatScanner", () => shell.Browse(Shell.RatScanner), height);
        void Do(string what, object? data = null)
        {
            shell.Ask(what, data);
            close();
        }

        void Go(string page, string what)
        {
            shell.Open(page, what);
            close();
        }

        TextBlock P(string text, Brush? color = null) => Ui.Text(text, color ?? Look.Text, line: 27);
        TextBlock About(string does) => Ui.Mixed(Look.Text, 27, Ui.In(Look.Title, name), Ui.Break(), does);
        PixelBox Facts(double width, params (string Name, UIElement? Value)[] facts) => SmallWindow.Inner(Ui.Rows(0, 10, facts.Where(f => f.Value is not null).Select(f => (UIElement?)Ui.Fact(f.Name, f.Value!, width))), 18, 4);
        TextBlock T(string text, Brush? color = null) => Ui.Text(text, color, line: 25);
        TextBlock Explained(string head, string text) => Ui.Mixed(Look.Text, 27, Ui.In(Look.Title, head), Ui.Break(), text);
        string when = When.Time(n.When);
        TextBlock CameFrom() => T($"{mod?.CameFrom}, {when}");
        string Small(string text) => text.Length == 0 ? "" : char.ToLowerInvariant(text[0]) + text[1..];
        string Flags() => mod is null ? "" : mod.Reasons.Count == 0 ? "Theseus isn't sure about it." : string.Join(", and ", mod.Reasons.Take(2).Select((r, i) => r.StartsWith("No record", StringComparison.Ordinal) ? "Modrinth has no record of it" : i == 0 ? r : Small(r))) + ".";
        TextBlock Result(MethodView m) => m.Flagged ? Ui.Mixed(Look.Text, 25, Ui.In(Look.OrangeText, "Flagged. "), m.Text) : T(m.Text);

        switch (n.Kind)
        {
            case NoticeKind.DangerousBlocked or NoticeKind.DangerousRan:
            {
                bool ran = n.Kind == NoticeKind.DangerousRan;
                var all = new List<UIElement?>
                {
                    !ran ? P(news.Mods.Count > 1 ? "You're protected. These mods never ran." : "You're protected. This mod never ran.", Look.GreenText)
                        : P(n.WhenMinecraftCloses ? "This mod already ran. It's secured as soon as Minecraft closes." : "This mod already ran. It's secured in Quarantine now.", Look.RedText),
                    About(ran ? mod?.ThreatMayHaveDone ?? "" : mod?.ThreatDoes ?? "")
                };
                if (ran)
                {
                    var steps = new StackPanel();
                    var head = Ui.Text("Do these now", Look.Title);
                    head.Margin = new Thickness(0, 0, 0, 6);
                    steps.Children.Add(head);
                    foreach (string step in new[] { "Close Minecraft", "Run a full scan with your own virus protection, not Theseus", "Sign out of your accounts everywhere", "Change all your passwords, email first" })
                    {
                        var words = Ui.Text(step, Look.Title, line: 25);
                        bool done = Ticked.Contains(n.Key + step) || (step == "Close Minecraft" && !shell.Status.Playing);
                        words.Foreground = done ? Look.Quiet : Look.Title;
                        var tick = new Tick(step, done, false, Look.Green, Look.PopPanel, on =>
                        {
                            _ = on ? Ticked.Add(n.Key + step) : Ticked.Remove(n.Key + step);
                            words.Foreground = on ? Look.Quiet : Look.Title;
                        });
                        var row = Ui.Row(14, tick, Ui.Grow(words));
                        row.MinHeight = 46;
                        row.Background = Brushes.Transparent;
                        row.MouseLeftButtonUp += (_, _) => tick.IsChecked = tick.IsChecked != true;
                        steps.Children.Add(row);
                    }

                    all.Add(SmallWindow.Inner(steps, 18, 14));
                }

                if (!details)
                {
                    all.Add(SmallWindow.Buttons(Details(44), n.WhenMinecraftCloses ? Plain("Close Minecraft", () => shell.Ask(Commands.CloseGame), 44) : Plain("Open Quarantine", () => Go("Mods", "quarantine"), 44), Gold("Close", close, 44)));
                    return new Card(ran ? "Dangerous mod found" : news.Mods.Count > 1 ? "Dangerous mods blocked" : "Dangerous mod blocked", Look.Red, false, all);
                }

                all.Add(Facts(172, ("Type of threat", T(mod?.Threat ?? "")), ("VirusTotal", mod is null ? null : Words.Engines(mod, " flagged")), ("Theseus scanner", T(mod?.Scanner.Text ?? "")), ("Modrinth", T(mod?.Modrinth.Text ?? "")), ("Came from", CameFrom())));
                all.Add(Ui.Col(8, Ui.Text("What Theseus did", Look.Title, line: 25), T(!ran ? "Secured it in Quarantine before Minecraft could load it." : n.WhenMinecraftCloses ? "It secures the mod in Quarantine when Minecraft closes." : "Secured it in Quarantine, so it can't run again.")));
                all.Add(SmallWindow.Buttons(Details(44), mod is { Engines: > 0 } ? Plain("View VirusTotal results", () => shell.Browse(Shell.VirusTotal(mod.Sha256)), 44) : Rat(44)));
                all.Add(SmallWindow.Buttons(Plain("Open Quarantine", () => Go("Mods", "quarantine"), 44), Gold("Close", close, 44)));
                return new Card(ran ? "Dangerous mod found" : news.Mods.Count > 1 ? "Dangerous mods blocked" : "Dangerous mod blocked", Look.Red, false, all);
            }

            case NoticeKind.Suspicious or NoticeKind.SuspiciousHeld when mod is not null:
            {
                bool held = n.Kind == NoticeKind.SuspiciousHeld;
                var all = new List<UIElement?>
                {
                    Ui.Mixed(Look.OrangeText, 27, Ui.Count(mod.Methods), " of 3 Scan Methods flagged this mod. " + (held ? "It's kept out until you choose." : mod.Held ? "You keep it out." : "It's in your mods folder.")),
                    About(Flags())
                };
                if (details)
                {
                    all.Add(Facts(172, ("Theseus scanner", Result(mod.Scanner)), ("VirusTotal", Words.Engines(mod, " flagged")), ("Modrinth", Result(mod.Modrinth)), ("Came from", CameFrom())));
                    all.Add(Ui.Col(8, Ui.Text("What this means", Look.Title, line: 25), T("It may still be safe. If you're not sure, scan it on RatScanner.")));
                }

                if (held)
                {
                    all.Add(SmallWindow.Buttons(Details(44), Rat(44)));
                    all.Add(SmallWindow.Buttons(Plain("Use it anyway", () => Do(Commands.UseAnyway, choice), 44), Gold("Keep it out", () => Do(Commands.KeepOut, choice), 44)));
                }
                else
                {
                    all.Add(SmallWindow.Buttons(Details(44), Rat(44), Gold("Close", close, 44)));
                }

                return new Card("Suspicious mod found", Look.Orange, !held, all);
            }

            case NoticeKind.DangerousFound when mod is not null:
                return new Card("Dangerous mod found", Look.Red, false,
                [
                    P(mod.Held ? "It's held and can't load until you choose." : "It's still in your mods folder, and it can run the next time you play.", Look.RedText), About(mod.ThreatDoes),
                    details ? Facts(172, ("Type of threat", T(mod.Threat)), ("VirusTotal", Words.Engines(mod, " flagged")), ("Theseus scanner", T(mod.Scanner.Text)), ("Modrinth", T(mod.Modrinth.Text)), ("Came from", CameFrom())) : null,
                    SmallWindow.Buttons(Details(), Plain("Use it anyway", () => Do(Commands.UseAnyway, choice))), Gold("Move to Quarantine", () => Do(Commands.QuarantineMod, choice))
                ]);

            case NoticeKind.CannotScan when mod is not null:
                return new Card("Couldn't scan a mod", Look.Orange, false,
                [
                    P(mod.Held ? "It's held, so it can't load." : "It's in your mods folder.", Look.OrangeText), About("Theseus tried twice and couldn't read this file."), P("The download may be damaged. Try downloading it again first."),
                    SmallWindow.Buttons(Plain("Use it anyway", () => Do(Commands.UseAnyway, choice)), Rat()), Gold("Keep it out", () => Do(Commands.KeepOut, choice))
                ]);

            case NoticeKind.NewToVirusTotal when mod is not null:
                return new Card("New to VirusTotal", Look.Orange, true,
                    [About("No antivirus program has seen this file yet. The other scans found nothing. For a second opinion, scan it on RatScanner."), SmallWindow.Buttons(Rat(), Gold("Close", close))]);

            case NoticeKind.UnfamiliarSite when mod is not null:
                return new Card("Unfamiliar site", Look.Orange, true,
                [
                    P(mod.Held ? "It's held while Theseus scans it." : "Theseus is scanning it.", Look.OrangeText), About($"Came from {mod.CameFrom}, which isn't one of your trusted sites."), P("Is this mod on Modrinth or CurseForge? It's safer to get it there."),
                    SmallWindow.Buttons(Plain("Trust this site", () =>
                    {
                        string? site = Core.Scanning.Sites.FromUser(mod.CameFrom);
                        if (site is not null && !shell.Settings.TrustedSites.Contains(site))
                        {
                            shell.Set(s => s with { TrustedSites = [.. s.TrustedSites, site] });
                        }

                        close();
                    }), Plain("Find it on Modrinth", () => shell.Browse(Shell.OnModrinth(mod.Name)))), Gold("Close", close)
                ]);

            case NoticeKind.FakeSite when mod is not null:
                return new Card("Possible fake site", Look.Red, false,
                [
                    P("This site's name is almost the same as a real one.", Look.RedText), About("It's held and can't load until you choose."),
                    Facts(140, ("Came from", T(mod.CameFrom, Look.RedText)), ("Real site", T(mod.ImitatedSite, Look.GreenText))),
                    P("Fake sites often give out mods with malware in them. It's safest to delete it, even if the scan finds nothing."),
                    SmallWindow.Buttons(Plain("Keep it held", () => Do(Commands.KeepOut, choice)), Plain("Find the real one", () => shell.Browse(Shell.OnModrinth(mod.Name)))), Gold("Delete the mod", () => Do(Commands.DeleteMod, choice))
                ]);

            case NoticeKind.NewAbility when mod is not null:
            {
                var abilities = news.Fact("New").Split(", ", StringSplitOptions.RemoveEmptyEntries).Concat(news.Fact("Libraries").Split("; ", StringSplitOptions.RemoveEmptyEntries).SelectMany(l => l.Split(": ").Last().Split(", "))).Distinct().ToList();
                string before = news.Fact("Before"), version = news.Fact("Version"), can = string.Join(" and ", abilities.Take(2).Select(a => Abilities.GetValueOrDefault(a, ("do something new", "")).Item1));
                return new Card("Update has a new ability", Look.Orange, false,
                [
                    P(before.Length > 0 ? $"The update is on hold. You still have {before}." : "The update is on hold.", Look.OrangeText), About($"{(version.Length > 0 ? "Version " + version : "The new version")} can {can}. Your version can't."),
                    details ? Facts(140, (abilities.Count == 1 ? "New ability" : "New abilities", T(string.Join(", ", abilities.Select((a, i) => Abilities.GetValueOrDefault(a, ("", a)).Item2 is var w && i > 0 ? Small(w) : w)), Look.OrangeText)), ("Connects to", news.Fact("Connects").Length > 0 ? T(news.Fact("Connects")) : null),
                        ("Scanner", T(mod.Scanner.Text)), ("VirusTotal", Words.Engines(mod)), ("Modrinth", T(mod.Modrinth.Text))) : null,
                    details ? Explained("What this means", "It may just be a new feature. It can also mean the mod was hacked. If the mod's page doesn't mention it, keep your version.") : null,
                    SmallWindow.Buttons(Details(), Rat()), SmallWindow.Buttons(Plain("Update anyway", () => Do(Commands.UseAnyway, choice)), Gold(before.Length is > 0 and < 16 ? "Keep " + before : "Keep my version", () => Do(Commands.KeepOut, choice)))
                ]);
            }

            case NoticeKind.VirusTotalDown:
                return new Card("VirusTotal isn't responding", Look.Orange, false,
                [
                    Ui.Mixed(Look.OrangeText, 27, Ui.Count(n.Mods.Count), n.Mods.Count == 1 ? " new mod is held until it works again." : " new mods are held until it works again."),
                    P(n.Mods.Count == 1 ? "The other two Scan Methods found nothing wrong with it. Theseus keeps trying VirusTotal and will let it in once it passes." : "The other two Scan Methods found nothing wrong with them. Theseus keeps trying VirusTotal and will let them in once they pass."),
                    SmallWindow.Buttons(Plain(n.Mods.Count == 1 ? "Use it for now" : "Use them for now", () => Do(Commands.UseForNow)), Rat()), Gold("Keep waiting", close)
                ]);

            case NoticeKind.KeyStopped:
                return new Card("Key stopped working", Look.Orange, false, [P("VirusTotal didn't accept your key. New mods stay held until this is fixed."), SmallWindow.Buttons(Plain("Close", close), Gold("Open Settings", () => Go("Settings", "")))]);

            case NoticeKind.MinecraftStopped:
            {
                int left = news.Wait?.Mods.Count ?? n.Mods.Count;
                int closed = left == 0 ? news.Wait?.Closed?.Count ?? 0 : 0; // another program is using them
                return new Card("Minecraft was stopped", Look.Accent, false,
                [
                    Ui.Text(closed > 0 ? $"{When.Many(closed, "new mod")} can't be opened yet." : news.Wait is { FirstScan: true } ? $"Scanning your mods for the first time. {When.Many(left, "mod")} left." : $"Still scanning {When.Many(left, "mod")}.", Look.Title, line: 26), Ui.Progress(news.Wait?.Progress ?? 0.1, 12, "Scan progress"),
                    Ui.Row(12, Ui.Grow(Ui.Text(closed > 0 ? "Another program is using " + (closed == 1 ? "it" : "them") : news.Wait?.SecondsLeft is { } s ? When.About(s) + " left" : "Waiting for VirusTotal", Look.Quiet)), Ui.Button("Play anyway", () =>
                    {
                        if (news.Wait is { } wait)
                        {
                            shell.Show(new PlayWindow(shell, n.Folder, wait));
                        }
                    }, height: 44))
                ], Small: true);
            }

            case NoticeKind.ReadyToPlay:
                return new Card("Ready to play", Look.Green, true, [P("The scan finished. You can start Minecraft now."), Gold("Close", close)]);

            case NoticeKind.NoLongerFlagged:
                return new Card("No longer flagged", Look.Green, true, [P($"The programs that flagged {name} no longer do. It's still in Quarantine. You can restore it if you trust it."), SmallWindow.Buttons(Plain("Open Quarantine", () => Go("Mods", "quarantine")), Gold("Close", close))]);

            case NoticeKind.ModUpdates:
            {
                var lines = news.Fact("Mods").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                return new Card("Mod updates available", Look.Accent, true,
                [
                    Ui.Mixed(Look.Text, 27, Ui.Count(lines.Length, Look.AccentText), lines.Length == 1 ? " of your mods has a newer version for your Minecraft version." : " of your mods have newer versions for your Minecraft version."),
                    details ? SmallWindow.Inner(Ui.Rows(0, 12, lines.Take(8).Select(l => l.LastIndexOf(": ", StringComparison.Ordinal) is var at && at > 0 ? (l[..at], l[(at + 2)..]) : (l, "")).Select(l => (UIElement?)Ui.Row(12, Ui.Grow(Ui.Text(l.Item1, Look.Title)), Ui.Text(l.Item2, Look.Quiet)))
                        .Append(lines.Length > 8 ? Ui.Text($"{lines.Length - 8} more", Look.Quiet) : null)), 18, 6) : null,
                    details ? P("Theseus scans each new version before Minecraft can load it, and keeps your old one.") : null, SmallWindow.Buttons(Details(), Plain("Close", close), Gold("View updates", () => Go("Mods", "updates")))
                ]);
            }

            case NoticeKind.SettingsChanged:
            {
                var changes = news.Fact("Changes").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                int count = int.TryParse(news.Fact("Count"), out int c) ? c : changes.Length;
                if (news.Fact("PutBack") == "yes")
                {
                    return new Card("Your settings are back", Look.Accent, true, [Ui.Mixed(Look.Text, 27, "Minecraft crashed, and ", Ui.Count(count, Look.AccentText), count == 1 ? " of your settings was different. Theseus put it back." : " of your settings were different. Theseus put them back."), SmallWindow.Buttons(Plain("Open Backups", () => Go("Backups", "")), Gold("Close", close))]);
                }

                static (string Name, string Of, string Values) Part(string line)
                {
                    string[] parts = line.Split(", ");
                    return parts.Length < 3 ? (parts[0], parts.ElementAtOrDefault(1) ?? "", "") : (string.Join(", ", parts[..^2]), parts[^2], parts[^1]);
                }

                return new Card("Your settings changed", Look.Accent, false,
                [
                    Ui.Mixed(Look.Text, 27, "Minecraft crashed, and ", Ui.Count(count, Look.AccentText), count == 1 ? " of your settings is different now." : " of your settings are different now."),
                    news.Fact("CopyWhen") is { Length: > 0 } day && DateTime.TryParse(day, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var saved) ? P($"Your last saved copy is from {When.On(saved)} at {When.Time(saved)}.") : null,
                    details ? SmallWindow.Inner(Ui.Rows(0, 11, changes.Take(3).Select(Part).Select(p => (UIElement?)Ui.Row(12, Ui.Grow(Ui.Two(p.Name, p.Of)), Ui.Top(Ui.Text(p.Values, Look.Quiet, line: 25)))).Append(count > 3 ? Ui.Text($"{count - 3} more", Look.Quiet) : null)), 18, 4) : null,
                    details ? P("Putting them back only changes your settings, not your mods or worlds. Theseus saves the new ones first, in case you want them later.") : null,
                    SmallWindow.Buttons(Plain(details ? "Hide changes" : "See what changed", flip), Plain("Keep the new ones", close)), Gold("Put my settings back", () => Do(Commands.RestoreSettings, new CopyChoice(news.Fact("Copy"))))
                ]);
            }

            case NoticeKind.TurnedOff:
            {
                string by = news.Fact("By"), off = news.Fact("Off"), mods = news.Fact("Mods");
                bool same = mods == "no changes";
                string at = DateTime.TryParse(news.Fact("At"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var moment) ? $" at {When.Time(moment)}" : "";
                string seconds = int.TryParse(off, out int s) ? $" It was off for {(s < 120 ? When.Many(s, "second") : When.Many(s / 60, "minute"))}." : "";
                return new Card("Theseus was turned off", Look.Red, false,
                [
                    P(same ? "It's back on now. Your mods haven't changed." : "It's back on now. Some of your mods changed while it was off.", Look.RedText), P($"Another program turned it off{at}.{seconds}"),
                    details ? Facts(140, ("Turned off by", T(by.Length > 0 ? by + (news.Fact("StartedBy").Length > 0 ? ", started by " + news.Fact("StartedBy") : "") : "Windows couldn't say")), ("Also changed", news.Fact("AlsoChanged").Length > 0 ? T(news.Fact("AlsoChanged")) : null), ("Fixed", T("Yes, it's back on", Look.GreenText)),
                        ("Your mods", T(same ? "Checked again, no changes" : "Changed: " + mods, same ? Look.GreenText : Look.OrangeText))) : null,
                    details ? Explained("What to do", "If this wasn't you, run a full scan with your own virus protection, not Theseus. Malware often tries to turn off security programs first.") : null,
                    SmallWindow.Buttons(Details(), Plain("Report a problem", () => shell.Show(new ReportWindow(shell))), Gold("Close", close))
                ]);
            }

            case NoticeKind.Restarted:
                return new Card("Theseus restarted", Look.Orange, true, [P(news.Fact("Mods") is "" or "no changes" ? "Theseus crashed and started again. Your mods are still protected." : $"Theseus crashed and started again. These mods changed in the meantime, and were scanned: {news.Fact("Mods")}."), SmallWindow.Buttons(Plain("Report a problem", () => shell.Show(new ReportWindow(shell))), Gold("Close", close))]);

            case NoticeKind.Changed:
                return new Card("Something changed Theseus", Look.Red, false,
                [
                    P("Theseus put everything back.", Look.GreenText), P("Another program tried to change Theseus."), Facts(140, ("What", T(news.Fact("What"))), ("Program", news.Fact("By").Length > 0 ? T(news.Fact("By")) : null)),
                    details ? Explained("What to do", "If this wasn't you, run a full scan with your own virus protection, not Theseus. Malware often tries to turn off security programs first.") : null, SmallWindow.Buttons(Details(), Plain("Report a problem", () => shell.Show(new ReportWindow(shell))), Gold("Close", close))
                ]);

            case NoticeKind.InternetCutOff:
                return new Card("Internet cut off", Look.Orange, false, [P("Something is blocking Theseus from the internet, so it can't finish its scans."), news.Fact("By").Length > 0 ? Facts(140, ("Blocked by", T(news.Fact("By")))) : null, SmallWindow.Buttons(Plain("Report a problem", () => shell.Show(new ReportWindow(shell))), Gold("Close", close))]);

            case NoticeKind.SettingsReset:
                return new Card("Your settings were reset", Look.Orange, false, [P("Theseus's settings were damaged, and so was their saved copy. Theseus uses the recommended settings now, which protect you."), SmallWindow.Buttons(Plain("Open Settings", () => Go("Settings", "")), Gold("Close", close))]);

            case NoticeKind.TheseusUpdates:
            {
                int count = int.TryParse(news.Fact("Count"), out int c) ? c : 1;
                return new Card("Theseus updates", Look.Accent, true,
                [
                    P(count == 1 ? "1 part of Theseus has an update." : $"{count} parts of Theseus have updates."), details ? SmallWindow.Inner(T(news.Fact("Names"))) : null,
                    SmallWindow.Buttons(Details(), Ui.Choice("Later", ["Later", "Later: 1 day", "Later: 3 days", "Later: 7 days"], 0, i => Do(Commands.PartsLater, new DaysChoice(i switch { 2 => 3, 3 => 7, _ => 1 }))), Gold("View updates", () => Go("Built from", "")))
                ]);
            }

            case NoticeKind.TheseusUpdated:
                return new Card("Theseus is updated", Look.Accent, true, [P($"Theseus installed version {news.Fact("Version")} by itself. Your settings, Quarantine and backups are still there."), SmallWindow.Buttons(Plain("What's new", () => shell.Browse(Shell.GitHub + "/releases/latest")), Gold("Close", close))]);

            default:
                return null;
        }
    }

    private static readonly HashSet<string> Ticked = [];

    /// <summary>What an update can suddenly do: in a sentence, and by itself.</summary>
    private static readonly Dictionary<string, (string, string)> Abilities = new()
    {
        ["Internet"] = ("go online", "Goes online"), ["StartPrograms"] = ("start other programs", "Starts other programs"), ["LoadCode"] = ("load code from outside the mod", "Loads code from outside the mod"),
        ["NativeCode"] = ("run Windows code", "Runs Windows code"), ["LoginToken"] = ("read your Minecraft login", "Reads your Minecraft login"), ["TypeCommands"] = ("type commands for you", "Types commands for you"),
        ["ScreenOrKeys"] = ("see your screen or your keys", "Sees your screen or your keys"), ["Clipboard"] = ("read your clipboard", "Reads your clipboard"), ["Unscramble"] = ("unlock hidden data", "Unlocks hidden data"),
        ["ChangeMods"] = ("change other mods", "Changes other mods"), ["OtherAppsFolders"] = ("look in other programs' folders", "Looks in other programs' folders"), ["GiveOperator"] = ("give someone operator rights", "Gives someone operator rights")
    };
}
