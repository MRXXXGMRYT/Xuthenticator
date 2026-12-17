using System.IO;
using System.Windows.Media.Imaging;

namespace Xuthenticator.App.Services;

/// <summary>
/// Helpers for turning image bytes and clipboard bitmaps into frozen WPF images.
/// </summary>
public static class ImageUtil
{
    public static BitmapImage FromBytes(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var stream = new MemoryStream(bytes, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Encodes a clipboard bitmap as PNG so the QR decoder can read it.</summary>
    public static byte[]? EncodePng(BitmapSource? source)
    {
        if (source is null)
        {
            return null;
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
