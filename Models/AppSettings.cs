namespace Clipcat.Models;

public sealed class AppSettings
{
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFolder { get; set; }
    public bool ShowPreview { get; set; } = true;
    public bool ReusePreviewWindow { get; set; }
    public bool AutoStartWithWindows { get; set; }
    public string? SaveFolderPath { get; set; }
    public int Port { get; set; } = 8080;
    public string? PairingKeyBase64 { get; set; }
    public string Theme { get; set; } = "System";
}
