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

public partial class RecoveryEditorWindow : Window
{
    private readonly AppController _app;
    private readonly RecoveryEntry? _existing;
    private readonly bool _isNew;
    private string _icon = IconValue.Default;
    private bool _ready;
    private bool _busy;
    private bool _loading;
    private bool _closed;
    private bool _allowClose;
    private int _loadVersion;
    private byte[]? _fileData;
    private string _fileName = string.Empty;
    private string _extractedText = string.Empty;

    public RecoveryEditorWindow(AppController app, RecoveryEntry? existing)
    {
        _app = app;
        _existing = existing;
        _isNew = existing is null;
        InitializeComponent();

        TitleText.Text = _isNew ? "Add recovery" : "Edit recovery";
        SaveButtonText.Text = _isNew ? "Save recovery" : "Save changes";
        DescriptionText.Text = _isNew
            ? "Store a recovery file or recovery text. Uploaded files are kept as-is, so Get file returns the original file and Copy puts the extracted text on the clipboard."
            : "Update this recovery entry. Replace the file or edit the text, then save your changes.";

        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            AccountBox.Text = existing.Account;
            if (existing.HasFile)
            {
                _fileData = existing.FileData is null ? null : (byte[])existing.FileData.Clone();
                _fileName = existing.FileName;
                _extractedText = existing.TextContent;
                FileNameText.Text = _fileName;
                FileMetaText.Text = $"{_fileName} · {FormatSize(_fileData?.Length ?? 0)}";
                if (_extractedText.Length > 0)
                {
                    SetStatus($"Text ready: {_extractedText.Length.ToString("N0", CultureInfo.InvariantCulture)} characters can be copied.", warning: false);
                }
                else
                {
                    SetStatus("No text was extracted from this file. The original file is still stored and can be retrieved.", warning: true);
                }
            }
            else
            {
                ModeManualRadio.IsChecked = true;
                ManualTextBox.Text = existing.TextContent;
            }
        }

        NameBox.TextChanged += (_, _) => HideError();
        AccountBox.TextChanged += (_, _) => HideError();
        ManualTextBox.TextChanged += (_, _) =>
        {
            if (_ready)
            {
                HideError();
            }
        };

        _icon = IconValue.Normalize(existing?.Icon);
        UpdateIconEditor();
        UpdateMode();
        UpdateManualCount();
        _ready = true;

        Loaded += (_, _) => FocusFirst();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _closed = true;
            _fileData = null;
            _extractedText = string.Empty;
            ManualTextBox.Clear();
        };
    }

    private bool IsFileMode => ModeFileRadio.IsChecked == true;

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

    // ------------------------------- Content mode -------------------------------
    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        HideError();
        UpdateMode();
    }

    private void UpdateMode()
    {
        var file = IsFileMode;
        FilePanel.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
        ManualPanel.Visibility = file ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateManualCount()
    {
        var length = ManualTextBox.Text?.Length ?? 0;
        ManualCountText.Text = length == 1
            ? "1 character"
            : $"{length.ToString("N0", CultureInfo.InvariantCulture)} characters";
    }

    private void ManualText_TextChanged(object sender, TextChangedEventArgs e) => UpdateManualCount();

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

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.##} MB");
    }

    // ------------------------------- File picking -------------------------------
    private void FileDropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_busy && !_loading && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void FileDropZone_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_busy || _loading)
        {
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            await LoadFileAsync(files[0]);
        }
    }

    private async void ChooseFile_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _loading)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose a recovery file",
            Multiselect = false,
            CheckFileExists = true,
            Filter = "Recovery files (*.pdf;*.txt;*.md;*.json)|*.pdf;*.txt;*.md;*.json|" +
                     "PDF documents (*.pdf)|*.pdf|" +
                     "Text files (*.txt;*.md;*.json)|*.txt;*.md;*.json|" +
                     "All files (*.*)|*.*",
        };

        var owner = _app.GetDialogOwner(this);
        var picked = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrEmpty(dialog.FileName))
        {
            return;
        }

        await LoadFileAsync(dialog.FileName);
    }

    private async Task LoadFileAsync(string path)
    {
        if (_busy || _loading)
        {
            return;
        }

        var version = ++_loadVersion;
        SetLoading(true);
        HideError();
        SetStatus("Extracting text…", warning: false);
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

            _fileData = result.FileData;
            _fileName = result.FileName;
            _extractedText = result.TextContent;
            FileNameText.Text = _fileName;
            FileMetaText.Text = $"{_fileName} · {FormatSize(_fileData?.Length ?? 0)}";

            if (result.Warning is not null)
            {
                SetStatus(result.Warning, warning: true);
            }
            else if (_extractedText.Length > 0)
            {
                SetStatus($"Text ready: {_extractedText.Length.ToString("N0", CultureInfo.InvariantCulture)} characters can be copied.", warning: false);
            }
            else
            {
                SetStatus("No text was found in this file. The original file is stored and can still be retrieved.", warning: true);
            }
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

        if (name.Length > RecoveryContentService.MaxNameLength)
        {
            ShowError($"Name must be {RecoveryContentService.MaxNameLength} characters or fewer.");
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

        if (account.Length > RecoveryContentService.MaxAccountLength)
        {
            ShowError($"Account must be {RecoveryContentService.MaxAccountLength} characters or fewer.");
            AccountBox.Focus();
            AccountBox.SelectAll();
            return;
        }

        var candidate = _existing is not null ? _existing.Clone() : new RecoveryEntry();
        candidate.Name = name;
        candidate.Account = account;
        candidate.Icon = _icon;

        if (IsFileMode)
        {
            if (_fileData is not { Length: > 0 } || string.IsNullOrWhiteSpace(_fileName))
            {
                ShowError("Choose a file to store.");
                return;
            }

            candidate.FileName = _fileName;
            candidate.FileData = _fileData;
            candidate.TextContent = _extractedText;
        }
        else
        {
            var text = ManualTextBox.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                ShowError("Enter recovery text.");
                ManualTextBox.Focus();
                return;
            }

            candidate.FileName = string.Empty;
            candidate.FileData = null;
            candidate.TextContent = text;
        }

        RecoveryContentService.Normalize(candidate);
        if (!RecoveryContentService.TryValidate(candidate, out var validationError))
        {
            ShowError(validationError);
            return;
        }

        SetBusy(true);
        HideError();
        try
        {
            var saved = await _app.SaveRecoveryAsync(candidate, _isNew);
            if (!saved)
            {
                ShowError(string.IsNullOrEmpty(_app.LastError) ? "The recovery entry could not be saved." : _app.LastError);
                return;
            }

            _fileData = null;
            _extractedText = string.Empty;
            ManualTextBox.Clear();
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
        ChooseFileButton.IsEnabled = !loading && !_busy;
        SaveButton.IsEnabled = !loading && !_busy;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        FormPanel.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy && !_loading;
        CancelButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        SaveButtonText.Text = busy ? "Saving…" : _isNew ? "Save recovery" : "Save changes";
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
