using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Xuthenticator.App.Services;
using Xuthenticator.Core.ImportExport;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Views;

/// <summary>
/// Import and backup-restore dialog. Everything is parsed locally, shown for review, and only added to the vault
/// after the user confirms the selection.
/// </summary>
public partial class ImportWindow : Window
{
    private const long MaxFileBytes = 40L * 1024 * 1024;
    private const int MaxListedIssues = 6;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff",
    };

    private readonly AppController _app;
    private readonly bool _backupMode;
    private readonly ObservableCollection<ImportCandidate> _candidates = [];
    private bool _busy;
    private bool _allowClose;
    private bool _inReview;

    public ImportWindow(AppController app, bool backupMode)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        _backupMode = backupMode;
        InitializeComponent();

        CandidatesList.ItemsSource = _candidates;
        PasteBox.TextChanged += (_, _) => HideInputError();

        if (backupMode)
        {
            WindowTitleText.Text = "Restore from backup";
            TitleIcon.Kind = "file-lock";
            InputHeading.Text = "Restore an encrypted backup";
            InputSubheading.Text = "Choose the .xbackup file you want to restore. You'll enter the backup password next, and its accounts, passwords, recovery entries and backup codes are added to this vault after you review them.";
            StandardInput.Visibility = Visibility.Collapsed;
            BackupInput.Visibility = Visibility.Visible;
        }
        else
        {
            InputSubheading.Text = "Bring in accounts, passwords, recovery entries and backup codes from QR codes, otpauth links, Google Authenticator migration codes, image URLs or Xuthenticator exports. Nothing is added until you review the list.";
        }

        Loaded += (_, _) => FocusInput();
        Closing += OnClosing;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    // ------------------------------- Focus / busy -------------------------------
    private void FocusInput()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!IsVisible || _busy || _inReview)
            {
                return;
            }

            if (_backupMode)
            {
                ChooseBackupButton.Focus();
            }
            else
            {
                PasteBox.Focus();
            }
        }));
    }

    private void FocusImportButton()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsVisible && !_busy && _inReview)
            {
                ImportSelectedButton.Focus();
            }
        }));
    }

    private void SetInputBusy(bool busy, string busyText = "Reading…")
    {
        _busy = busy;
        StandardInput.IsEnabled = !busy;
        BackupInput.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        ParsePasteButtonText.Text = busy ? busyText : "Read pasted links";
    }

    private void SetReviewBusy(bool busy)
    {
        _busy = busy;
        CandidatesList.IsEnabled = !busy;
        BackButton.IsEnabled = !busy;
        ReviewCancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        ImportSelectedText.Text = busy ? "Importing…" : "Import selected";
        UpdateSelectionState();
    }

    // ------------------------------- Input step -------------------------------
    private void ShowInputError(string message)
    {
        InputErrorText.Text = message;
        InputErrorPanel.Visibility = Visibility.Visible;
    }

    private void HideInputError()
    {
        if (InputErrorPanel.Visibility != Visibility.Collapsed)
        {
            InputErrorPanel.Visibility = Visibility.Collapsed;
            InputErrorText.Text = string.Empty;
        }
    }

    private void ShowImportError(string message)
    {
        ReviewImportErrorText.Text = message;
        ReviewImportErrorPanel.Visibility = Visibility.Visible;
    }

    private void HideImportError()
    {
        if (ReviewImportErrorPanel.Visibility != Visibility.Collapsed)
        {
            ReviewImportErrorPanel.Visibility = Visibility.Collapsed;
            ReviewImportErrorText.Text = string.Empty;
        }
    }

    private static bool IsBackupFile(string path) =>
        string.Equals(Path.GetExtension(path), ".xbackup", StringComparison.OrdinalIgnoreCase);

    // ------------------------------- File pickers / drag & drop -------------------------------
    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_busy)
        {
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            await ImportFilesAsync(files);
        }
    }

    private async void ChooseFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose files to import",
            Multiselect = true,
            CheckFileExists = true,
            Filter = "Supported files (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.json;*.txt;*.xbackup)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.json;*.txt;*.xbackup|" +
                     "QR images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|" +
                     "Xuthenticator backups (*.xbackup)|*.xbackup|" +
                     "JSON and text (*.json;*.txt)|*.json;*.txt|" +
                     "All files (*.*)|*.*",
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || dialog.FileNames.Length == 0)
        {
            return;
        }

        await ImportFilesAsync(dialog.FileNames);
    }

    private void ChooseBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose a backup to restore",
            Multiselect = false,
            CheckFileExists = true,
            Filter = "Xuthenticator backup (*.xbackup)|*.xbackup|All files (*.*)|*.*",
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrEmpty(dialog.FileName))
        {
            return;
        }

        HandleBackupFile(dialog.FileName);
    }

    private async Task ImportFilesAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        HideInputError();

        var backups = new List<string>();
        var others = new List<string>();
        foreach (var file in files)
        {
            if (_backupMode || IsBackupFile(file))
            {
                backups.Add(file);
            }
            else
            {
                others.Add(file);
            }
        }

        // A single backup goes straight to the password prompt.
        if (others.Count == 0 && backups.Count == 1)
        {
            HandleBackupFile(backups[0]);
            return;
        }

        var combined = new ImportParseResult();

        if (others.Count > 0)
        {
            SetInputBusy(true, others.Count == 1 ? "Reading file…" : "Reading files…");
            try
            {
                foreach (var file in others)
                {
                    var label = Path.GetFileName(file);
                    byte[] bytes;
                    try
                    {
                        var info = new FileInfo(file);
                        if (info.Length > MaxFileBytes)
                        {
                            combined.Errors.Add($"{label} · the file is larger than 40 MB and was skipped.");
                            continue;
                        }

                        bytes = await File.ReadAllBytesAsync(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
                    {
                        combined.Errors.Add($"{label} · the file could not be read ({ex.Message})");
                        continue;
                    }

                    var part = await ParseFileBytesAsync(bytes, label);
                    combined.Merge(part);
                }
            }
            finally
            {
                SetInputBusy(false);
            }
        }

        foreach (var backup in backups)
        {
            var restored = PromptBackup(backup);
            if (restored is not null)
            {
                combined.Merge(restored);
            }
        }

        if (combined.HasContent || combined.Errors.Count > 0 || combined.Warnings.Count > 0)
        {
            CompleteParse(combined);
        }
    }

    private static async Task<ImportParseResult> ParseFileBytesAsync(byte[] bytes, string label)
    {
        var extension = Path.GetExtension(label);
        if (ImageExtensions.Contains(extension))
        {
            return await Task.Run(() => ImportService.ParseQrImage(bytes, label));
        }

        var text = DecodeUtf8(bytes);
        if (text is not null && LooksLikeText(text))
        {
            var parsed = ParseTextWithLabel(text, label);
            if (parsed.HasContent)
            {
                return parsed;
            }

            // A QR image saved with an unusual extension still gets a chance to decode as an image.
            var qr = await Task.Run(() => ImportService.ParseQrImage(bytes, label));
            return qr.HasContent ? qr : parsed;
        }

        return await Task.Run(() => ImportService.ParseQrImage(bytes, label));
    }

    private static string? DecodeUtf8(byte[] bytes)
    {
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try
        {
            return StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static bool LooksLikeText(string text)
    {
        foreach (var ch in text)
        {
            if (ch == '\0' || ch == '\u007F' || (ch < 0x20 && ch != '\t' && ch != '\r' && ch != '\n'))
            {
                return false;
            }
        }

        return true;
    }

    private static ImportParseResult ParseTextWithLabel(string text, string label)
    {
        var parsed = ImportService.ParseText(text);
        var result = new ImportParseResult();
        result.Accounts.AddRange(parsed.Accounts);
        result.Passwords.AddRange(parsed.Passwords);
        result.Recovery.AddRange(parsed.Recovery);
        result.BackupCodes.AddRange(parsed.BackupCodes);
        foreach (var error in parsed.Errors)
        {
            result.Errors.Add($"{label} · {error}");
        }

        foreach (var warning in parsed.Warnings)
        {
            result.Warnings.Add($"{label} · {warning}");
        }

        return result;
    }

    // ------------------------------- Backup restore -------------------------------
    private void HandleBackupFile(string path)
    {
        HideInputError();
        var restored = PromptBackup(path);
        if (restored is not null)
        {
            CompleteParse(restored);
        }
    }

    /// <summary>
    /// Asks for the backup password and decrypts the backup, returning the parsed accounts and passwords.
    /// Returns null when the user cancels. Wrong passwords and bad files are reported inside the prompt.
    /// </summary>
    private ImportParseResult? PromptBackup(string path)
    {
        var fileName = Path.GetFileName(path);
        VaultData? restored = null;

        var options = new PasswordPromptOptions
        {
            Title = "Restore backup",
            Description = $"Enter the password for \"{fileName}\". It is used only on this PC to decrypt the backup.",
            FieldLabel = "BACKUP PASSWORD",
            Placeholder = "Backup password",
            SubmitLabel = "Decrypt backup",
            RequireConfirm = false,
            EnforcePolicy = false,
            ShowStrength = false,
            OnSubmit = async password =>
            {
                try
                {
                    restored = await VaultService.ImportBackupAsync(path, password);
                    return null;
                }
                catch (VaultAuthenticationException)
                {
                    restored = null;
                    return "Incorrect backup password. Check Caps Lock and try again.";
                }
                catch (VaultFormatException ex) when (ex.Message.StartsWith("The backup file could not be read", StringComparison.Ordinal))
                {
                    restored = null;
                    return ex.Message;
                }
                catch (Exception ex) when (ex is VaultFormatException or FormatException)
                {
                    restored = null;
                    return "The backup file is not a valid Xuthenticator backup.";
                }
                catch (Exception ex)
                {
                    restored = null;
                    return "The backup could not be read: " + ex.Message;
                }
            },
        };

        var prompt = new PasswordPromptWindow(_app, options);
        var result = _app.ShowDialog(prompt);
        if (result != true || restored is null)
        {
            return null;
        }

        var parsed = new ImportParseResult();
        parsed.Accounts.AddRange(restored.Authenticators);
        parsed.Passwords.AddRange(restored.Passwords);
        parsed.Recovery.AddRange(restored.RecoveryEntries);
        parsed.BackupCodes.AddRange(restored.BackupCodes);
        if (!parsed.HasContent)
        {
            parsed.Errors.Add("The backup does not contain any accounts, passwords, recovery entries or backup codes.");
        }

        return parsed;
    }

    // ------------------------------- Paste helpers -------------------------------
    private async void ParsePaste_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var text = PasteBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowInputError("Paste one or more links, an image URL or a JSON export first.");
            PasteBox.Focus();
            return;
        }

        HideInputError();
        SetInputBusy(true);
        try
        {
            var result = await ImportService.ParseTextOrUrlsAsync(text, _app.Fetcher);
            SetInputBusy(false);
            CompleteParse(result);
        }
        catch (OperationCanceledException)
        {
            SetInputBusy(false);
            ShowInputError("Reading the pasted data was cancelled.");
        }
        catch (Exception ex)
        {
            SetInputBusy(false);
            ShowInputError("The pasted data could not be read: " + ex.Message);
        }
    }

    private async void PasteImage_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        HideInputError();

        BitmapSource? image = null;
        try
        {
            if (System.Windows.Clipboard.ContainsImage())
            {
                image = System.Windows.Clipboard.GetImage();
            }
        }
        catch (ExternalException)
        {
            ShowInputError("The clipboard is busy. Try again.");
            return;
        }

        var png = ImageUtil.EncodePng(image);
        if (png is null || png.Length == 0)
        {
            ShowInputError("There is no image on the clipboard. Copy a QR code image, then try again.");
            return;
        }

        SetInputBusy(true);
        try
        {
            var result = await Task.Run(() => ImportService.ParseQrImage(png, "Clipboard image"));
            SetInputBusy(false);
            CompleteParse(result);
        }
        catch (Exception ex)
        {
            SetInputBusy(false);
            ShowInputError("The clipboard image could not be read: " + ex.Message);
        }
    }

    private void PasteText_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        string text;
        try
        {
            if (!System.Windows.Clipboard.ContainsText())
            {
                ShowInputError("There is no text on the clipboard.");
                return;
            }

            text = System.Windows.Clipboard.GetText();
        }
        catch (ExternalException)
        {
            ShowInputError("The clipboard is busy. Try again.");
            return;
        }

        if (string.IsNullOrEmpty(text))
        {
            ShowInputError("There is no text on the clipboard.");
            return;
        }

        PasteBox.Text = text;
        HideInputError();
        PasteBox.Focus();
        PasteBox.CaretIndex = PasteBox.Text.Length;
    }

    // ------------------------------- Parse result -> review -------------------------------
    private void CompleteParse(ImportParseResult result)
    {
        if (!result.HasContent)
        {
            ShowInputError(result.Errors.Count > 0
                ? JoinIssues(result.Errors)
                : "No accounts, passwords, recovery entries or backup codes were found in that data.");
            FocusInput();
            return;
        }

        ShowReview(result);
    }

    private static string BuildReviewSubtitle(int accounts, int passwords, int recovery, int backupCodes)
    {
        var parts = new List<string>();
        if (accounts > 0)
        {
            parts.Add(accounts == 1 ? "1 account" : $"{accounts} accounts");
        }

        if (passwords > 0)
        {
            parts.Add(passwords == 1 ? "1 password" : $"{passwords} passwords");
        }

        if (recovery > 0)
        {
            parts.Add(recovery == 1 ? "1 recovery entry" : $"{recovery} recovery entries");
        }

        if (backupCodes > 0)
        {
            parts.Add(backupCodes == 1 ? "1 backup codes entry" : $"{backupCodes} backup codes entries");
        }

        return $"Found {JoinPhrases(parts)}. Review the list and uncheck anything you don't want to add.";
    }

    private static string JoinPhrases(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        2 => $"{parts[0]} and {parts[1]}",
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
    };

    private static string BuildDuplicateMessage(int vaultDuplicates, int batchDuplicates)
    {
        var parts = new List<string>();
        if (vaultDuplicates > 0)
        {
            parts.Add(vaultDuplicates == 1
                ? "1 item is already in your vault"
                : $"{vaultDuplicates} items are already in your vault");
        }

        if (batchDuplicates > 0)
        {
            parts.Add(batchDuplicates == 1
                ? "1 item appears more than once in this import"
                : $"{batchDuplicates} items appear more than once in this import");
        }

        if (parts.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(". ", parts) + ". Duplicates are unchecked by default — select anything you still want to add.";
    }

    private static string JoinIssues(IReadOnlyList<string> issues)
    {
        var text = string.Join("\n", issues.Take(MaxListedIssues).Select(issue => "• " + issue));
        if (issues.Count > MaxListedIssues)
        {
            text += $"\n…and {issues.Count - MaxListedIssues} more";
        }

        return text;
    }

    private void ShowReview(ImportParseResult result)
    {
        UnhookCandidates();
        _candidates.Clear();

        var vault = _app.Vault.Data;
        var existingAccounts = vault?.Authenticators ?? new List<AuthEntry>();
        var existingPasswords = vault?.Passwords ?? new List<PasswordEntry>();
        var existingRecovery = vault?.RecoveryEntries ?? new List<RecoveryEntry>();
        var existingBackupCodes = vault?.BackupCodes ?? new List<BackupCodeEntry>();
        var seenAccounts = new List<AuthEntry>();
        var seenPasswords = new List<PasswordEntry>();
        var seenRecovery = new List<RecoveryEntry>();
        var seenBackupCodes = new List<BackupCodeEntry>();

        foreach (var account in result.Accounts)
        {
            var alreadyInVault = DuplicateDetector.HasAccount(existingAccounts, account);
            var duplicateInBatch = DuplicateDetector.HasAccount(seenAccounts, account);
            seenAccounts.Add(account);
            _candidates.Add(ImportCandidate.ForAccount(account, alreadyInVault, duplicateInBatch));
        }

        foreach (var password in result.Passwords)
        {
            var alreadyInVault = DuplicateDetector.HasPassword(existingPasswords, password);
            var duplicateInBatch = DuplicateDetector.HasPassword(seenPasswords, password);
            seenPasswords.Add(password);
            _candidates.Add(ImportCandidate.ForPassword(password, alreadyInVault, duplicateInBatch));
        }

        foreach (var recovery in result.Recovery)
        {
            var alreadyInVault = DuplicateDetector.HasRecovery(existingRecovery, recovery);
            var duplicateInBatch = DuplicateDetector.HasRecovery(seenRecovery, recovery);
            seenRecovery.Add(recovery);
            _candidates.Add(ImportCandidate.ForRecovery(recovery, alreadyInVault, duplicateInBatch));
        }

        foreach (var backupCodes in result.BackupCodes)
        {
            var alreadyInVault = DuplicateDetector.HasBackupCodes(existingBackupCodes, backupCodes);
            var duplicateInBatch = DuplicateDetector.HasBackupCodes(seenBackupCodes, backupCodes);
            seenBackupCodes.Add(backupCodes);
            _candidates.Add(ImportCandidate.ForBackupCodes(backupCodes, alreadyInVault, duplicateInBatch));
        }

        foreach (var candidate in _candidates)
        {
            candidate.PropertyChanged += OnCandidatePropertyChanged;
        }

        ReviewSubtitle.Text = BuildReviewSubtitle(result.Accounts.Count, result.Passwords.Count, result.Recovery.Count, result.BackupCodes.Count);

        ReviewErrorText.Text = result.Errors.Count > 0 ? JoinIssues(result.Errors) : string.Empty;
        ReviewErrorPanel.Visibility = result.Errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ReviewWarningText.Text = result.Warnings.Count > 0 ? JoinIssues(result.Warnings) : string.Empty;
        ReviewWarningPanel.Visibility = result.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var vaultDuplicates = _candidates.Count(c => c.AlreadyInVault);
        var batchDuplicates = _candidates.Count(c => c.IsDuplicateInBatch && !c.AlreadyInVault);
        var duplicateMessage = BuildDuplicateMessage(vaultDuplicates, batchDuplicates);
        ReviewDuplicateText.Text = duplicateMessage;
        ReviewDuplicatePanel.Visibility = duplicateMessage.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        HideImportError();

        _inReview = true;
        InputPanel.Visibility = Visibility.Collapsed;
        ReviewPanel.Visibility = Visibility.Visible;
        CandidatesScroll.ScrollToTop();
        UpdateSelectionState();
        FocusImportButton();
    }

    private void ShowInput()
    {
        _inReview = false;
        UnhookCandidates();
        _candidates.Clear();
        HideImportError();
        ReviewPanel.Visibility = Visibility.Collapsed;
        InputPanel.Visibility = Visibility.Visible;
        InputPanel.ScrollToTop();
        FocusInput();
    }

    private void UnhookCandidates()
    {
        foreach (var candidate in _candidates)
        {
            candidate.PropertyChanged -= OnCandidatePropertyChanged;
        }
    }

    private void OnCandidatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(ImportCandidate.IsSelected))
        {
            UpdateSelectionState();
        }
    }

    private void UpdateSelectionState()
    {
        var total = _candidates.Count;
        var selected = _candidates.Count(c => c.IsSelected);
        SelectionCountText.Text = $"SELECTED {selected} OF {total}";
        SelectAllButton.IsEnabled = !_busy && selected < total;
        SelectNoneButton.IsEnabled = !_busy && selected > 0;
        ImportSelectedButton.IsEnabled = !_busy && selected > 0;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        foreach (var candidate in _candidates)
        {
            candidate.IsSelected = true;
        }
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        foreach (var candidate in _candidates)
        {
            candidate.IsSelected = false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            ShowInput();
        }
    }

    private async void ImportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var accounts = new List<AuthEntry>();
        var passwords = new List<PasswordEntry>();
        var recovery = new List<RecoveryEntry>();
        var backupCodes = new List<BackupCodeEntry>();
        foreach (var candidate in _candidates)
        {
            if (!candidate.IsSelected)
            {
                continue;
            }

            if (candidate.Kind == ImportCandidateKind.Account && candidate.AccountEntry is not null)
            {
                accounts.Add(candidate.AccountEntry);
            }
            else if (candidate.Kind == ImportCandidateKind.Password && candidate.PasswordEntry is not null)
            {
                passwords.Add(candidate.PasswordEntry);
            }
            else if (candidate.Kind == ImportCandidateKind.Recovery && candidate.RecoveryEntry is not null)
            {
                recovery.Add(candidate.RecoveryEntry);
            }
            else if (candidate.Kind == ImportCandidateKind.BackupCodes && candidate.BackupCodeEntry is not null)
            {
                backupCodes.Add(candidate.BackupCodeEntry);
            }
        }

        if (accounts.Count == 0 && passwords.Count == 0 && recovery.Count == 0 && backupCodes.Count == 0)
        {
            ShowImportError("Select at least one item to import.");
            return;
        }

        HideImportError();
        SetReviewBusy(true);
        try
        {
            var (imported, error) = await _app.ImportAsync(accounts, passwords, recovery, backupCodes);
            if (imported == 0)
            {
                ShowImportError(string.IsNullOrEmpty(error) ? "Nothing was imported." : error);
                return;
            }

            _allowClose = true;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowImportError("The import could not be completed: " + ex.Message);
        }
        finally
        {
            SetReviewBusy(false);
        }
    }

    // ------------------------------- Window chrome -------------------------------
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        if (_busy)
        {
            e.Handled = true;
            return;
        }

        if (_inReview)
        {
            e.Handled = true;
            ShowInput();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy && !_allowClose)
        {
            e.Cancel = true;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        UnhookCandidates();
        _candidates.Clear();
        PasteBox.Clear();
        HideInputError();
        HideImportError();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
        {
            Close();
        }
    }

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
