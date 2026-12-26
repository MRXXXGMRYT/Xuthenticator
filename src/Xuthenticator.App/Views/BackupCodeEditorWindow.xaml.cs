using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Xuthenticator.App.Controls;
using Xuthenticator.Core.Icons;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Services;

namespace Xuthenticator.App.Views;

public partial class BackupCodeEditorWindow : Window
{
    private readonly AppController _app;
    private readonly BackupCodeEntry? _existing;
    private readonly bool _isNew;
    private string _icon = IconValue.Default;
    private string _sourceFileName = string.Empty;
    private bool _ready;
    private bool _busy;
    private bool _loading;
    private bool _closed;
    private bool _allowClose;
    private int _loadVersion;

    public BackupCodeEditorWindow(AppController app, BackupCodeEntry? existing)
    {
        _app = app;
        _existing = existing;
        _isNew = existing is null;
        InitializeComponent();

        TitleText.Text = _isNew ? "Add backup codes" : "Edit backup codes";
        SaveButtonText.Text = _isNew ? "Save backup codes" : "Save changes";
        DescriptionText.Text = _isNew
            ? "Add one-time backup codes for an account. Type or paste codes one per line, or upload a file and review the codes found in it."
            : "Update these backup codes. Each non-empty line is one code, and used codes can also be removed one at a time from the card.";

        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            AccountBox.Text = existing.Account;
            CodesBox.Text = string.Join(Environment.NewLine, existing.Codes);
            _sourceFileName = existing.SourceFileName;
            if (_sourceFileName.Length > 0)
            {
                SourceText.Text = "From " + _sourceFileName;
                SourceText.ToolTip = _sourceFileName;
                SourceText.Visibility = Visibility.Visible;
            }
        }

        NameBox.TextChanged += (_, _) => HideError();
        AccountBox.TextChanged += (_, _) => HideError();

        _icon = IconValue.Normalize(existing?.Icon);
        UpdateIconEditor();
        UpdateCodesCount();
        _ready = true;

