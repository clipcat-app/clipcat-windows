using Hardcodet.Wpf.TaskbarNotification;

namespace Clipcat.Services;

public sealed class ToastService
{
    private readonly TaskbarIcon _trayIcon;

    public ToastService(TaskbarIcon trayIcon)
    {
        _trayIcon = trayIcon;
    }

    public void ShowCopiedToast()
    {
        _trayIcon.ShowBalloonTip("Clipcat", "Image Copied to Clipboard", BalloonIcon.Info);
    }

    public void ShowInfo(string message)
    {
        _trayIcon.ShowBalloonTip("Clipcat", message, BalloonIcon.Info);
    }

    public void ShowError(string message)
    {
        _trayIcon.ShowBalloonTip("Clipcat", message, BalloonIcon.Error);
    }
}
