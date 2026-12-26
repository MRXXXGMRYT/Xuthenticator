using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xuthenticator.Core.Icons;

namespace Xuthenticator.App.Services;

/// <summary>
/// Converts a user-picked image file into a compact square PNG suitable for a custom entry icon.
/// The image is aspect-fit (contained) on a transparent canvas and resized down until it fits the vault limit.
/// </summary>
public static class IconImageProcessor
{
    private const long MaxSourceBytes = 20 * 1024 * 1024;
    private const int MaxSourceDimension = 8192;
    private static readonly int[] CandidateSizes = [128, 96, 72, 56, 40];

    public static bool TryCreateIcon(string path, out string iconValue, out string error)
    {
        iconValue = IconValue.Default;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "That file could not be found.";
            return false;
        }

        try
        {
            var info = new FileInfo(path);
            if (info.Length <= 0)
            {
                error = "That file is empty.";
                return false;
            }

            if (info.Length > MaxSourceBytes)
            {
                error = "That image is too large. Choose an image under 20 MB.";
                return false;
            }

            BitmapSource source;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0)
                {
                    error = "That image could not be read.";
                    return false;
                }

                source = decoder.Frames[0];
            }

            if (source.PixelWidth <= 0 || source.PixelHeight <= 0)
            {
                error = "That image could not be read.";
                return false;
            }

            if (source.PixelWidth > MaxSourceDimension || source.PixelHeight > MaxSourceDimension)
            {
                error = "That image is too large. Choose an image under 8192 pixels per side.";
                return false;
            }

            foreach (var size in CandidateSizes)
            {
                var png = RenderSquarePng(source, size);
                if (IconValue.IsValidPng(png))
                {
                    iconValue = IconValue.FromCustomPng(png);
                    if (iconValue.Length > 0)
                    {
                        return true;
                    }
                }
            }

            error = "That image could not be stored. Try a smaller or simpler PNG image.";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
            or ArgumentException or InvalidOperationException or OverflowException)
        {
            error = "That image could not be read as a picture.";
            return false;
        }
    }

    private static byte[] RenderSquarePng(BitmapSource source, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var scale = Math.Min((double)size / source.PixelWidth, (double)size / source.PixelHeight);
            var drawWidth = source.PixelWidth * scale;
            var drawHeight = source.PixelHeight * scale;
            var dest = new Rect((size - drawWidth) / 2.0, (size - drawHeight) / 2.0, drawWidth, drawHeight);
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            dc.DrawImage(source, dest);
        }

        var target = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