        Loaded += (_, _) => FocusFirst();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _closed = true;
            _sourceFileName = string.Empty;
            CodesBox.Clear();
        };
    }

    private void FocusFirst()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!IsVisible || _busy)
            {
                return;
            }

            if (_isNew)
            {
                NameBox.Focus();
            }
            else
            {
                AccountBox.Focus();
                AccountBox.SelectAll();
            }
        }));
    }

    private void UpdateIconEditor()
    {
        IconPreview.Value = _icon;
        IconLabel.Text = IconText.Describe(_icon);
    }

    private void ChooseIcon_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var picker = new IconPickerWindow(_app, _icon);
        if (picker.ShowDialog() == true)
        {
            _icon = IconValue.Normalize(picker.SelectedIcon);
            UpdateIconEditor();
            HideError();
        }
    }

    // ------------------------------- Codes -------------------------------
    private void CodesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateCodesCount();
        if (_ready)
        {
            HideError();
        }
    }

    private void UpdateCodesCount()
    {
        var codes = BackupCodeService.ParseManual(CodesBox.Text);
        CodesCountText.Text = codes.Count == 1
            ? "1 code"
            : $"{codes.Count.ToString("N0", CultureInfo.InvariantCulture)} codes";
    }

    private void SetStatus(string? text, bool warning)
    {
        if (string.IsNullOrEmpty(text))
        {
            ExtractStatusText.Text = string.Empty;
            ExtractStatusText.Visibility = Visibility.Collapsed;
            return;
        }

        ExtractStatusText.Text = text;
        ExtractStatusText.SetResourceReference(TextBlock.ForegroundProperty, warning ? "WarningBrush" : "TextMutedBrush");
        ExtractStatusText.Visibility = Visibility.Visible;
    }

    private async void UploadFile_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _loading)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose a backup codes file",
            Multiselect = false,
            CheckFileExists = true,
            Filter = "Backup code files (*.pdf;*.txt;*.md;*.json;*.csv)|*.pdf;*.txt;*.md;*.json;*.csv|" +
                     "PDF documents (*.pdf)|*.pdf|" +
                     "Text files (*.txt;*.md;*.json;*.csv)|*.txt;*.md;*.json;*.csv|" +
                     "All files (*.*)|*.*",
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrEmpty(dialog.FileName))
        {
            return;
        }

        await LoadCodesFileAsync(dialog.FileName);
    }

    private async Task LoadCodesFileAsync(string path)
    {
        if (_busy || _loading)
        {
            return;
        }

        var version = ++_loadVersion;
        SetLoading(true);
        HideError();
        SetStatus("Reading file…", warning: false);
        try
        {
            var result = await Task.Run(() => RecoveryContentService.ReadFile(path));
            if (_closed || version != _loadVersion)
            {
                return;
            }

            if (!result.Success)
            {
                SetStatus(null, warning: false);
                ShowError(result.Error ?? "The file could not be read.");
                return;
            }

            if (result.Warning is not null)
            {
                SetStatus("Text could not be extracted from that file. Choose a PDF or text file, or paste the codes below.", warning: true);
                return;
            }

            var codes = BackupCodeService.ParseExtractedText(result.TextContent);
            if (codes.Count == 0)
            {
                SetStatus("No backup codes were found in that file. You can paste the codes below or try another file.", warning: true);
                return;
            }

            _sourceFileName = result.FileName;
            CodesBox.Text = string.Join(Environment.NewLine, codes);
            CodesBox.CaretIndex = 0;
            CodesBox.ScrollToHome();
            SourceText.Text = "From " + _sourceFileName;
            SourceText.ToolTip = _sourceFileName;
            SourceText.Visibility = Visibility.Visible;
            SetStatus(
                $"Found {codes.Count.ToString("N0", CultureInfo.InvariantCulture)} {(codes.Count == 1 ? "code" : "codes")} in {_sourceFileName}. Review them below and remove anything that is not a backup code.",
                warning: false);
        }
        finally
        {
            if (version == _loadVersion)
            {
                SetLoading(false);
            }
        }
    }

    // ------------------------------- Save -------------------------------
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _loading)
        {
            return;
        }

        var name = (NameBox.Text ?? string.Empty).Trim();
        var account = (AccountBox.Text ?? string.Empty).Trim();

        if (name.Length > BackupCodeService.MaxNameLength)
        {
            ShowError($"Name must be {BackupCodeService.MaxNameLength} characters or fewer.");
            NameBox.Focus();
            NameBox.SelectAll();
            return;
        }

        if (account.Length == 0)
        {
            ShowError("Account is required.");
            AccountBox.Focus();
            return;
        }

        if (account.Length > BackupCodeService.MaxAccountLength)
        {
            ShowError($"Account must be {BackupCodeService.MaxAccountLength} characters or fewer.");
            AccountBox.Focus();
            AccountBox.SelectAll();
            return;
        }

        var rawCodes = CodesBox.Text ?? string.Empty;
        var manualError = BackupCodeService.ValidateManualInput(rawCodes);
        if (manualError is not null)
        {
            ShowError(manualError);
            CodesBox.Focus();
            return;
        }

        var candidate = _existing is not null ? _existing.Clone() : new BackupCodeEntry();
        candidate.Name = name;
        candidate.Account = account;
        candidate.Icon = _icon;
        candidate.Codes = BackupCodeService.ParseManual(rawCodes);
        candidate.SourceFileName = _sourceFileName;

        BackupCodeService.Normalize(candidate);
        if (!BackupCodeService.TryValidate(candidate, out var validationError))
        {
            ShowError(validationError);
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var saved = await _app.SaveBackupCodesAsync(candidate, _isNew);
            if (!saved)
            {
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "The backup codes could not be saved." : _app.LastError);
                return;
            }

            CodesBox.Clear();
            _allowClose = true;
            DialogResult = true;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetLoading(bool loading)
    {
        _loading = loading;
        UploadButton.IsEnabled = !loading && !_busy;
        SaveButton.IsEnabled = !loading && !_busy;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        FormPanel.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy && !_loading;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        SaveButtonText.Text = busy ? "Saving…" : _isNew ? "Save backup codes" : "Save changes";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        if (ErrorPanel.Visibility != Visibility.Collapsed)
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = string.Empty;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_busy && !_allowClose)
        {
            e.Cancel = true;
        }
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
