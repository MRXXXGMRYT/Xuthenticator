using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Xuthenticator.App.Controls;
using Xuthenticator.App.Services;
using Xuthenticator.Core.Icons;

namespace Xuthenticator.App.Views;

/// <summary>One selectable tile in <see cref="IconPickerWindow"/>.</summary>
public sealed class IconChoice : INotifyPropertyChanged
{
    private bool _isSelected;

    public IconChoice(string name, string value, bool isSelected)
    {
        Name = name;
        Value = value;
        _isSelected = isSelected;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public string Value { get; }

    public string SearchText => Value.Length == 0 ? "default user icon" : (Value.StartsWith(IconValue.ServicePrefix, StringComparison.Ordinal)
        ? Name + " " + Value[IconValue.ServicePrefix.Length..]
        : "custom uploaded image");

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }
}

/// <summary>
/// Modal icon chooser shared by the authenticator and password editors: default Lucide user mark,
/// built-in service logos from Simple Icons, or an uploaded custom image.
/// </summary>
public partial class IconPickerWindow : Window
{
    private readonly ObservableCollection<IconChoice> _visibleChoices = [];
    private List<IconChoice>? _allChoices;
    private string _currentValue = IconValue.Default;

    public IconPickerWindow(AppController app, string? currentValue)
    {
        ArgumentNullException.ThrowIfNull(app);
        InitializeComponent();

        _currentValue = IconValue.Normalize(currentValue);
        var owner = app.GetDialogOwner(this);
        if (owner is not null)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        SelectedIcon = _currentValue;

        _allChoices = [new IconChoice("Default", IconValue.Default, _currentValue.Length == 0)];
        if (IconValue.IsCustom(_currentValue))
        {
            _allChoices.Add(new IconChoice("Custom", _currentValue, true));
        }

        foreach (var service in IconCatalog.Services)
        {
            var value = IconValue.ServicePrefix + service.Id;
            _allChoices.Add(new IconChoice(service.Name, value, string.Equals(value, _currentValue, StringComparison.Ordinal)));
        }

        ChoicesList.ItemsSource = _visibleChoices;
        ApplyFilter();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        Loaded += (_, _) => FocusSearch();
    }

    public string SelectedIcon { get; private set; }

    private void FocusSearch()
    {
        SearchBox.Focus();
    }

    private void ApplyFilter()
    {
        if (_allChoices is null)
        {
            return;
        }

        var query = (SearchBox.Text ?? string.Empty).Trim();
        _visibleChoices.Clear();
        foreach (var choice in _allChoices)
        {
            if (query.Length == 0 || choice.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _visibleChoices.Add(choice);
            }
        }

        SelectionText.Text = "Current: " + IconText.Describe(_currentValue);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: IconChoice choice })
        {
            SelectedIcon = choice.Value;
            DialogResult = true;
        }
    }

    private void Upload_Click(object sender, RoutedEventArgs e)
    {
        HideError();
        var dialog = new OpenFileDialog
        {
            Title = "Choose an icon image",
            Filter = "Image files (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tif;*.tiff|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!IconImageProcessor.TryCreateIcon(dialog.FileName, out var iconValue, out var error))
        {
            ShowError(error);
            return;
        }

        SelectedIcon = iconValue;
        DialogResult = true;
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
