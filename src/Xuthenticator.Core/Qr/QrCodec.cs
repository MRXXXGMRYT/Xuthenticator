using System.Drawing;
using System.Drawing.Drawing2D;
using QRCoder;
using ZXing;
using ZXing.Common;
using ZXing.Windows.Compatibility;

namespace Xuthenticator.Core.Qr;

/// <summary>
/// Generates and reads QR code images locally. No network access happens here.
/// </summary>
public static class QrCodec
{
    public const int MaxImageBytes = 20 * 1024 * 1024;

    public static byte[] GeneratePng(string text, int pixelsPerModule = 12)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("QR content cannot be empty.", nameof(text));
        }

        pixelsPerModule = Math.Clamp(pixelsPerModule, 2, 32);
        using var qrData = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(qrData);
        return png.GetGraphic(
            pixelsPerModule,
            darkColorRgba: [12, 14, 18, 255],
            lightColorRgba: [255, 255, 255, 255],
            drawQuietZones: true);
    }

    public static string Decode(byte[] imageBytes)
    {
        if (!TryDecode(imageBytes, out var text, out var error))
        {
            throw new InvalidOperationException(error);
        }

        return text!;
    }

    public static bool TryDecode(byte[] imageBytes, out string? text, out string error)
    {
        text = null;
        error = string.Empty;

        if (imageBytes is null || imageBytes.Length == 0)
        {
            error = "The image is empty.";
            return false;
        }

        if (imageBytes.Length > MaxImageBytes)
        {
            error = "The image is too large (maximum 20 MB).";
            return false;
        }

        try
        {
            using var stream = new MemoryStream(imageBytes, writable: false);
            using var bitmap = new Bitmap(stream);
            var reader = new BarcodeReader
            {
                AutoRotate = true,
                Options = new DecodingOptions
                {
                    TryHarder = true,
                    PossibleFormats = [BarcodeFormat.QR_CODE],
                },
            };

            var result = reader.Decode(bitmap);
            if (result is null || string.IsNullOrWhiteSpace(result.Text))
            {
                // Retry with normalized sizes: large screenshots and tiny QR images are common.
                var retry = DecodeWithResize(reader, bitmap);
                if (retry is null || string.IsNullOrWhiteSpace(retry.Text))
                {
                    error = "No QR code was found in this image.";
                    return false;
                }

                text = retry.Text;
                return true;
            }

            text = result.Text;
            return true;
        }
        catch (Exception)
        {
            error = "The image could not be read. Use a PNG, JPG, BMP or GIF image.";
            return false;
        }
    }

    private static Result? DecodeWithResize(BarcodeReader reader, Bitmap source)
    {
        var attempts = new List<(int Width, int Height)>();
        var maxSide = Math.Max(source.Width, source.Height);
        if (maxSide > 1600)
        {
            var scale = 1600.0 / maxSide;
            attempts.Add(((int)(source.Width * scale), (int)(source.Height * scale)));
        }

        if (maxSide < 500)
        {
            attempts.Add((source.Width * 2, source.Height * 2));
            attempts.Add((source.Width * 3, source.Height * 3));
        }

        foreach (var (width, height) in attempts)
        {
            if (width < 16 || height < 16 || width > 4096 || height > 4096)
            {
                continue;
            }

            using var resized = new Bitmap(width, height);
            using (var graphics = Graphics.FromImage(resized))
            {
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.Clear(Color.White);
                graphics.DrawImage(source, 0, 0, width, height);
            }

            var result = reader.Decode(resized);
            if (result is not null && !string.IsNullOrWhiteSpace(result.Text))
            {
                return result;
            }
        }

        return null;
    }
}
