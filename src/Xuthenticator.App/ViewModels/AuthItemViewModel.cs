using System.Windows.Media;
using Xuthenticator.App.Services;
using Xuthenticator.Core.Models;
using Xuthenticator.Core.Otp;

namespace Xuthenticator.App.ViewModels;

public sealed class AuthItemViewModel : ObservableObject
{
    private const string DefaultMask = "••• •••";
    private string _code = string.Empty;
    private string _rawCode = string.Empty;
    private int _remainingSeconds;
    private double _remainingFraction = 1;
    private bool _isExpiring;
    private bool _isCopied;
    private bool _areCodesVisible;
    private bool _isHoverRevealed;
    private long _step = -1;
    private DateTime _copiedUntil;
    private Brush _ringBrush;

    public AuthItemViewModel(AuthEntry entry)
    {
        Entry = entry;
        Title = entry.DisplayName;
        Subtitle = string.IsNullOrWhiteSpace(entry.Name) ? string.Empty : entry.Account;
        _ringBrush = ThemeBrushes.Resource("AccentBrush");
        Refresh(DateTimeOffset.UtcNow, force: true);
    }

    public AuthEntry Entry { get; }

    public Guid Id => Entry.Id;

    public string Title { get; }

    public string Subtitle { get; }

    public string Icon => Entry.Icon;

    public bool HasSubtitle => Subtitle.Length > 0;

    public bool IsTotp => Entry.Kind == OtpKind.Totp;

    public bool IsHotp => Entry.Kind == OtpKind.Hotp;

    public string KindLabel => IsTotp ? $"TIME-BASED · {Entry.Period}S" : "COUNTER-BASED";

    public string AlgoLabel => $"{OtpService.AlgorithmLabel(Entry.Algorithm)} · {Entry.Digits} DIGITS";

    public string CounterLabel => $"Counter {Entry.Counter}";

    public string Code
    {
        get => _code;
        private set => SetProperty(ref _code, value);
    }

    /// <summary>Unformatted code used for copying; never shown while the code is masked.</summary>
    public string RawCode
    {
        get => _rawCode;
        private set => SetProperty(ref _rawCode, value);
    }

    /// <summary>True while the global eye toggle reveals every code on the Authenticator page.</summary>
    public bool AreCodesVisible => _areCodesVisible;

    /// <summary>True while the pointer is hovering over this card's code button (temporary reveal).</summary>
    public bool IsHoverRevealed => _isHoverRevealed;

    public bool ShowCode => _areCodesVisible || _isHoverRevealed;

    public bool IsCodeHidden => !ShowCode;

    /// <summary>Formatted code when visible; a same-width dot mask while hidden.</summary>
    public string DisplayCode => ShowCode ? Code : MaskFor(RawCode);

    public int RemainingSeconds
    {
        get => _remainingSeconds;
        private set => SetProperty(ref _remainingSeconds, value);
    }

    public double RemainingFraction
    {
        get => _remainingFraction;
        private set => SetProperty(ref _remainingFraction, value);
    }

    public bool IsExpiring
    {
        get => _isExpiring;
        private set => SetProperty(ref _isExpiring, value);
    }

    public bool IsCopied
    {
        get => _isCopied;
        private set => SetProperty(ref _isCopied, value);
    }

    public Brush RingBrush
    {
        get => _ringBrush;
        private set => SetProperty(ref _ringBrush, value);
    }

    public void SetCodesVisible(bool visible)
    {
        if (_areCodesVisible == visible)
        {
            return;
        }

        _areCodesVisible = visible;
        OnPropertiesChanged(nameof(AreCodesVisible), nameof(ShowCode), nameof(IsCodeHidden), nameof(DisplayCode));
    }

    public void SetHoverRevealed(bool revealed)
    {
        if (_isHoverRevealed == revealed)
        {
            return;
        }

        _isHoverRevealed = revealed;
        OnPropertiesChanged(nameof(IsHoverRevealed), nameof(ShowCode), nameof(IsCodeHidden), nameof(DisplayCode));
    }

    public void Refresh(DateTimeOffset now, bool force = false)
    {
        if (IsTotp)
        {
            var step = OtpService.GetTotpStep(Entry.Period, now);
            if (force || step != _step)
            {
                _step = step;
                SetCode(OtpService.GenerateTotpForStep(Entry, step));
            }

            RemainingSeconds = OtpService.GetRemainingSeconds(Entry.Period, now);
            RemainingFraction = OtpService.GetRemainingFraction(Entry.Period, now);
            var expiring = RemainingSeconds <= 5;
            if (expiring != _isExpiring)
            {
                IsExpiring = expiring;
                RefreshRingBrush();
            }
        }
        else if (force || _rawCode.Length == 0)
        {
            SetCode(OtpService.GenerateHotp(Entry));
        }
    }

    public void RefreshHotp()
    {
        SetCode(OtpService.GenerateHotp(Entry));
        OnPropertiesChanged(nameof(CounterLabel), nameof(KindLabel), nameof(AlgoLabel));
    }

    public void RefreshRingBrush()
    {
        RingBrush = ThemeBrushes.Resource(IsExpiring ? "WarningBrush" : "AccentBrush");
    }

    public void MarkCopied()
    {
        _copiedUntil = DateTime.UtcNow.AddSeconds(1.8);
        IsCopied = true;
    }

    public void TickCopied(DateTime utcNow)
    {
        if (IsCopied && utcNow >= _copiedUntil)
        {
            IsCopied = false;
        }
    }

    private static string MaskFor(string raw) =>
        raw.Length == 0 ? DefaultMask : OtpService.FormatForDisplay(new string('•', raw.Length));

    private void SetCode(string raw)
    {
        RawCode = raw;
        Code = OtpService.FormatForDisplay(raw);
        OnPropertiesChanged(nameof(DisplayCode), nameof(IsCodeHidden));
    }
}
