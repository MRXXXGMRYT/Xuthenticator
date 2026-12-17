using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using QRCoder.Exceptions;
using Xuthenticator.App.Controls;
using Xuthenticator.App.Services;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;
using Xuthenticator.Core.Qr;

namespace Xuthenticator.App.Views;

public partial class QrPackWindow : Window
{
    private const int BatchSize = 10;
    private readonly AppController _app;
    private readonly List<AuthEntry> _accounts;
    private string _lastFolder = string.Empty;

    public QrPackWindow(AppController app, IReadOnlyList<AuthEntry> accounts)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(accounts);
        _app = app;
        _accounts = accounts.ToList();
        InitializeComponent();

        var batches = MigrationCodec.EncodeBatches(_accounts, BatchSize);
        for (var i = 0; i < batches.Count; i++)
        {
            var batchAccounts = _accounts.Skip(i * BatchSize).Take(BatchSize).ToList();
            BatchesPanel.Children.Add(BuildBatchCard(i, batches.Count, batches[i], batchAccounts));
        }

        SummaryText.Text = $"{Plural(batches.Count, "QR code")} · {Plural(_accounts.Count, "account")}";
        Loaded += (_, _) => BatchesScroll.ScrollToTop();
        Closed += (_, _) => _lastFolder = string.Empty;
    }

    private static string Plural(int count, string singular) => count == 1 ? $"1 {singular}" : $"{count} {singular}s";

    private Border BuildBatchCard(int index, int count, string uri, IReadOnlyList<AuthEntry> batch)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 12),
        };
        card.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        AutomationProperties.SetAutomationId(card, $"QrPackCard{index + 1}");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ---------- White QR tile ----------
        var tile = new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE2, 0xE5, 0xEA)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };

        try
        {
            var image = new Image
            {
                Width = 256,
                Height = 256,
                Stretch = Stretch.Uniform,
                Source = ImageUtil.FromBytes(QrCodec.GeneratePng(uri, 12)),
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            AutomationProperties.SetAutomationId(image, $"QrPackImage{index + 1}");
            AutomationProperties.SetName(image, $"QR code {index + 1} of {count}");
            tile.Child = image;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or DataTooLongException)
        {
            var error = new TextBlock
            {
                Text = "This QR code could not be created: " + ex.Message,
                Width = 256,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8),
            };
            error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            tile.Child = error;
        }

        // ---------- Details ----------
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

        var badge = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 3, 8, 3),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        badge.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        badge.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var badgeText = new TextBlock
        {
            Text = $"QR {index + 1} of {count}",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
        };
        badgeText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        AutomationProperties.SetAutomationId(badgeText, $"QrPackBadge{index + 1}");
        badge.Child = badgeText;
        details.Children.Add(badge);

        var hint = new TextBlock
        {
            Text = "Scan this code in Google Authenticator: Transfer accounts → Import from QR code.",
            FontSize = 12,
            LineHeight = 17,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        details.Children.Add(hint);

        var list = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetAutomationId(list, $"QrPackAccounts{index + 1}");
        foreach (var entry in batch)
        {
            list.Children.Add(BuildAccountRow(entry));
        }

        details.Children.Add(list);

        // ---------- Copy link + inline status ----------
        var cardStatus = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(cardStatus, $"QrPackCardStatus{index + 1}");

        var copyButton = new Button
        {
            Style = (Style)FindResource("SecondaryButton"),
            Height = 34,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
        };
        AutomationProperties.SetAutomationId(copyButton, $"QrPackCopyLink{index + 1}");
        AutomationProperties.SetName(copyButton, $"Copy migration link for QR {index + 1} of {count}");
        var copyContent = new StackPanel { Orientation = Orientation.Horizontal };
        copyContent.Children.Add(new LucideIcon { Kind = "link", Width = 14, Height = 14 });
        copyContent.Children.Add(new TextBlock
        {
            Text = "Copy link",
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12.5,
        });
        copyButton.Content = copyContent;

        var batchNumber = index + 1;
        var batchUri = uri;
        copyButton.Click += (_, _) =>
        {
            if (!_app.Clipboard.Copy(batchUri, sensitive: true))
            {
                cardStatus.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                cardStatus.Text = "The clipboard is busy. Try again.";
            }
            else
            {
                var seconds = _app.Clipboard.ClearAfterSeconds;
                cardStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                cardStatus.Text = seconds > 0
                    ? $"QR {batchNumber} link copied · clears in {seconds}s"
                    : $"QR {batchNumber} link copied";
            }

            cardStatus.Visibility = Visibility.Visible;
        };

        details.Children.Add(copyButton);
        details.Children.Add(cardStatus);

        Grid.SetColumn(details, 2);
        grid.Children.Add(tile);
        grid.Children.Add(details);
        card.Child = grid;
        return card;
    }

    private static Grid BuildAccountRow(AuthEntry entry)
    {
        var title = entry.DisplayName;
        var subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;

        var row = new Grid
        {
            Margin = new Thickness(0, 0, 6, 7),
            ToolTip = subtitle.Length > 0 ? $"{title} — {subtitle}" : title,
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var tile = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new LucideIcon
            {
                Kind = "shield-check",
                Width = 13,
                Height = 13,
                Foreground = Brushes.White,
                StrokeThickness = 2.1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        if (Application.Current?.TryFindResource("EntryTile") is Style tileStyle)
        {
            tile.Style = tileStyle;
        }

        Grid.SetColumn(tile, 0);

        var texts = new StackPanel { Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        texts.Children.Add(titleText);

        if (subtitle.Length > 0)
        {
            var accountText = new TextBlock
            {
                Text = subtitle,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            accountText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            texts.Children.Add(accountText);
        }

        Grid.SetColumn(texts, 1);
        row.Children.Add(tile);
        row.Children.Add(texts);
        return row;
    }

    // ------------------------------- Save pack / open folder -------------------------------
    private void SavePack_Click(object sender, RoutedEventArgs e)
    {
        PackResultPanel.Visibility = Visibility.Collapsed;
        PackErrorPanel.Visibility = Visibility.Collapsed;

        var dialog = new OpenFolderDialog
        {
            Title = "Choose where to save the QR pack",
            InitialDirectory = DefaultExportFolder(),
            Multiselect = false,
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true)
        {
            return;
        }

        try
        {
            var folder = ExportService.CreateExportFolder(dialog.FolderName, "GoogleAuth");
            var files = ExportService.ExportAccounts(folder, _accounts, AuthExportFormats.GoogleMigration);
            _lastFolder = folder;
            PackResultText.Text = $"Saved {Plural(files.Count, "file")} to {folder}";
            PackResultPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            PackErrorText.Text = "The QR pack could not be saved: " + ex.Message;
            PackErrorPanel.Visibility = Visibility.Visible;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_lastFolder.Length > 0)
        {
            _app.OpenFolder(_lastFolder);
        }
    }

    private static string DefaultExportFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(documents) ? documents : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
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
