using System.Windows;
using System.Windows.Controls;
using Xuthenticator.Core.Security;

namespace Xuthenticator.App.Controls;

/// <summary>
/// Four-segment password strength indicator backed by <see cref="PasswordPolicy.EvaluateStrength"/>.
/// </summary>
public partial class StrengthMeter : UserControl
{
    public StrengthMeter()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty PasswordProperty = DependencyProperty.Register(
        nameof(Password), typeof(string), typeof(StrengthMeter),
        new FrameworkPropertyMetadata(string.Empty, OnPasswordChanged));

    public string Password
    {
        get => (string)(GetValue(PasswordProperty) ?? string.Empty);
        set => SetValue(PasswordProperty, value ?? string.Empty);
    }

    private static void OnPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((StrengthMeter)d).UpdateBars(e.NewValue as string);
    }

    private void UpdateBars(string? password)
    {
        var bars = new[] { Bar0, Bar1, Bar2, Bar3 };
        if (string.IsNullOrEmpty(password))
        {
            foreach (var bar in bars)
            {
                bar.SetResourceReference(Border.BackgroundProperty, "RingTrackBrush");
            }

            LabelText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            LabelText.Text = "Use at least 10 characters";
            return;
        }

        var strength = PasswordPolicy.EvaluateStrength(password);
        var lit = Math.Clamp(strength.Score + 1, 1, 4);
        var colorKey = strength.Score switch
        {
            0 => "DangerBrush",
            1 or 2 => "WarningBrush",
            _ => "SuccessBrush",
        };

        for (var i = 0; i < bars.Length; i++)
        {
            if (i < lit)
            {
                bars[i].SetResourceReference(Border.BackgroundProperty, colorKey);
            }
            else
            {
                bars[i].SetResourceReference(Border.BackgroundProperty, "RingTrackBrush");
            }
        }

        LabelText.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
        LabelText.Text = strength.Label;
    }
}
