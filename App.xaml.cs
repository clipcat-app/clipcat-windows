using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Shell;
using Clipcat.Services;
using Clipcat.Views;
using Hardcodet.Wpf.TaskbarNotification;
using System.Windows;
using Microsoft.Win32;
using Clipcat.Models;
using System.Threading;

namespace Clipcat;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
	private TaskbarIcon? _trayIcon;
	private TcpImageServer? _server;
	private ToastService? _toastService;
	private byte[]? _key;
	private AppSettings _settings = new();
	private string _localIp = "127.0.0.1";
	private int _activePort;
	private int _requestedPort;
	private bool _networkErrorReported;
	private DateTime _lastServerErrorShownUtc = DateTime.MinValue;
	private readonly System.Windows.Threading.DispatcherTimer _networkTimer = new() { Interval = TimeSpan.FromSeconds(5) };
	private Mutex? _singleInstanceMutex;
	private PairingWindow? _pairingWindow;
	private SettingsWindow? _settingsWindow;
	private const string StartupRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
	private const string StartupRunValueName = "Clipcat";

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);

		_singleInstanceMutex = new Mutex(initiallyOwned: true, name: @"Local\Clipcat.Windows.SingleInstance", createdNew: out var isFirstInstance);
		if (!isFirstInstance)
		{
			Shutdown();
			return;
		}

		_settings = SettingsService.Load();
		SyncAutoStartSettingWithWindowsStartup();
		ApplyTheme(_settings.Theme ?? "System");

		_key = ResolveOrCreateKey();
		_trayIcon = CreateTrayIcon();
		_toastService = new ToastService(_trayIcon);
		if (!TryApplyAutoStartSetting(_settings.AutoStartWithWindows, out var startupErrorMessage))
		{
			_toastService.ShowError(startupErrorMessage);
		}

		_networkTimer.Tick += async (_, _) => await RefreshNetworkAsync();
		_networkTimer.Start();
		_ = RefreshNetworkAsync();
	}

	protected override async void OnExit(ExitEventArgs e)
	{
		_networkTimer.Stop();
		if (_server is not null)
		{
			await _server.DisposeAsync();
		}

		if (_singleInstanceMutex is not null)
		{
			_singleInstanceMutex.ReleaseMutex();
			_singleInstanceMutex.Dispose();
			_singleInstanceMutex = null;
		}

		_trayIcon?.Dispose();
		base.OnExit(e);
	}

	private TaskbarIcon CreateTrayIcon()
	{
		BitmapSource iconSource;
		try
		{
			// Load icon from Assets folder for the tray specifically
			var iconPath = new Uri("pack://application:,,,/Assets/clipcat-tray.ico");
			var bitmap = new BitmapImage(iconPath);
			iconSource = bitmap;
		}
		catch
		{
			// Fallback to system icon if asset icon not found
			var hIcon = SystemIcons.Application.Handle;
			iconSource = Imaging.CreateBitmapSourceFromHIcon(
				hIcon,
				System.Windows.Int32Rect.Empty,
				BitmapSizeOptions.FromEmptyOptions());
		}
		iconSource.Freeze();

		var contextMenu = new ContextMenu();
		contextMenu.Items.Add(CreateMenuItem("Show Pairing QR", (_, _) => ShowPairingQr()));
		contextMenu.Items.Add(CreateMenuItem("Settings", (_, _) => ShowSettings()));
		contextMenu.Items.Add(new Separator());
		contextMenu.Items.Add(CreateMenuItem("Exit", (_, _) => Shutdown()));

		return new TaskbarIcon
		{
			IconSource = iconSource,
			ToolTipText = "Clipcat",
			ContextMenu = contextMenu
		};
	}

	private static MenuItem CreateMenuItem(string header, RoutedEventHandler onClick)
	{
		var item = new MenuItem { Header = header };
		item.Click += onClick;
		return item;
	}

	private void ShowPairingQr()
	{
		if (_key is null)
		{
			return;
		}

		if (_pairingWindow is not null)
		{
			RestoreAndActivateWindow(_pairingWindow);
			return;
		}

		var qr = QrPairingService.CreateQr(_localIp, _activePort, _key);
		_pairingWindow = new PairingWindow(qr.Qr, qr.JsonPayload);
		_pairingWindow.Closed += (_, _) => _pairingWindow = null;
		_pairingWindow.Show();
		_pairingWindow.Activate();
	}

	private async void ShowSettings()
	{
		if (_settingsWindow is not null)
		{
			RestoreAndActivateWindow(_settingsWindow);
			return;
		}

		_settingsWindow = new SettingsWindow($"{_localIp}:{_activePort}", _settings);
		if (_settingsWindow.ShowDialog() == true)
		{
			var previousPort = _settings.Port;
			var previousAutoStart = _settings.AutoStartWithWindows;
			var existingKey = _settings.PairingKeyBase64;
			_settings = _settingsWindow.UpdatedSettings;
			if (string.IsNullOrWhiteSpace(_settings.PairingKeyBase64))
			{
				_settings.PairingKeyBase64 = existingKey;
			}

			if (previousAutoStart != _settings.AutoStartWithWindows &&
				!TryApplyAutoStartSetting(_settings.AutoStartWithWindows, out var autoStartErrorMessage))
			{
				_settings.AutoStartWithWindows = previousAutoStart;
				_toastService?.ShowError(autoStartErrorMessage);
			}

			SettingsService.Save(_settings);

			if (GetConfiguredPort(previousPort) != GetConfiguredPort(_settings.Port))
			{
				await RefreshNetworkAsync();
			}

			_toastService?.ShowInfo("Settings saved");
		}

		_settingsWindow = null;
	}

	private static void RestoreAndActivateWindow(Window window)
	{
		if (window.WindowState == WindowState.Minimized)
		{
			window.WindowState = WindowState.Normal;
		}

		window.Show();
		window.Activate();
	}

	private async Task RefreshNetworkAsync()
	{
		var previous = _server;
		var requestedPort = GetConfiguredPort(_settings.Port);
		try
		{
			var address = NetworkHelpers.GetActiveLocalIPv4();
			if (previous is not null && address.Equals(previous.BoundAddress) &&
				(requestedPort == _requestedPort || requestedPort == previous.BoundPort))
			{
				_requestedPort = requestedPort;
				_networkErrorReported = false;
				return;
			}

			// Bind before retiring the previous listener. An adapter may vanish mid-refresh.
			var server = new TcpImageServer(
				_key ?? throw new InvalidOperationException("Pairing key has not been initialized."),
				OnImageBytesReceived,
				_ => { },
				ex => Dispatcher.Invoke(() => HandleServerError(ex)));
			server.Start(requestedPort, address);
			_server = server;
			_requestedPort = requestedPort;
			_networkErrorReported = false;
		}
		catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or System.Net.Sockets.SocketException)
		{
			if (!_networkErrorReported) HandleServerError(ex);
			_networkErrorReported = true;
			return;
		}

		_localIp = _server.BoundAddress.ToString();
		_activePort = _server.BoundPort;
		_settingsWindow?.UpdateEndpoint($"{_localIp}:{_activePort}");
		if (_pairingWindow is not null && _key is not null)
		{
			_pairingWindow.UpdateQr(QrPairingService.CreateQr(_localIp, _activePort, _key).Qr);
		}
		_toastService?.ShowInfo($"Listening on {_localIp}:{_activePort}");
		if (previous is not null) await previous.DisposeAsync();
	}

	private static int GetConfiguredPort(int configuredPort)
	{
		return configuredPort is >= 1 and <= 65535 ? configuredPort : 8080;
	}

	private static bool TryApplyAutoStartSetting(bool enableAutoStart, out string errorMessage)
	{
		errorMessage = string.Empty;

		if (!OperatingSystem.IsWindows())
		{
			return true;
		}

		var executablePath = Environment.ProcessPath;
		if (string.IsNullOrWhiteSpace(executablePath))
		{
			errorMessage = "Unable to update startup setting: executable path could not be resolved.";
			return false;
		}

		try
		{
			using var runKey = Registry.CurrentUser.CreateSubKey(StartupRunKeyPath);
			if (runKey is null)
			{
				errorMessage = "Unable to update startup setting: registry key is unavailable.";
				return false;
			}

			if (enableAutoStart)
			{
				runKey.SetValue(StartupRunValueName, $"\"{executablePath}\"");
			}
			else
			{
				runKey.DeleteValue(StartupRunValueName, throwOnMissingValue: false);
			}

			return true;
		}
		catch (Exception ex)
		{
			errorMessage = $"Unable to update startup setting: {ex.Message}";
			return false;
		}
	}

	private void SyncAutoStartSettingWithWindowsStartup()
	{
		if (!OperatingSystem.IsWindows())
		{
			return;
		}

		if (!TryReadAutoStartRegistration(out var registered, out var readError))
		{
			_toastService?.ShowError(readError);
			return;
		}

		if (_settings.AutoStartWithWindows == registered)
		{
			return;
		}

		_settings.AutoStartWithWindows = registered;
		SettingsService.Save(_settings);
	}

	private static bool TryReadAutoStartRegistration(out bool isRegistered, out string errorMessage)
	{
		isRegistered = false;
		errorMessage = string.Empty;

		try
		{
			using var runKey = Registry.CurrentUser.OpenSubKey(StartupRunKeyPath, writable: false);
			var value = runKey?.GetValue(StartupRunValueName)?.ToString();
			isRegistered = !string.IsNullOrWhiteSpace(value);
			return true;
		}
		catch (Exception ex)
		{
			errorMessage = $"Unable to read startup setting: {ex.Message}";
			return false;
		}
	}

	private void OnImageBytesReceived(byte[] imageBytes)
	{
		if (!_settings.CopyToClipboard && !_settings.SaveToFolder && !_settings.ShowPreview)
		{
			return;
		}

		Dispatcher.BeginInvoke(() => ProcessIncomingImage(imageBytes));
	}

	private void ProcessIncomingImage(byte[] imageBytes)
	{
		var bitmap = CreateBitmap(imageBytes);

		if (_settings.ShowPreview)
		{
			HandleReceiveActionsBeforePreview(imageBytes, bitmap);
			ShowPreviewWindow(bitmap, imageBytes);
			return;
		}

		HandleReceiveActionsWithoutPreview(imageBytes, bitmap);
	}

	private static BitmapImage CreateBitmap(byte[] imageBytes)
	{
		using var memory = new MemoryStream(imageBytes);
		var bitmap = new BitmapImage();
		bitmap.BeginInit();
		bitmap.CacheOption = BitmapCacheOption.OnLoad;
		bitmap.StreamSource = memory;
		bitmap.EndInit();
		bitmap.Freeze();
		return bitmap;
	}

	private void HandleReceiveActionsBeforePreview(byte[] imageBytes, BitmapSource bitmap)
	{
		var savedPath = _settings.SaveToFolder ? TrySaveImageBytes(imageBytes, _settings.SaveFolderPath) : null;

		if (_settings.CopyToClipboard)
		{
			System.Windows.Clipboard.SetImage(bitmap);
		}

		NotifyReceiveResult(_settings.CopyToClipboard, savedPath);
	}

	private void HandleReceiveActionsWithoutPreview(byte[] imageBytes, BitmapSource bitmap)
	{
		var savedPath = _settings.SaveToFolder ? TrySaveImageBytes(imageBytes, _settings.SaveFolderPath) : null;

		if (_settings.CopyToClipboard)
		{
			System.Windows.Clipboard.SetImage(bitmap);
		}

		NotifyReceiveResult(_settings.CopyToClipboard, savedPath);
	}

	private void NotifyReceiveResult(bool copiedToClipboard, string? savedPath)
	{
		if (copiedToClipboard && savedPath is not null)
		{
			_toastService?.ShowInfo("Image copied and saved.");
		}
		else if (copiedToClipboard)
		{
			_toastService?.ShowCopiedToast();
		}
		else if (savedPath is not null)
		{
			_toastService?.ShowInfo("Image saved.");
		}
	}

	private void ShowPreviewWindow(BitmapSource bitmap, byte[] imageBytes)
	{
		var imageExtension = DetectImageExtension(imageBytes);
		var preview = new ImagePreviewWindow(
			bitmap,
			editedBitmap =>
			{
				System.Windows.Clipboard.SetImage(editedBitmap);
				_toastService?.ShowCopiedToast();
			},
			editedBitmap =>
			{
				var path = SaveBitmapSource(editedBitmap, _settings.SaveFolderPath);
				_toastService?.ShowInfo($"Saved: {path}");
			},
			_settings.SaveFolderPath,
			imageBytes.LongLength,
			imageExtension);
		preview.Show();
		preview.Activate();
	}

	private string? TrySaveImageBytes(byte[] imageBytes, string? folderPath)
	{
		try
		{
			return SaveImageBytes(imageBytes, folderPath);
		}
		catch (Exception ex)
		{
			_toastService?.ShowError($"Save failed: {ex.Message}");
			return null;
		}
	}

	private static string SaveImageBytes(byte[] imageBytes, string? folderPath)
	{
		var targetFolder = ResolveWritableTargetFolder(folderPath);
		var filePath = Path.Combine(targetFolder, $"clipcat_{DateTime.Now:dd-MM-yyyy_HHmmssfff}.jpg");
		File.WriteAllBytes(filePath, imageBytes);
		return filePath;
	}

	private static string DetectImageExtension(byte[] imageBytes)
	{
		if (imageBytes.Length >= 8 &&
			imageBytes[0] == 0x89 && imageBytes[1] == 0x50 && imageBytes[2] == 0x4E && imageBytes[3] == 0x47 &&
			imageBytes[4] == 0x0D && imageBytes[5] == 0x0A && imageBytes[6] == 0x1A && imageBytes[7] == 0x0A)
		{
			return "PNG";
		}

		if (imageBytes.Length >= 3 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8 && imageBytes[2] == 0xFF)
		{
			return "JPG";
		}

		if (imageBytes.Length >= 12 &&
			imageBytes[0] == 0x52 && imageBytes[1] == 0x49 && imageBytes[2] == 0x46 && imageBytes[3] == 0x46 &&
			imageBytes[8] == 0x57 && imageBytes[9] == 0x45 && imageBytes[10] == 0x42 && imageBytes[11] == 0x50)
		{
			return "WEBP";
		}

		return "UNKNOWN";
	}

	private static string SaveBitmapSource(BitmapSource bitmap, string? folderPath)
	{
		var targetFolder = ResolveWritableTargetFolder(folderPath);
		var filePath = Path.Combine(targetFolder, $"clipcat_{DateTime.Now:dd-MM-yyyy_HHmmssfff}.jpg");

		var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		using var stream = File.Create(filePath);
		encoder.Save(stream);

		return filePath;
	}

	private static string ResolveWritableTargetFolder(string? folderPath)
	{
		var targetFolder = string.IsNullOrWhiteSpace(folderPath)
			? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Clipcat")
			: folderPath;

		Directory.CreateDirectory(targetFolder);

		var probePath = Path.Combine(targetFolder, $".clipcat_write_probe_{Guid.NewGuid():N}.tmp");
		using (File.Create(probePath))
		{
		}

		File.Delete(probePath);
		return targetFolder;
	}

	private byte[] ResolveOrCreateKey()
	{
		if (PairingIdentityService.TryLoadKey(out var identityKey))
		{
			return identityKey;
		}

		if (SettingsService.TryReadPairingKey(_settings.PairingKeyBase64, out var storedKey, out _))
		{
			var protectedValue = SettingsService.ProtectPairingKey(storedKey);
			PairingIdentityService.SaveProtectedKey(protectedValue);
			_settings.PairingKeyBase64 = protectedValue;
			SettingsService.Save(_settings);

			return storedKey;
		}

		var key = AesGcmCrypto.GenerateKey();
		PairingIdentityService.SaveKey(key);
		_settings.PairingKeyBase64 = SettingsService.ProtectPairingKey(key);
		SettingsService.Save(_settings);
		return key;
	}

	private void HandleServerError(Exception ex)
	{
		var now = DateTime.UtcNow;
		if ((now - _lastServerErrorShownUtc).TotalSeconds < 3)
		{
			return;
		}

		_lastServerErrorShownUtc = now;

		if (ex is CryptographicException)
		{
			_toastService?.ShowError("Encrypted payload rejected. Re-scan pairing QR on Android.");
			return;
		}

		_toastService?.ShowError($"Server error: {ex.Message}");
	}

	private void TitleBarMinimize_Click(object sender, RoutedEventArgs e)
	{
		if (Window.GetWindow((DependencyObject)sender) is Window window)
		{
			SystemCommands.MinimizeWindow(window);
		}
	}

	private void TitleBarMaximize_Click(object sender, RoutedEventArgs e)
	{
		if (Window.GetWindow((DependencyObject)sender) is Window window)
		{
			if (window.WindowState == WindowState.Maximized)
			{
				SystemCommands.RestoreWindow(window);
			}
			else
			{
				SystemCommands.MaximizeWindow(window);
			}
		}
	}

	private void TitleBarClose_Click(object sender, RoutedEventArgs e)
	{
		if (Window.GetWindow((DependencyObject)sender) is Window window)
		{
			SystemCommands.CloseWindow(window);
		}
	}

	internal static void ApplyTheme(string themeString)
	{
		var app = (App)Current;
		app.Resources.MergedDictionaries.Clear();

		var resolvedTheme = themeString;
		if (string.Equals(themeString, "System", StringComparison.OrdinalIgnoreCase))
		{
			resolvedTheme = IsSystemLightTheme() ? "Light" : "Dark";
		}

		var uri = resolvedTheme switch
		{
			"Light" => new Uri("pack://application:,,,/Themes/LightTheme.xaml"),
			"Dark" => new Uri("pack://application:,,,/Themes/DarkTheme.xaml"),
			_ => new Uri("pack://application:,,,/Themes/DarkTheme.xaml")
		};

		app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
	}

	private static bool IsSystemLightTheme()
	{
		const string personalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
		const string appsUseLightTheme = "AppsUseLightTheme";

		if (!OperatingSystem.IsWindows())
		{
			return false;
		}

		try
		{
			using var key = Registry.CurrentUser.OpenSubKey(personalizeKey);
			var value = key?.GetValue(appsUseLightTheme) as int?;
			return value is null || value.Value > 0;
		}
		catch
		{
			return false;
		}
	}
}
