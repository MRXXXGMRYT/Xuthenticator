using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Xuthenticator.App.Views;

/// <summary>
/// Destructive-action confirmation dialog. "No" is the default/cancel button; "Yes" stays disabled while a
/// 5-second countdown (5, 4, 3, 2, 1, Yes) runs, so a delete can never happen by a stray Enter or double-click.
/// </summary>
public partial class DeleteConfirmWindow : Window
{
    public const int CountdownSeconds = 5;

    private readonly DispatcherTimer _timer;
    private int _secondsLeft = CountdownSeconds;

    public DeleteConfirmWindow(string title)
    {
        InitializeComponent();
        TitleText.Text = title;
        YesButtonText.Text = FormatSeconds(_secondsLeft);

        _timer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _timer.Tick += Timer_Tick;
        Loaded += (_, _) => StartCountdown();
        Closed += (_, _) => _timer.Stop();
    }

    public static bool Ask(Window? owner, string title)
    {
        var dialog = new DeleteConfirmWindow(title);
        if (owner is not null && owner.IsVisible)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog() == true;
    }

    private void StartCountdown()
    {
        _timer.Stop();
        _secondsLeft = CountdownSeconds;
        YesButton.IsEnabled = false;
        YesButtonText.Text = FormatSeconds(_secondsLeft);
        _timer.Start();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _secondsLeft--;
        if (_secondsLeft > 0)
        {
            YesButtonText.Text = FormatSeconds(_secondsLeft);
            return;
        }

        _timer.Stop();
        YesButtonText.Text = "Yes";
        YesButton.IsEnabled = true;
    }

    private static string FormatSeconds(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!YesButton.IsEnabled)
        {
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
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
