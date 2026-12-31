using System.Text;
using Theseus.Core.Windows;

namespace Theseus.Core.Games;

/// <summary>Tells whether a Java program is Minecraft, and which game folder it uses, from how it was started.</summary>
public static class GameCommand
{
    // The class that each kind of Minecraft starts from, and the ones that launchers put in front of it.
    private static readonly HashSet<string> MainClasses = new(StringComparer.Ordinal)
    {
        "net.minecraft.client.main.Main", "net.minecraft.client.Minecraft", "net.minecraft.launchwrapper.Launch",
        "net.fabricmc.loader.impl.launch.knot.KnotClient", "net.fabricmc.loader.launch.knot.KnotClient",
        "org.quiltmc.loader.impl.launch.knot.KnotClient",
        "cpw.mods.bootstraplauncher.BootstrapLauncher", "cpw.mods.modlauncher.Launcher",
        "net.minecraftforge.bootstrap.ForgeBootstrap", "net.neoforged.fml.startup.Client", "net.neoforged.fml.startup.FMLClient",
        "org.prismlauncher.EntryPoint", "org.multimc.EntryPoint", "org.polymc.EntryPoint",
        "com.modrinth.theseus.MinecraftLaunch"
    };

    private const int MostArgumentFile = 4 << 20;

    /// <summary>Java's options whose value is the next word.</summary>
    private static readonly HashSet<string> TakesNext = new(StringComparer.Ordinal)
    {
        "-cp", "-classpath", "--class-path", "-p", "--module-path", "--upgrade-module-path", "--add-modules", "--add-exports", "--add-opens",
        "--add-reads", "--limit-modules", "--patch-module", "--enable-native-access", "--source"
    };

    /// <summary>The game folder, or null when it isn't Minecraft.</summary>
    /// <param name="commandLine">The whole command line, as Windows keeps it.</param>
    /// <param name="folder">The folder it was started in. Some launchers only say it this way.</param>
    public static string? GameFolder(string commandLine, string folder)
    {
        var words = WithArgumentFiles([.. Split(commandLine).Skip(1)], folder);
        string? main = MainClass(words, out int at), game = null;
        for (int i = Math.Max(at, 0); i < words.Count; i++)
        {
            if (words[i] == "--gameDir" && i + 1 < words.Count)
            {
                game = words[i + 1];
            }
            else if (words[i].StartsWith("--gameDir=", StringComparison.Ordinal))
            {
                game = words[i]["--gameDir=".Length..];
            }
        }

        bool minecraft = (main is not null && MainClasses.Contains(main)) || (game is not null && words.Contains("--assetsDir"));
        if (!minecraft)
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(string.IsNullOrEmpty(game) ? folder : game, folder);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // The first word that isn't an option is the class it starts from. "module/class" is a class inside a module.
    private static string? MainClass(List<string> words, out int at)
    {
        for (at = 0; at < words.Count; at++)
        {
            string word = words[at];
            if (word is "-m" or "--module" && at + 1 < words.Count)
            {
                at++;
                return words[at][(words[at].IndexOf('/') + 1)..];
            }

            if (word == "-jar")
            {
                return null;
            }

            if (TakesNext.Contains(word))
            {
                at++;
            }
            else if (!word.StartsWith('-') && !word.StartsWith('@'))
            {
                return word;
            }
        }

        at = -1;
        return null;
    }

    // "@file" stands for everything written in that file. Java only does that in front of the main class.
    private static List<string> WithArgumentFiles(List<string> words, string folder)
    {
        var all = new List<string>();
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].StartsWith("@@", StringComparison.Ordinal))
            {
                all.Add(words[i][1..]);
            }
            else if (words[i].StartsWith('@') && MainClass(all, out _) is null)
            {
                try
                {
                    var file = new FileInfo(Path.GetFullPath(words[i][1..], folder));
                    if (file.FullName.StartsWith(@"\\", StringComparison.Ordinal))
                    {
                        continue; // not from another computer
                    }

                    all.AddRange(UserRights.Run(() => file.Length) <= MostArgumentFile ? SplitArgumentFile(UserRights.Run(() => File.ReadAllText(file.FullName))) : []);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    all.Add(words[i]);
                }
            }
            else
            {
                all.Add(words[i]);
            }
        }

        return all;
    }

    /// <summary>Splits a command line the way Windows programs do.</summary>
    internal static List<string> Split(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\')
            {
                int n = 1;
                while (i + n < line.Length && line[i + n] == '\\')
                {
                    n++;
                }

                bool quoteNext = i + n < line.Length && line[i + n] == '"';
                word.Append('\\', quoteNext ? n / 2 : n);
                any = true;
                i += n - 1;
                if (quoteNext && n % 2 == 1)
                {
                    word.Append('"');
                    i++;
                }
            }
            else if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (!quoted && c is ' ' or '\t')
            {
                if (any)
                {
                    words.Add(word.ToString());
                }

                word.Clear();
                any = false;
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    /// <summary>Splits an argument file the way Java does: with quotes, backslashes inside quotes, and # for notes.</summary>
    internal static List<string> SplitArgumentFile(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool any = false;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length)
                {
                    c = text[++i];
                    if (c is '\r' or '\n')
                    {
                        // The line goes on, without the spaces in front of the next part.
                        while (i + 1 < text.Length && text[i + 1] is ' ' or '\t' or '\r' or '\n' or '\f')
                        {
                            i++;
                        }

                        continue;
                    }

                    word.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'f' => '\f', _ => c });
                }
                else if (c == quote || c is '\r' or '\n')
                {
                    quote = '\0';
                }
                else
                {
                    word.Append(c);
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                any = true;
            }
            else if (c == '#' && !any)
            {
                while (i + 1 < text.Length && text[i + 1] is not ('\r' or '\n'))
                {
                    i++;
                }
            }
            else if (c is ' ' or '\t' or '\r' or '\n' or '\f')
            {
                if (any)
                {
                    words.Add(word.ToString());
                }

                word.Clear();
                any = false;
            }
            else
            {
                word.Append(c);
                any = true;
            }
        }

        if (any)
        {
            words.Add(word.ToString());
        }

        return words;
    }
}
