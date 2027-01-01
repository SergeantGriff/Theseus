using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Theseus.Core.Talk;
using Theseus.UI.Kit;
using Theseus.UI.Pages;
using Theseus.UI.Windows;

namespace Theseus.UI.Notices;

/// <summary>The shield by the clock. It's red when something needs attention.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const int Message = 0x8001;

    private readonly Shell _shell;
    private readonly Action _closeWindow;
    private readonly HwndSource _window;
    private readonly IntPtr _gold, _red;
    private readonly uint _taskbarAgain = RegisterWindowMessageW("TaskbarCreated");
    private Window? _menu;
    private string _last = "";

    public TrayIcon(Shell shell, Action closeWindow)
    {
        (_shell, _closeWindow) = (shell, closeWindow);
        _window = new HwndSource(new HwndSourceParameters("Theseus tray") { Width = 0, Height = 0, WindowStyle = 0 });
        _window.AddHook(Listen);
        int size = GetSystemMetrics(49);
        (_gold, _red) = (Load("Theseus.ico", size), Load("Theseus-red.ico", size));
        Show(0);
        _shell.Changed += Update;
        Update();
    }

    // Windows makes an icon out of the part of the .ico that fits best.
    private static IntPtr Load(string name, int size)
    {
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/Theseus;component/Assets/" + name))!.Stream;
        using var all = new MemoryStream();
        file.CopyTo(all);
        byte[] data = all.ToArray();
        int count = BitConverter.ToUInt16(data, 4), best = 0, bestSize = 0;
        for (int i = 0; i < count; i++)
        {
            int at = 6 + (16 * i), wide = data[at] == 0 ? 256 : data[at];
            if (wide != 256 && (bestSize == 0 || (bestSize < size ? wide > bestSize : wide >= size && wide < bestSize)))
            {
                (best, bestSize) = (at, wide);
            }
        }

        int length = BitConverter.ToInt32(data, best + 8), from = BitConverter.ToInt32(data, best + 12);
        return CreateIconFromResourceEx(data[from..(from + length)], length, true, 0x30000, size, size, 0);
    }

    public void Update()
    {
        var s = _shell.Status;
        bool attention = NeedsAttention(s);
        string text = "Theseus: " + Headline(s);
        if (text + attention != _last)
        {
            _last = text + attention;
            Show(1);
        }
    }

    public static bool NeedsAttention(StatusAnswer s) => s.Attention.Count > 0 || s.DangerousRan || DashboardPage.State(s).Title != "You're protected";

    public static string Headline(StatusAnswer s) => s.DangerousRan ? "A dangerous mod ran" : s.Attention.Count > 0 ? When.Many(s.Attention.Count, "mod") + (s.Attention.Count == 1 ? " needs attention" : " need attention") : DashboardPage.State(s).Title;

    private void Show(int what)
    {
        var data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(), Window = _window.Handle, Id = 1, Flags = 1 | 2 | 4 | 0x80, Callback = Message, Icon = NeedsAttention(_shell.Status) ? _red : _gold,
            Text = ("Theseus: " + Headline(_shell.Status)) is { Length: <= 127 } t ? t : "Theseus"
        };
        _ = Shell_NotifyIconW(what, ref data);
        if (what == 0)
        {
            data.Version = 4;
            _ = Shell_NotifyIconW(4, ref data);
        }
    }

    private IntPtr Listen(IntPtr window, int message, IntPtr a, IntPtr b, ref bool handled)
    {
        if (message == Message)
        {
            switch ((int)(b.ToInt64() & 0xFFFF))
            {
                case 0x400 or 0x401: // a click, or Enter with the keyboard
                    _shell.Open("", "");
                    break;
                case 0x7B:
                    OpenMenu();
                    break;
            }

            handled = true;
        }
        else if (message == (int)_taskbarAgain)
        {
            Show(0); // Windows started its taskbar again, and forgot every icon
        }

        return IntPtr.Zero;
    }

    /// <summary>What's in the menu that a right click opens.</summary>
    public static PixelBox Menu(StatusAnswer s, Action<string> chosen)
    {
        bool attention = NeedsAttention(s);
        var all = new StackPanel();
        var head = Ui.Text(Headline(s), attention ? Look.RedText : Look.GreenText, line: 24);
        head.Margin = new Thickness(16, 8, 16, 12);
        all.Children.Add(head);
        void Item(string name, UIElement? right = null, string? below = null, bool first = false)
        {
            var color = first ? Look.OnAccent : Look.Text;
            var words = below is null ? Ui.Text(name, color, line: 24) : Ui.Mixed(color, 24, name, Ui.Break(), Ui.In(Look.Quiet, below));
            var item = Ui.RowButton(name, Ui.Row(20, Ui.Grow(words), right), Ui.Pad(16, 11), false, () => chosen(name));
            (item.Fill, item.FillOver) = (first ? Look.Accent : Brushes.Transparent, first ? null : Look.Button);
            all.Children.Add(item);
        }

        Item("Open Theseus", first: true);
        Item("Scan now");
        Item("Quarantine", Ui.Text(s.InQuarantine.ToString(System.Globalization.CultureInfo.InvariantCulture), s.InQuarantine > 0 ? Look.RedText : Look.Quiet));
        all.Children.Add(Ui.Divider());
        Item("Report a problem");
        all.Children.Add(Ui.Divider());
        Item("Close window", below: "Theseus keeps running here");
        KeyboardNavigation.SetDirectionalNavigation(all, KeyboardNavigationMode.Cycle);
        return Ui.Box(Look.Menu, 8, new Thickness(8, 10, 8, 10), all);
    }

    private void OpenMenu()
    {
        _menu?.Close();
        var body = Menu(_shell.Status, chosen =>
        {
            _menu?.Close();
            switch (chosen)
            {
                case "Open Theseus":
                    _shell.Open("", "");
                    break;
                case "Scan now":
                    _shell.Ask(Commands.FullScan);
                    _shell.Open("Scan", "");
                    break;
                case "Quarantine":
                    _shell.Open("Mods", "quarantine");
                    break;
                case "Report a problem":
                    _shell.Show(new ReportWindow(_shell));
                    break;
                default:
                    _closeWindow();
                    break;
            }
        });
        body.Width = 440;
        body.Margin = new Thickness(12);
        body.Effect = SmallWindow.Shadow();
        var menu = new Window { Title = "Theseus menu", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, Content = body, Left = -5000 };
        AutomationProperties.SetName(menu, "Theseus menu");
        bool closing = false;
        menu.Closing += (_, _) => closing = true;
        menu.Deactivated += (_, _) =>
        {
            if (!closing)
            {
                menu.Close();
            }
        };
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                menu.Close();
            }
        };
        _menu = menu;
        menu.Show();
        _ = GetCursorPos(out var at);
        var scale = PresentationSource.FromVisual(menu)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var here = scale.Transform(new Point(at.X, at.Y));
        var room = SystemParameters.WorkArea;
        menu.Left = Math.Clamp(here.X - menu.ActualWidth + 20, room.Left, Math.Max(room.Left, room.Right - menu.ActualWidth));
        menu.Top = Math.Clamp(here.Y - menu.ActualHeight, room.Top, Math.Max(room.Top, room.Bottom - menu.ActualHeight));
        _ = SetForegroundWindow(new WindowInteropHelper(menu).Handle);
        menu.Activate();
        menu.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    public void Dispose()
    {
        _shell.Changed -= Update;
        Show(2);
        _window.Dispose();
        _ = DestroyIcon(_gold);
        _ = DestroyIcon(_red);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public IntPtr Window;
        public int Id, Flags, Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Text;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;
        public int InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    private struct Place
    {
        public int X, Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(int what, ref IconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconFromResourceEx(byte[] data, int size, [MarshalAs(UnmanagedType.Bool)] bool icon, int version, int width, int height, int flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int what);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Place at);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
