using System;
using System.Globalization;
using System.IO;
using System.Windows;
using Clipcat.Models;
using Clipcat.Services;
using Forms = System.Windows.Forms;

namespace Clipcat.Views;

public partial class SettingsWindow : Window
{
    public AppSettings UpdatedSettings { get; private set; }
    private readonly string _originalTheme;
    private bool _isInitializing;
    private bool _didSave;

    public SettingsWindow(string endpoint, AppSettings currentSettings)
    {
        _originalTheme = string.IsNullOrWhiteSpace(currentSettings.Theme) ? "System" : currentSettings.Theme;
        _isInitializing = true;
        InitializeComponent();
        WindowChromeSizingHelper.AttachTaskbarAwareMaximize(this);
        EndpointValue.Text = BuildEndpointPrefix(endpoint);
        PortTextBox.Text = NormalizePort(currentSettings.Port).ToString(CultureInfo.InvariantCulture);
        CopyToClipboardCheck.IsChecked = currentSettings.CopyToClipboard;
        SaveToFolderCheck.IsChecked = currentSettings.SaveToFolder;
        PreviewOff.IsChecked = !currentSettings.ShowPreview;
        PreviewSingle.IsChecked = currentSettings.ShowPreview && currentSettings.ReusePreviewWindow;
        PreviewMultiple.IsChecked = currentSettings.ShowPreview && !currentSettings.ReusePreviewWindow;
        AutoStartWithWindowsCheck.IsChecked = currentSettings.AutoStartWithWindows;

        var defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Clipcat");
        SaveFolderText.Text = string.IsNullOrWhiteSpace(currentSettings.SaveFolderPath) ? defaultFolder : currentSettings.SaveFolderPath;

        UpdatedSettings = new AppSettings
        {
            CopyToClipboard = currentSettings.CopyToClipboard,
            SaveToFolder = currentSettings.SaveToFolder,
            ShowPreview = currentSettings.ShowPreview,
            ReusePreviewWindow = currentSettings.ReusePreviewWindow,
            AutoStartWithWindows = currentSettings.AutoStartWithWindows,
            Port = NormalizePort(currentSettings.Port),
            SaveFolderPath = SaveFolderText.Text,
            PairingKeyBase64 = currentSettings.PairingKeyBase64,
            Theme = currentSettings.Theme
        };

        switch (_originalTheme)
        {
            case "Light":
                ThemeLightRadio.IsChecked = true;
                break;
            case "Dark":
                ThemeDarkRadio.IsChecked = true;
                break;
            default:
                ThemeSystemRadio.IsChecked = true;
                break;
        }

        _isInitializing = false;
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || UpdatedSettings == null)
        {
            return;
        }

        if (sender is System.Windows.Controls.RadioButton radio && radio.Content != null)
        {
            UpdatedSettings.Theme = radio.Content.ToString() ?? "System";
            App.ApplyTheme(UpdatedSettings.Theme);
        }
    }

    private void BrowseButton_OnClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog();
        dialog.Description = "Choose folder for saved images";
        dialog.InitialDirectory = SaveFolderText.Text;
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            SaveFolderText.Text = dialog.SelectedPath;
        }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        App.ApplyTheme(_originalTheme);
        DialogResult = false;
        Close();
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(PortTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535)
        {
            System.Windows.MessageBox.Show(this, "Enter a valid TCP port between 1 and 65535.", "Clipcat Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdatedSettings = new AppSettings
        {
            CopyToClipboard = CopyToClipboardCheck.IsChecked == true,
            SaveToFolder = SaveToFolderCheck.IsChecked == true,
            ShowPreview = PreviewOff.IsChecked != true,
            ReusePreviewWindow = PreviewSingle.IsChecked == true,
            AutoStartWithWindows = AutoStartWithWindowsCheck.IsChecked == true,
            Port = port,
            SaveFolderPath = SaveFolderText.Text?.Trim(),
            PairingKeyBase64 = UpdatedSettings?.PairingKeyBase64,
            Theme = (ThemeLightRadio.IsChecked == true) ? "Light" : 
                    (ThemeDarkRadio.IsChecked == true) ? "Dark" : "System"
        };

        _didSave = true;

        DialogResult = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (!_didSave)
        {
            App.ApplyTheme(_originalTheme);
        }

        base.OnClosed(e);
    }

    private static int NormalizePort(int port)
    {
        return port is >= 1 and <= 65535 ? port : 8080;
    }

    private static string BuildEndpointPrefix(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return "127.0.0.1:";
        }

        var separatorIndex = endpoint.LastIndexOf(':');
        if (separatorIndex <= 0)
        {
            return endpoint.Trim() + ":";
        }

        return endpoint[..separatorIndex].Trim() + ":";
    }
}
