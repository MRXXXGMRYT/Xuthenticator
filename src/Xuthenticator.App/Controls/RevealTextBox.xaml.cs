using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Xuthenticator.App.Controls;

/// <summary>
/// A password-style input that stays hidden (dots) by default and can be revealed with the eye button.
/// The hidden and revealed inputs are kept in sync; <see cref="Text"/> is the single source of truth for callers.
/// </summary>
public partial class RevealTextBox : UserControl
{
    private bool _updating;

    public RevealTextBox()
    {
        InitializeComponent();
        IsKeyboardFocusWithinChanged += (_, _) => UpdateFocusVisual();
        Loaded += (_, _) =>
        {
            UpdatePlaceholder();
            UpdateFocusVisual();
            UpdateEyeVisibility();
            PropagateAutomationId();
        };
        Unloaded += (_, _) => { };
    }

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(RevealTextBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnTextPropertyChanged));

    public static readonly DependencyProperty IsRevealedProperty = DependencyProperty.Register(
        nameof(IsRevealed), typeof(bool), typeof(RevealTextBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnRevealedPropertyChanged));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(RevealTextBox),
        new FrameworkPropertyMetadata(string.Empty, OnPlaceholderPropertyChanged));

    public static readonly DependencyProperty ShowEyeProperty = DependencyProperty.Register(
        nameof(ShowEye), typeof(bool), typeof(RevealTextBox),
        new FrameworkPropertyMetadata(true, OnShowEyePropertyChanged));

    public static readonly DependencyProperty MaxLengthProperty = DependencyProperty.Register(
        nameof(MaxLength), typeof(int), typeof(RevealTextBox),
        new FrameworkPropertyMetadata(0, OnMaxLengthPropertyChanged));

    /// <summary>Raised whenever the text value changes, whether from typing or from code assigning <see cref="Text"/>.</summary>
    public event EventHandler? TextChanged;

    public string Text
    {
        get => (string)(GetValue(TextProperty) ?? string.Empty);
        set => SetValue(TextProperty, value ?? string.Empty);
    }

    public bool IsRevealed
    {
        get => (bool)GetValue(IsRevealedProperty);
        set => SetValue(IsRevealedProperty, value);
    }

    public string Placeholder
    {
        get => (string)(GetValue(PlaceholderProperty) ?? string.Empty);
        set => SetValue(PlaceholderProperty, value ?? string.Empty);
    }

    public bool ShowEye
    {
        get => (bool)GetValue(ShowEyeProperty);
        set => SetValue(ShowEyeProperty, value);
    }

    public int MaxLength
    {
        get => (int)GetValue(MaxLengthProperty);
        set => SetValue(MaxLengthProperty, value);
    }

    public void FocusInput()
    {
        if (IsRevealed)
        {
            VisibleBox.Focus();
            VisibleBox.CaretIndex = VisibleBox.Text.Length;
        }
        else
        {
            HiddenBox.Focus();
        }
    }

    public void Clear()
    {
        Text = string.Empty;
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (RevealTextBox)d;
        var value = e.NewValue as string ?? string.Empty;
        if (!box._updating)
        {
            box._updating = true;
            try
            {
                if (!string.Equals(box.HiddenBox.Password, value, StringComparison.Ordinal))
                {
                    box.HiddenBox.Password = value;
                }

                if (!string.Equals(box.VisibleBox.Text, value, StringComparison.Ordinal))
                {
                    box.VisibleBox.Text = value;
                }
            }
            finally
            {
                box._updating = false;
            }

            box.TextChanged?.Invoke(box, EventArgs.Empty);
        }

        box.UpdatePlaceholder();
    }

    private static void OnRevealedPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (RevealTextBox)d;
        var revealed = (bool)e.NewValue;
        box.HiddenBox.Visibility = revealed ? Visibility.Collapsed : Visibility.Visible;
        box.VisibleBox.Visibility = revealed ? Visibility.Visible : Visibility.Collapsed;
        box.EyeOpenIcon.Visibility = revealed ? Visibility.Collapsed : Visibility.Visible;
        box.EyeClosedIcon.Visibility = revealed ? Visibility.Visible : Visibility.Collapsed;

        if (box.IsLoaded)
        {
            // Move focus into the freshly visible input on the next layout pass.
            box.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (box.IsKeyboardFocusWithin || box.IsMouseOver)
                {
                    box.FocusInput();
                }

                box.UpdatePlaceholder();
            }));
        }
    }

    private static void OnPlaceholderPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((RevealTextBox)d).UpdatePlaceholder();
    }

    private static void OnShowEyePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((RevealTextBox)d).UpdateEyeVisibility();
    }

    private static void OnMaxLengthPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (RevealTextBox)d;
        var max = (int)e.NewValue;
        if (max < 0)
        {
            max = 0;
        }

        box.HiddenBox.MaxLength = max;
        box.VisibleBox.MaxLength = max;
    }

    private void UpdateEyeVisibility()
    {
        EyeButton.Visibility = ShowEye ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Mirrors the automation id set on the outer control onto the inner text inputs for UI tests.</summary>
    private void PropagateAutomationId()
    {
        var id = System.Windows.Automation.AutomationProperties.GetAutomationId(this);
        if (!string.IsNullOrEmpty(id))
        {
            System.Windows.Automation.AutomationProperties.SetAutomationId(HiddenBox, id);
            System.Windows.Automation.AutomationProperties.SetAutomationId(VisibleBox, id + "Visible");
        }
    }

    private void HiddenBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            SetCurrentValue(TextProperty, HiddenBox.Password);
        }
        finally
        {
            _updating = false;
        }

        UpdatePlaceholder();
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    private void VisibleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            SetCurrentValue(TextProperty, VisibleBox.Text);
        }
        finally
        {
            _updating = false;
        }

        UpdatePlaceholder();
        TextChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EyeButton_Click(object sender, RoutedEventArgs e)
    {
        IsRevealed = !IsRevealed;
    }

    private void UpdatePlaceholder()
    {
        if (PlaceholderText is null)
        {
            return;
        }

        var empty = string.IsNullOrEmpty(Text);
        var focused = HiddenBox.IsKeyboardFocused || VisibleBox.IsKeyboardFocused;
        PlaceholderText.Visibility = empty && !focused ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFocusVisual()
    {
        if (Frame is null)
        {
            return;
        }

        if (IsKeyboardFocusWithin)
        {
            Frame.SetResourceReference(BorderBrushProperty, "AccentBrush");
        }
        else
        {
            Frame.SetResourceReference(BorderBrushProperty, "BorderBrush");
        }

        // Focus may have moved between the hidden/revealed inputs.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(UpdatePlaceholder));
    }
}
