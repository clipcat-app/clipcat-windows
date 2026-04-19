using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Clipcat.Models;
using QRCoder;

namespace Clipcat.Services;

public static class QrPairingService
{
    public static (BitmapSource Qr, string JsonPayload) CreateQr(string ip, int port, byte[] key)
    {
        var payload = new PairingPayload
        {
            Ip = ip,
            Port = port,
            Key = Convert.ToBase64String(key)
        };

        var json = JsonSerializer.Serialize(payload);

        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(json, QRCodeGenerator.ECCLevel.Q);
        using var qrCode = new QRCode(qrData);
        using var bitmap = qrCode.GetGraphic(14);

        return (ToBitmapSource(bitmap), json);
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        using var memory = new MemoryStream();
        bitmap.Save(memory, ImageFormat.Png);
        memory.Position = 0;

        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.StreamSource = memory;
        source.EndInit();
        source.Freeze();
        return source;
    }
}
