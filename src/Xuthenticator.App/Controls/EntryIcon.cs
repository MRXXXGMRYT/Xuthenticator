using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xuthenticator.App.Services;
using Xuthenticator.Core.Icons;

namespace Xuthenticator.App.Controls;

/// <summary>
/// Rounded entry icon tile. Renders the default Lucide user-round mark, a built-in service logo
/// on its brand color, or a user-uploaded PNG, falling back to the default for anything invalid.
/// </summary>
public sealed class EntryIcon : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(string), typeof(EntryIcon),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(EntryIcon),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private sealed record ServiceLayer(Geometry Geometry, Brush Brush);

    private sealed record ServiceVisual(
        Geometry? Geometry,
        Brush Background,
        Brush Foreground,
        IReadOnlyList<ServiceLayer>? Layers = null,
        Rect LayerBounds = default);

    private static readonly object VisualCacheLock = new();
    private static readonly Dictionary<string, ServiceVisual> VisualCache = new(StringComparer.Ordinal);
    private static readonly Brush DarkGlyphBrush = CreateFrozenBrush(0x10, 0x11, 0x14);
    private static readonly Brush DefaultFallbackBrush = CreateDefaultBrush();

    private bool _cacheInitialized;
    private string _normalized = string.Empty;
    private ServiceVisual? _serviceVisual;
    private bool _serviceResolved;
    private BitmapSource? _customImage;
    private bool _customFailed;

    public EntryIcon()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SnapsToDevicePixels = true;
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var icon = (EntryIcon)d;
        icon._cacheInitialized = false;
        icon.InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsNaN(Width) ? 36 : Width;
        var h = double.IsNaN(Height) ? 36 : Height;
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        EnsureCache();
        var radius = Math.Min(Math.Max(CornerRadius, 0), Math.Min(width, height) / 2.0);
        var bounds = new Rect(0, 0, width, height);
        var clip = new RectangleGeometry(bounds, radius, radius);

        if (_normalized.StartsWith(IconValue.ServicePrefix, StringComparison.Ordinal))
        {
            var visual = ResolveServiceVisual();
            if (visual is not null)
            {
                DrawServiceIcon(drawingContext, visual, bounds, clip, radius, width, height);
                return;
            }
        }
        else if (_normalized.StartsWith(IconValue.CustomPrefix, StringComparison.Ordinal))
        {
            var image = ResolveCustomImage();
            if (image is not null)
            {
                DrawCustomIcon(drawingContext, image, bounds, clip, radius, width, height);
                return;
            }
        }

        DrawDefaultIcon(drawingContext, bounds, clip, radius, width, height);
    }

    private void EnsureCache()
    {
        if (_cacheInitialized)
        {
            return;
        }

        _normalized = IconValue.Normalize(Value);
        _serviceVisual = null;
        _serviceResolved = false;
        _customImage = null;
        _customFailed = false;
        _cacheInitialized = true;
    }

    private ServiceVisual? ResolveServiceVisual()
    {
        if (_serviceResolved)
        {
            return _serviceVisual;
        }

        _serviceResolved = true;
        var service = IconValue.GetService(_normalized);
        if (service is null)
        {
            return null;
        }

        lock (VisualCacheLock)
        {
            if (!VisualCache.TryGetValue(service.Id, out var cached))
            {
                cached = BuildServiceVisual(service);
                VisualCache[service.Id] = cached;
            }

            _serviceVisual = cached;
        }

        return _serviceVisual;
    }

    private BitmapSource? ResolveCustomImage()
    {
        if (_customFailed)
        {
            return null;
        }

        if (_customImage is not null)
        {
            return _customImage;
        }

        if (!IconValue.TryGetCustomPng(_normalized, out var png))
        {
            _customFailed = true;
            return null;
        }

        try
        {
            _customImage = ImageUtil.FromBytes(png);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _customFailed = true;
            _customImage = null;
        }

        return _customImage;
    }

    private void DrawDefaultIcon(DrawingContext dc, Rect bounds, Geometry clip, double radius, double width, double height)
    {
        var background = TryFindResource("BrandGradientBrush") as Brush ?? DefaultFallbackBrush;
        dc.DrawRoundedRectangle(background, null, bounds, radius, radius);

        var geometry = IconData.GetGeometry(IconValue.DefaultLucide);
        if (geometry is null)
        {
            return;
        }

        var size = Math.Min(width, height) * 0.54;
        var pen = new Pen(Brushes.White, 2.05)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        dc.PushClip(clip);
        dc.PushTransform(new TranslateTransform((width - size) / 2.0, (height - size) / 2.0));
        dc.PushTransform(new ScaleTransform(size / 24.0, size / 24.0));
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static void DrawServiceIcon(DrawingContext dc, ServiceVisual visual, Rect bounds, Geometry clip, double radius, double width, double height)
    {
        dc.DrawRoundedRectangle(visual.Background, null, bounds, radius, radius);

        if (visual.Layers is { Count: > 0 } layers && !visual.LayerBounds.IsEmpty)
        {
            var layerBounds = visual.LayerBounds;
            var target = Math.Min(width, height) * 0.66;
            var scale = Math.Min(target / layerBounds.Width, target / layerBounds.Height);
            var offsetX = (width - layerBounds.Width * scale) / 2.0 - layerBounds.X * scale;
            var offsetY = (height - layerBounds.Height * scale) / 2.0 - layerBounds.Y * scale;

            dc.PushClip(clip);
            dc.PushTransform(new TranslateTransform(offsetX, offsetY));
            dc.PushTransform(new ScaleTransform(scale, scale));
            foreach (var layer in layers)
            {
                dc.DrawGeometry(layer.Brush, null, layer.Geometry);
            }

            dc.Pop();
            dc.Pop();
            dc.Pop();
            return;
        }

        if (visual.Geometry is null)
        {
            return;
        }

        var size = Math.Min(width, height) * 0.56;
        dc.PushClip(clip);
        dc.PushTransform(new TranslateTransform((width - size) / 2.0, (height - size) / 2.0));
        dc.PushTransform(new ScaleTransform(size / 24.0, size / 24.0));
        dc.DrawGeometry(visual.Foreground, null, visual.Geometry);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static void DrawCustomIcon(DrawingContext dc, BitmapSource image, Rect bounds, Geometry clip, double radius, double width, double height)
    {
        var background = Application.Current?.TryFindResource("BrandGradientBrush") as Brush ?? DefaultFallbackBrush;
        dc.DrawRoundedRectangle(background, null, bounds, radius, radius);

        var imageWidth = image.Width > 0 ? image.Width : image.PixelWidth;
        var imageHeight = image.Height > 0 ? image.Height : image.PixelHeight;
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return;
        }

        var padding = Math.Max(1.5, Math.Min(width, height) * 0.06);
        var availableWidth = Math.Max(width - padding * 2.0, 1);
        var availableHeight = Math.Max(height - padding * 2.0, 1);
        var scale = Math.Min(availableWidth / imageWidth, availableHeight / imageHeight);
        var drawWidth = imageWidth * scale;
        var drawHeight = imageHeight * scale;
        var dest = new Rect((width - drawWidth) / 2.0, (height - drawHeight) / 2.0, drawWidth, drawHeight);

        dc.PushClip(clip);
        dc.DrawImage(image, dest);
        dc.Pop();
    }

    private static ServiceVisual BuildServiceVisual(ServiceIcon service)
    {
        if (BrandLogos.Find(service.Id) is { Layers.Count: > 0 } logo)
        {
            var logoLayers = new List<ServiceLayer>(logo.Layers.Count);
            var union = Rect.Empty;
            foreach (var layer in logo.Layers)
            {
                try
                {
                    var parsed = Geometry.Parse("F1 " + layer.PathData);
                    parsed.Freeze();
                    var layerColor = ParseHexColor(layer.HexColor);
                    logoLayers.Add(new ServiceLayer(parsed, CreateFrozenBrush(layerColor.R, layerColor.G, layerColor.B)));
                    union.Union(parsed.Bounds);
                }
                catch (FormatException)
                {
                    // Skip a malformed layer rather than losing the whole logo.
                }
            }

            if (logoLayers.Count > 0 && !union.IsEmpty && union.Width > 0 && union.Height > 0)
            {
                return new ServiceVisual(null, Brushes.White, Brushes.White, logoLayers, union);
            }
        }

        var color = ParseHexColor(service.HexColor);
        var background = CreateFrozenBrush(color.R, color.G, color.B);
        var foreground = IsLightColor(color) ? DarkGlyphBrush : Brushes.White;

        Geometry? geometry = null;
        try
        {
            var parsed = Geometry.Parse("F1 " + service.PathData);
            parsed.Freeze();
            geometry = parsed;
        }
        catch (FormatException)
        {
            geometry = null;
        }

        return new ServiceVisual(geometry, background, foreground);
    }

    private static Color ParseHexColor(string? hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#' &&
            byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var b))
        {
            return Color.FromRgb(r, g, b);
        }

        return Color.FromRgb(0x3D, 0x44, 0x54);
    }

    private static bool IsLightColor(Color color)
    {
        static double Linear(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var luminance = 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        return luminance >= 0.18;
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush CreateDefaultBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x3D, 0x44, 0x54), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x0C, 0x0E, 0x12), 1));
        brush.Freeze();
        return brush;
    }
}
