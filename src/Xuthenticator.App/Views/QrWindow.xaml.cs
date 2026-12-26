using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using QRCoder.Exceptions;
using Xuthenticator.App.Services;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;

namespace Xuthenticator.App.Views;

public partial class QrWindow : Window
{
    private readonly AppController _app;
    private readonly AuthEntry _entry;
    private string _uri = string.Empty;

    public QrWindow(AppController app, AuthEntry entry)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entry);
        _app = app;
        _entry = entry;
        InitializeComponent();

        AccountTile.Value = entry.Icon;
        AccountTitleText.Text = entry.DisplayName;
        AccountSubtitleText.Text = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
        AccountSubtitleText.Visibility = AccountSubtitleText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var kind = entry.Kind == OtpKind.Totp ? "Time-based (TOTP)" : "Counter-based (HOTP)";
        var detail = entry.Kind == OtpKind.Totp
            ? $"refreshes every {entry.Period} seconds"
            : $"counter {entry.Counter}";
        MetaText.Text = $"{kind} · {OtpService.AlgorithmLabel(entry.Algorithm)} · {entry.Digits} digits · {detail}";

        try
        {
            _uri = OtpAuthUri.Build(entry);
            QrImage.Source = ImageUtil.FromBytes(QrCodec.GeneratePng(_uri, 12));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or DataTooLongException)
        {
            _uri = string.Empty;
            QrTile.Visibility = Visibility.Collapsed;
            QrErrorPanel.Visibility = Visibility.Visible;
            QrErrorText.Text = "A QR code could not be created for this account: " + ex.Message;
            CopyLinkButton.IsEnabled = false;
            SavePngButton.IsEnabled = false;
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private void ShowStatus(string message, bool success)
    {
        StatusText.Text = message;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, success ? "SuccessBrush" : "DangerBrush");
        StatusText.Visibility = Visibility.Visible;
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        if (_uri.Length == 0)
        {
            return;
        }

        if (!_app.Clipboard.Copy(_uri, sensitive: true))
        {
            ShowStatus("The clipboard is busy. Try again.", success: false);
            return;
        }

        var seconds = _app.Clipboard.ClearAfterSeconds;
        ShowStatus(seconds > 0 ? $"Setup link copied · clears in {seconds}s" : "Setup link copied", success: true);
    }

    private void SavePng_Click(object sender, RoutedEventArgs e)
    {
        if (_uri.Length == 0)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save QR code",
            Filter = "PNG image (*.png)|*.png",
            FileName = SafeFileName(_entry.DisplayName) + ".png",
            DefaultExt = ".png",
            AddExtension = true,
            OverwritePrompt = true,
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(dialog.FileName, QrCodec.GeneratePng(_uri, 16));
            ShowStatus("Saved to " + dialog.FileName, success: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or DataTooLongException)
        {
            ShowStatus("Could not save the image: " + ex.Message, success: false);
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((name ?? string.Empty).Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        if (cleaned.Length == 0)
        {
            cleaned = "account";
        }

        return cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // The mouse button was released before the drag started.
            }
        }
    }
}
