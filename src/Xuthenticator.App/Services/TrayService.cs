using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingText = System.Drawing.Text;
using Forms = System.Windows.Forms;

namespace Xuthenticator.App.Services;

/// <summary>
/// System tray icon and context menu (WinForms NotifyIcon hosted on the WPF UI thread).
/// Menu labels and order follow the product spec: Open Xuthenticator, Unlock for 30 seconds,
/// Add new... (Authenticator / Password), Get code, View passwords, Quit Xuthenticator.
/// The menu is rendered by <see cref="TrayMenuRenderer"/> so hover, text, arrows and separators stay legible in
/// both themes for the main menu and the "Add new..." submenu (no system-blue selection highlight).
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly AppController _app;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _addItem;
    private readonly Forms.ToolStripMenuItem _unlockItem;
    private readonly TrayMenuRenderer _renderer;
    private readonly Drawing.Icon _icon;
    private readonly MemoryStream _iconStream;
    private readonly Drawing.Font _font;
    private readonly Drawing.Font _boldFont;
    private readonly List<IDisposable> _disposables = [];
    private readonly DrawingText.PrivateFontCollection? _fontCollection;
    private bool _disposed;

    public TrayService(AppController app)
    {
        _app = app;

        _iconStream = LoadResourceStream("Assets/app.ico");
        _icon = new Drawing.Icon(_iconStream, Forms.SystemInformation.SmallIconSize);

        _fontCollection = TryLoadInterFonts(out var regular, out var semibold);
        _font = regular ?? new Drawing.Font("Segoe UI", 9.5f);
        _boldFont = semibold ?? new Drawing.Font(_font, Drawing.FontStyle.Bold);
        _disposables.Add(_font);
        _disposables.Add(_boldFont);
        if (_fontCollection is not null)
        {
            _disposables.Add(_fontCollection);
        }

        _renderer = new TrayMenuRenderer();
        _menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Padding = new Forms.Padding(4),
            Font = _font,
            Renderer = _renderer,
            DropShadowEnabled = true,
        };

        var openItem = new Forms.ToolStripMenuItem($"Open {AppIdentity.DisplayName}") { Font = _boldFont };
        openItem.Click += (_, _) => _app.ShowMain();

        _unlockItem = new Forms.ToolStripMenuItem("Unlock for 30 seconds");
        _unlockItem.Click += (_, _) => _app.TrayUnlockTemporarily();

        _addItem = new Forms.ToolStripMenuItem("Add new...");
        var addAuthItem = new Forms.ToolStripMenuItem("Authenticator");
        addAuthItem.Click += (_, _) => _app.TrayAddAuthenticator();
        var addPasswordItem = new Forms.ToolStripMenuItem("Password");
        addPasswordItem.Click += (_, _) => _app.TrayAddPassword();
        _addItem.DropDownItems.Add(addAuthItem);
        _addItem.DropDownItems.Add(addPasswordItem);
        _addItem.DropDown.Renderer = _renderer;
        if (_addItem.DropDown is Forms.ToolStripDropDownMenu addDropDown)
        {
            addDropDown.Font = _font;
            addDropDown.ShowImageMargin = false;
            addDropDown.ShowCheckMargin = false;
            addDropDown.Padding = new Forms.Padding(4);
        }

        _addItem.DropDown.Opening += (_, _) => ApplyTheme();
        _addItem.DropDown.Opened += (_, _) => ApplyRoundedRegion(_addItem.DropDown);
        _addItem.DropDown.SizeChanged += (_, _) => ApplyRoundedRegion(_addItem.DropDown);

        var getCodeItem = new Forms.ToolStripMenuItem("Get code");
        getCodeItem.Click += (_, _) => _app.TrayGetCode();

        var viewPasswordsItem = new Forms.ToolStripMenuItem("View passwords");
        viewPasswordsItem.Click += (_, _) => _app.TrayViewPasswords();

        var quitItem = new Forms.ToolStripMenuItem($"Quit {AppIdentity.DisplayName}");
        quitItem.Click += (_, _) => _app.Quit();

        _menu.Items.Add(openItem);
        _menu.Items.Add(_unlockItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_addItem);
        _menu.Items.Add(getCodeItem);
        _menu.Items.Add(viewPasswordsItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(quitItem);

        _menu.Opening += (_, _) => ApplyTheme();
        _menu.Opened += (_, _) => ApplyRoundedRegion(_menu);
        _menu.SizeChanged += (_, _) => ApplyRoundedRegion(_menu);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = AppIdentity.DisplayName,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.MouseUp += OnNotifyIconMouseUp;
        _notifyIcon.BalloonTipClicked += (_, _) => _app.ShowMain();

        ApplyTheme();
        UpdateState();
    }

    public void ShowBalloon(string message, ToastKind kind)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _notifyIcon.BalloonTipTitle = AppIdentity.DisplayName;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.BalloonTipIcon = kind == ToastKind.Error ? Forms.ToolTipIcon.Error : Forms.ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(4000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or ArgumentException)
        {
            // A missing notification area must never break the app.
        }
    }

    public void UpdateState()
    {
        if (_disposed)
        {
            return;
        }

        var temporary = _app.IsTemporaryUnlock;
        _unlockItem.Enabled = !_app.Vault.IsUnlocked && _app.Vault.VaultExists && !temporary && !_app.IsTemporaryUnlockPromptOpen;
        if (temporary)
        {
            _notifyIcon.Text = $"{AppIdentity.DisplayName} — Prompts unlocked, {_app.TemporaryUnlockRemainingSeconds}s";
        }
        else
        {
            _notifyIcon.Text = _app.Vault.IsUnlocked
                ? $"{AppIdentity.DisplayName} — Vault unlocked"
                : $"{AppIdentity.DisplayName} — Vault locked";
        }
    }

    private void OnNotifyIconMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            _app.ShowMain();
        }
    }

    private void ApplyTheme()
    {
        var background = ResolveColor("SurfaceElevatedBrush", Drawing.Color.FromArgb(27, 30, 36));
        var border = ResolveColor("BorderStrongBrush", Drawing.Color.FromArgb(58, 64, 77));
        var separator = ResolveColor("DividerBrush", Drawing.Color.FromArgb(45, 49, 58));
        var text = ResolveColor("TextPrimaryBrush", Drawing.Color.FromArgb(244, 245, 247));
        var isDark = background.GetBrightness() < 0.5f;

        _renderer.Background = background;
        _renderer.Border = border;
        _renderer.Separator = separator;
        _renderer.Text = text;
        _renderer.Hover = isDark ? Drawing.Color.FromArgb(42, 47, 58) : Drawing.Color.FromArgb(232, 234, 239);
        _renderer.Pressed = isDark ? Drawing.Color.FromArgb(54, 61, 75) : Drawing.Color.FromArgb(221, 224, 231);
        _renderer.DisabledText = isDark ? Drawing.Color.FromArgb(122, 128, 140) : Drawing.Color.FromArgb(140, 146, 158);

        foreach (Forms.ToolStripItem item in _menu.Items)
        {
            StyleItem(item, background, text);
        }
    }

    private static void StyleItem(Forms.ToolStripItem item, Drawing.Color background, Drawing.Color text)
    {
        item.ForeColor = text;
        item.BackColor = background;
        if (item is Forms.ToolStripMenuItem { HasDropDownItems: true } menuItem && menuItem.DropDown is not null)
        {
            menuItem.DropDown.BackColor = background;
            menuItem.DropDown.ForeColor = text;
            foreach (Forms.ToolStripItem child in menuItem.DropDownItems)
            {
                StyleItem(child, background, text);
            }
        }
    }

    private static void ApplyRoundedRegion(Forms.ToolStripDropDown dropDown)
    {
        if (dropDown.IsDisposed || dropDown.Width <= 0 || dropDown.Height <= 0)
        {
            return;
        }

        var radius = Math.Max(6, (int)Math.Round(10 * dropDown.DeviceDpi / 96.0));
        using var path = CreateRoundedRectangle(new Drawing.Rectangle(0, 0, dropDown.Width, dropDown.Height), radius);
        var previous = dropDown.Region;
        dropDown.Region = new Drawing.Region(path);
        previous?.Dispose();
    }

    private static Drawing2D.GraphicsPath CreateRoundedRectangle(Drawing.Rectangle bounds, int radius)
    {
        var path = new Drawing2D.GraphicsPath();
        var diameter = Math.Max(1, radius * 2);
        diameter = Math.Min(diameter, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 1)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var arc = new Drawing.Rectangle(bounds.Location, new Drawing.Size(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Drawing.Color ResolveColor(string resourceKey, Drawing.Color fallback)
    {
        if (Application.Current?.TryFindResource(resourceKey) is SolidColorBrush brush)
        {
            var c = brush.Color;
            return Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        return fallback;
    }

    private static MemoryStream LoadResourceStream(string relativeUri)
    {
        // Resolve against this assembly's actual name so the test flavor (XuthenticatorTest) finds its own resources.
        var assemblyName = typeof(TrayService).Assembly.GetName().Name;
        var uri = new Uri($"pack://application:,,,/{assemblyName};component/{relativeUri}", UriKind.Absolute);
        var resource = Application.GetResourceStream(uri)
                       ?? throw new InvalidOperationException($"Missing resource: {relativeUri}");
        var copy = new MemoryStream();
        using (var stream = resource.Stream)
        {
            stream.CopyTo(copy);
        }

        copy.Position = 0;
        return copy;
    }

    /// <summary>Loads the embedded Inter fonts for the tray menu; falls back to Segoe UI if unavailable.</summary>
    private static DrawingText.PrivateFontCollection? TryLoadInterFonts(out Drawing.Font? regular, out Drawing.Font? semibold)
    {
        regular = null;
        semibold = null;
        var collection = new DrawingText.PrivateFontCollection();
        try
        {
            AddFont(collection, "Assets/Fonts/Inter-Medium.ttf");
            AddFont(collection, "Assets/Fonts/Inter-SemiBold.ttf");
            if (collection.Families.Length == 0)
            {
                collection.Dispose();
                return null;
            }

            var family = collection.Families[0];
            regular = new Drawing.Font(family, 9.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Point);
            semibold = new Drawing.Font(family, 9.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
            return collection;
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or IOException or InvalidOperationException)
        {
            regular?.Dispose();
            semibold?.Dispose();
            regular = null;
            semibold = null;
            collection.Dispose();
            return null;
        }
    }

    private static void AddFont(DrawingText.PrivateFontCollection collection, string relativeUri)
    {
        using var stream = LoadResourceStream(relativeUri);
        var bytes = stream.ToArray();
        var pointer = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            collection.AddMemoryFont(pointer, bytes.Length);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
        _iconStream.Dispose();
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }
    }

    /// <summary>
    /// Explicit renderer for the tray menu: dark/light surface, rounded hover pill, high-contrast text, arrows and separators.
    /// Keeps every color under our control so Windows' default blue selection highlight is never used.
    /// </summary>
    private sealed class TrayMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public TrayMenuRenderer() : base(new Forms.ProfessionalColorTable { UseSystemColors = false })
        {
            RoundedEdges = false;
        }

        public Drawing.Color Background { get; set; } = Drawing.Color.FromArgb(27, 30, 36);

        public Drawing.Color Hover { get; set; } = Drawing.Color.FromArgb(42, 47, 58);

        public Drawing.Color Pressed { get; set; } = Drawing.Color.FromArgb(54, 61, 75);

        public Drawing.Color Border { get; set; } = Drawing.Color.FromArgb(58, 64, 77);

        public Drawing.Color Separator { get; set; } = Drawing.Color.FromArgb(45, 49, 58);

        public Drawing.Color Text { get; set; } = Drawing.Color.FromArgb(244, 245, 247);

        public Drawing.Color DisabledText { get; set; } = Drawing.Color.FromArgb(122, 128, 140);

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            using var brush = new Drawing.SolidBrush(Background);
            e.Graphics.FillRectangle(brush, new Drawing.Rectangle(Drawing.Point.Empty, e.ToolStrip.Size));
        }

        protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e)
        {
            // The submenu gutter stays the menu surface color; the default renderer paints it near-white.
            using var brush = new Drawing.SolidBrush(Background);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            var graphics = e.Graphics;
            var previousMode = graphics.SmoothingMode;
            graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            try
            {
                var radius = Math.Max(6, (int)Math.Round(10 * e.ToolStrip.DeviceDpi / 96.0));
                var bounds = new Drawing.Rectangle(0, 0, Math.Max(1, e.ToolStrip.Width - 1), Math.Max(1, e.ToolStrip.Height - 1));
                using var path = CreateRoundedRectangle(bounds, radius);
                using var pen = new Drawing.Pen(Border);
                graphics.DrawPath(pen, path);
            }
            finally
            {
                graphics.SmoothingMode = previousMode;
            }
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            if (!item.Selected && !item.Pressed)
            {
                return;
            }

            var graphics = e.Graphics;
            var previousMode = graphics.SmoothingMode;
            graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            try
            {
                if (item.Width > 8 && item.Height > 6)
                {
                    var bounds = new Drawing.Rectangle(2, 1, item.Width - 5, item.Height - 3);
                    var dpi = item.Owner?.DeviceDpi ?? 96;
                    var radius = Math.Max(4, (int)Math.Round(8 * dpi / 96.0));
                    using var path = CreateRoundedRectangle(bounds, radius);
                    using var brush = new Drawing.SolidBrush(item.Pressed ? Pressed : Hover);
                    graphics.FillPath(brush, path);
                }
            }
            finally
            {
                graphics.SmoothingMode = previousMode;
            }
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Text : DisabledText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item is null || e.Item.Enabled ? Text : DisabledText;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            if (e.Vertical || e.Item.Width <= 20 || e.Graphics is null)
            {
                return;
            }

            var y = e.Item.Height / 2;
            using var pen = new Drawing.Pen(Separator);
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }
    }
}
