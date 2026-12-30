using System.Windows;
using System.Windows.Media.Imaging;
using Clipcat.Services;

namespace Clipcat.Views;

public partial class PairingWindow : Window
{
    public PairingWindow(BitmapSource qrBitmapSource, string payloadJson)
    {
        InitializeComponent();
        WindowChromeSizingHelper.AttachTaskbarAwareMaximize(this);
        QrImage.Source = qrBitmapSource;
        _ = payloadJson;
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    public void UpdateQr(BitmapSource qrBitmapSource)
    {
        QrImage.Source = qrBitmapSource;
    }
}
