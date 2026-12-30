using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Clipcat.Models;
using Clipcat.Views;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using RadioButton = System.Windows.Controls.RadioButton;

internal static class Program
{
    // Exercise real WPF windows without starting the tray, singleton mutex or TCP server.
    private sealed class TestApp : Clipcat.App
    {
        protected override void OnStartup(StartupEventArgs e) { }
    }

    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Click(Window window, string name) =>
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [STAThread]
    static void Main()
    {
        var app = new TestApp();
        app.InitializeComponent();
        Clipcat.App.ApplyTheme("Dark");
        var folder = Directory.CreateTempSubdirectory("clipcat-preview-");
        var settings = new AppSettings { CopyToClipboard = false,
            SaveFolderPath = folder.FullName, Theme = "Dark" };
        Check(settings.ShowPreview && !settings.ReusePreviewWindow, "Default preview behavior changed");
        foreach (var mode in new[] { "PreviewMultiple", "PreviewOff", "PreviewSingle" })
        {
            var dialog = new SettingsWindow("127.0.0.1:8080", settings);
            dialog.ContentRendered += (_, _) =>
            {
                var previous = !settings.ShowPreview ? "PreviewOff" : settings.ReusePreviewWindow ? "PreviewSingle" : "PreviewMultiple";
                Check(((RadioButton)dialog.FindName(previous)).IsChecked == true, "Incorrect initial mode");
                ((RadioButton)dialog.FindName(mode)).IsChecked = true;
                Check(((RadioButton)dialog.FindName("ThemeDarkRadio")).IsChecked == true, "Theme lost");
                typeof(SettingsWindow).GetMethod("SaveButton_OnClick", Hidden)!.Invoke(dialog, [dialog, new RoutedEventArgs()]);
            };
            Check(dialog.ShowDialog() == true, "Settings not saved");
            settings = dialog.UpdatedSettings;
            Check(settings.ShowPreview == (mode != "PreviewOff") && settings.ReusePreviewWindow == (mode == "PreviewSingle"), mode);
        }
        Console.WriteLine("PASS settings round trip and theme independence");
        typeof(Clipcat.App).GetField("_settings", Hidden)!.SetValue(app, settings);
        var process = typeof(Clipcat.App).GetMethod("ProcessIncomingImage", Hidden)!;
        void Photo(int width)
        {
            var source = BitmapSource.Create(width, 50, 96, 96, PixelFormats.Bgra32, null,
                Enumerable.Repeat((byte)255, width * 50 * 4).ToArray(), width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            process.Invoke(app, [stream.ToArray()]);
        }
        ImagePreviewWindow[] Windows() => app.Windows.OfType<ImagePreviewWindow>().ToArray();
        ImagePreviewWindow Current() => Windows().Single();
        int Width() => ((BitmapSource)((Image)Current().FindName("PreviewImage")).Source).PixelWidth;
        nint Handle() => new WindowInteropHelper(Current()).Handle;
        Photo(101);
        var first = Current();
        var handle = Handle();
        Check(handle != 0 && first.IsVisible, "Preview not visible");
        for (int i = 102; i <= 110; i++)
        {
            Photo(i);
            Check(Handle() == handle && Width() == i, "Window or displayed bitmap mismatch");
        }
        Console.WriteLine("PASS ten PNGs, same HWND, latest displayed");
        void Rotate() => typeof(ImagePreviewWindow).GetMethod("RotateLeftButton_OnClick", Hidden)!
            .Invoke(Current(), [Current(), new RoutedEventArgs()]);
        Rotate();
        var rotated = (BitmapSource)((Image)first.FindName("PreviewImage")).Source;
        Check(rotated.PixelWidth < rotated.PixelHeight, "Rotation failed");
        Photo(111);
        Photo(112);
        Check(ReferenceEquals(rotated, ((Image)Current().FindName("PreviewImage")).Source) && Handle() == handle, "Edit lost");
        Click(first, "SaveButton");
        var file = folder.GetFiles("*.jpg").Single();
        using (var stream = file.OpenRead())
        {
            var saved = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check(saved.PixelWidth == rotated.PixelWidth && saved.PixelHeight == rotated.PixelHeight, "Wrong image saved");
        }
        file.Delete();
        folder.Delete();
        Check(Width() == 112, "Latest pending photo missing");
        Rotate();
        Photo(113);
        Click(first, "ShowLatestButton");
        Check(Width() == 113 && Handle() == handle, "Explicit discard failed");
        first.Close();
        Photo(114);
        Check(Current() != first && Width() == 114, "Reopen failed");
        Current().Close();
        settings.ShowPreview = false;
        Photo(115);
        Check(Windows().Length == 0, "Disabled preview opened");
        settings.ShowPreview = true;
        settings.ReusePreviewWindow = false;
        Photo(116);
        Photo(117);
        Check(Windows().Length == 2, "Multiple windows regression");
        foreach (var window in Windows()) window.Close();
        Console.WriteLine("PASS edit protection, save, discard, reopen, disabled and multiple modes");
    }
}
