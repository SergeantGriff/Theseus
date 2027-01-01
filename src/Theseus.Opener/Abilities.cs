using System.Text.RegularExpressions;

namespace Theseus.Opener;

/// <summary>What a mod can do. The update check compares these between two versions.</summary>
internal enum Ability { Internet, StartPrograms, LoadCode, NativeCode, LoginToken, TypeCommands, ScreenOrKeys, Clipboard, Unscramble, ChangeMods, OtherAppsFolders, GiveOperator }

/// <summary>Looks at what code uses, and says which abilities that gives it. From the tested research script (powers.py).</summary>
internal static class Abilities
{
    private static readonly (Ability Ability, Regex Uses)[] ByUse =
    [
        (Ability.Internet, Rule(@"^(java/net/(URL\.open|URLConnection|HttpURLConnection|Socket\.|ServerSocket|DatagramSocket|http/HttpClient)|javax/net/ssl/|java/nio/channels/(Async)?(Server)?SocketChannel\.(open|connect)|org/apache/http/|okhttp3/|io/netty/bootstrap/|org/java_websocket/|java/net/InetAddress\.getBy)")),
        (Ability.StartPrograms, Rule(@"^(java/lang/ProcessBuilder\.|java/lang/Runtime\.exec)")),
        (Ability.LoadCode, Rule(@"^(java/net/URLClassLoader\.|java/lang/ClassLoader\.defineClass|java/lang/invoke/MethodHandles\$Lookup\.define|java/lang/instrument/|com/sun/tools/attach/|javax/script/|jdk/jshell/|java/util/jar/JarInputStream\.)|\.defineClass\(")),
        (Ability.NativeCode, Rule(@"^(java/lang/System\.load|java/lang/Runtime\.load|com/sun/jna/(Native|Library|NativeLibrary|Function)\.|java/lang/foreign/(Linker|SymbolLookup)\.)")),
        (Ability.LoginToken, Rule(@"(\.getAccessToken\(|\.method_1674\(|\.func_148254_d\(|\.m_92547_\(|\.func_111286_b\(|\.getSessionId\(|net/minecraft/client/User\.accessToken|class_320\.field_1983)")),
        (Ability.TypeCommands, Rule(@"(\.sendChatCommand\(|\.sendCommand\(|\.method_45730\(|\.method_45731\(|\.method_45729\(|\.sendUnsignedCommand\(|\.sendChatMessage\(|ClientPacketListener\.sendChat\()")),
        (Ability.ScreenOrKeys, Rule(@"^(java/awt/Robot\.|org/jnativehook/|com/github/kwhat/jnativehook)")),
        (Ability.Clipboard, Rule(@"(java/awt/datatransfer/Clipboard\.|Toolkit\.getSystemClipboard|glfwGetClipboardString|KeyboardHandler\.getClipboard|class_309\.method_1460)")),
        (Ability.Unscramble, Rule(@"^javax/crypto/Cipher\.")),

        // The second half is the other way to write in a .jar. The research found that the first one alone misses it.
        (Ability.ChangeMods, Rule(@"^(java/util/zip/ZipOutputStream|java/util/jar/JarOutputStream)\.<init>|^java/nio/file/FileSystems\.newFileSystem\(")),
        (Ability.GiveOperator, Rule(@"(net/minecraft/server/players/PlayerList\.op\(|class_3324\.method_14582\(|PlayerList\.m_5749_\(|PlayerList\.func_152605_a\()"))
    ];

    private static readonly (Ability Ability, Regex Text)[] ByText =
    [
        (Ability.OtherAppsFolders, Rule(@"(?i)(\bAPPDATA\b|LOCALAPPDATA|AppData[\\/]|Application Support|User Data[\\/]|leveldb|\.ssh[\\/]|wallet\.dat|launcher_accounts|accounts\.json|\\Startup\\|LaunchAgents|CurrentVersion\\Run)")),
        (Ability.GiveOperator, Rule(@"(?i)^(/op(\s|$)|op\s+(\S+\s*)?$)"))
    ];

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Adds every ability this piece of code has.</summary>
    public static void Find(ClassFile code, ISet<Ability> found)
    {
        Look(ByUse, code.Uses, found);
        Look(ByText, code.Texts, found);
    }

    private static void Look((Ability Ability, Regex Rule)[] rules, IReadOnlyList<string> words, ISet<Ability> found)
    {
        foreach (var (ability, rule) in rules)
        {
            if (!found.Contains(ability) && words.Any(rule.IsMatch))
            {
                found.Add(ability);
            }
        }
    }
}
