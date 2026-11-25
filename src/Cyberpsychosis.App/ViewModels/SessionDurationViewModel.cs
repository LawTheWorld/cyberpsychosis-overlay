using System.Globalization;
using Cyberpsychosis.App.Services;
using Cyberpsychosis.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cyberpsychosis.App.ViewModels;

public sealed record DurationOption(string Key, string Label, double Minutes);

/// <summary>
/// Session duration picker (Dashboard + Settings). Binding map: chips / custom box → Global.Safety.SessionLimitMinutes
/// via <see cref="ApplicationHost.SessionDurationMinutes"/> (0 = unlimited), saved immediately.
/// Behaviour: the duration is the TOTAL running time of a session (pauses excluded). Changing it during a session
/// keeps the time already run; RESTART TIMER makes the full duration available again. Emergency stop, pause and
/// photosensitivity limits work the same with any duration, including UNLIMITED.
/// </summary>
public sealed partial class SessionDurationViewModel : ObservableObject
{
    public const string CustomKey = "custom";
    public const string UnlimitedKey = "unlimited";
    private readonly ApplicationHost _host;
    private bool _customSelected;

    public SessionDurationViewModel(ApplicationHost host)
    {
        _host = host;
        _customText = FormatMinutes(host.SessionDurationMinutes > 0 ? host.SessionDurationMinutes : 90);
        _customSelected = Options.All(o => o.Key == CustomKey || o.Minutes != host.SessionDurationMinutes);
    }

    public IReadOnlyList<DurationOption> Options { get; } =
    [
        new("15", "15 MIN", 15),
        new("30", "30 MIN", 30),
        new("60", "1 HOUR", 60),
        new("120", "2 HOURS", 120),
        new("240", "4 HOURS", 240),
        new(CustomKey, "CUSTOM", -1),
        new(UnlimitedKey, "UNLIMITED", 0),
    ];

    public DurationOption SelectedOption
    {
        get
        {
            if (_customSelected) return Options.First(o => o.Key == CustomKey);
            var m = _host.SessionDurationMinutes;
            return Options.FirstOrDefault(o => o.Key != CustomKey && o.Minutes == m) ?? Options.First(o => o.Key == CustomKey);
        }
        set
        {
            if (value is null) return;
            _customSelected = value.Key == CustomKey;
            if (_customSelected) ApplyCustom();
            else
            {
                _host.SessionDurationMinutes = value.Minutes;
                CustomError = "";
            }
            NotifyAll();
        }
    }

    public bool IsCustom => SelectedOption.Key == CustomKey;
    public bool IsUnlimited => _host.SessionDurationMinutes <= 0;

    [ObservableProperty] private string _customText;
    [ObservableProperty] private string _customError = "";

    /// <summary>Applies the custom box: minutes ("90") or hours:minutes ("1:30"), 1 minute to 24 hours.</summary>
    [RelayCommand]
    private void ApplyCustom()
    {
        if (TryParseMinutes(CustomText, out var m, out var error))
        {
            _customSelected = true;
            CustomError = "";
            _host.SessionDurationMinutes = m;
            CustomText = FormatMinutes(m);
        }
        else CustomError = error;
        NotifyAll();
    }

    [RelayCommand]
    private void RestartTimer() => _host.RestartSessionTimer();

    public bool CanRestart => _host.SessionRequested && !IsUnlimited;

    public string DurationText => IsUnlimited ? "UNLIMITED" : FormatLong(_host.SessionDurationMinutes);

    /// <summary>Remaining time while a session runs; the configured duration otherwise.</summary>
    public string RemainingText
    {
        get
        {
            if (IsUnlimited) return _host.SessionRequested ? "UNLIMITED — STOP ANY TIME" : "NEVER (UNLIMITED)";
            if (_host.SessionRemaining is { } r) return $"{(int)r.TotalHours:00}:{r.Minutes:00}:{r.Seconds:00}" + (_host.IsPaused ? "  (PAUSED)" : "");
            return "AFTER " + FormatLong(_host.SessionDurationMinutes) + " OF EFFECTS";
        }
    }

    /// <summary>Short form for the shell status bar.</summary>
    public string CompactText
    {
        get
        {
            if (IsUnlimited) return "No auto-stop";
            if (_host.SessionRemaining is { } r) return $"{(int)r.TotalHours}:{r.Minutes:00}:{r.Seconds:00} left" + (_host.IsPaused ? " (paused)" : "");
            return "Auto-stop " + FormatLong(_host.SessionDurationMinutes).ToLowerInvariant();
        }
    }

    public string RemainingLabel => _host.SessionRequested && !IsUnlimited ? "REMAINING" : "AUTO-STOP";

    public string Explanation =>
        "Total running time of a session; paused time is not counted. Changing it during a session keeps the time already run "
        + "(a shorter duration than that stops effects at once). RESTART TIMER gives the full duration again. "
        + "Emergency stop and safety limits always work, also with UNLIMITED.";

    public void Refresh()
    {
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(RemainingLabel));
        OnPropertyChanged(nameof(CompactText));
        OnPropertyChanged(nameof(CanRestart));
    }

    public void NotifyAll()
    {
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(IsUnlimited));
        OnPropertyChanged(nameof(DurationText));
        Refresh();
    }

    public void OnSettingsReplaced()
    {
        _customSelected = Options.All(o => o.Key == CustomKey || o.Minutes != _host.SessionDurationMinutes);
        if (_host.SessionDurationMinutes > 0) CustomText = FormatMinutes(_host.SessionDurationMinutes);
        NotifyAll();
    }

    public static bool TryParseMinutes(string? text, out double minutes, out string error)
    {
        minutes = 0;
        error = "";
        var t = (text ?? "").Trim().ToLowerInvariant().Replace("min", "").Replace("m", "").Trim();
        double value;
        if (t.Contains(':'))
        {
            var parts = t.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mm) || h < 0 || mm is < 0 or > 59)
            { error = "Use minutes (90) or hours:minutes (1:30)."; return false; }
            value = h * 60 + mm;
        }
        else if (t.EndsWith('h') && double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var hours)) value = hours * 60;
        else if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        { error = "Use minutes (90) or hours:minutes (1:30)."; return false; }
        value = Math.Round(value);
        if (!double.IsFinite(value) || value < 1 || value > SafetySettings.MaxSessionMinutes)
        { error = "Choose between 1 minute and 24 hours (or UNLIMITED)."; return false; }
        minutes = value;
        return true;
    }

    public static string FormatMinutes(double m) => m >= 60 && m % 60 != 0 ? $"{(int)(m / 60)}:{m % 60:00}" : m >= 60 ? $"{m / 60:0}:00" : $"{m:0}";
    private static string FormatLong(double m) => m < 60 ? $"{m:0} MIN" : m % 60 == 0 ? $"{m / 60:0} H" : $"{(int)(m / 60)} H {m % 60:0} MIN";
}
