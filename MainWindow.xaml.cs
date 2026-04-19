using System.Windows;
using Clipcat.Services;

namespace Clipcat;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        WindowChromeSizingHelper.AttachTaskbarAwareMaximize(this);
    }
}