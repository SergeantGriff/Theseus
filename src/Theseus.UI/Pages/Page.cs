using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Theseus.UI.Kit;

namespace Theseus.UI.Pages;

/// <summary>One page. It asks for what it shows, and only draws itself again when that's different.</summary>
internal abstract class Page(Shell shell)
{
    private string _last = "";
    private ScrollViewer? _view;

    protected Shell Shell => shell;
    protected IBrain Brain => shell.Brain;

    public FrameworkElement? View => _view;

    /// <summary>What to show on it, such as one mod.</summary>
    public virtual void Choose(string what) { }

    /// <summary>Asks for everything the page shows.</summary>
    protected abstract Task<object?> Ask();

    protected abstract UIElement Build();

    /// <summary>True when there's something new to draw.</summary>
    public async Task<bool> Load()
    {
        string now = JsonSerializer.Serialize(new { What = await Ask(), shell.Settings, shell.Status.Broken, shell.Status.Methods, shell.Status.Paused, shell.Status.InQuarantine, Attention = shell.Status.Attention.Select(a => a.Sha256), shell.Status.HasVirusTotalKey, shell.Status.VirusTotalKeyWorks, shell.Status.HasCurseForgeKey, shell.Status.DangerousRan });
        bool changed = now != _last;
        _last = now;
        return changed;
    }

    public void Draw() => Show(Build());

    /// <summary>Draws it again without asking, because the user chose something on it.</summary>
    protected void Again() => Draw();

    public void DrawLost()
    {
        _last = "";
        Show(Ui.Head("Theseus isn't running", "Its background service doesn't answer. Theseus starts it again by itself, which can take a few seconds."));
    }

    public void Forget() => (_last, _view) = ("", null);

    private void Show(UIElement what)
    {
        var inside = new Border { Padding = new Thickness(38, 36, 38, 24), Child = what };
        if (_view is null)
        {
            _view = Ui.Scroll(inside);
        }
        else
        {
            _view.Content = inside; // it stays where it was scrolled to
        }
    }

    /// <summary>Something that stays the same while the page is drawn again, such as a search field with the keyboard in it.</summary>
    protected static T Keep<T>(T what) where T : FrameworkElement
    {
        switch (what.Parent)
        {
            case Panel panel:
                panel.Children.Remove(what);
                break;
            case Decorator one:
                one.Child = null;
                break;
        }

        return what;
    }
}
