using System.Windows;
using Theseus.Core;

namespace Theseus.UI;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {Product.Version}, unfinished";
    }
}
