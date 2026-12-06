using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Selah.Models;
using Selah.Services;

namespace Selah.Views;

public partial class FocusSessionPage : UserControl, IDisposable
{
    private readonly FocusSessionRepository _repository = new();
    private readonly FocusSessionService _sessionService;
    private readonly FocusNotificationService _notificationService = new();
    private readonly ObservableCollection<FocusMethod> _methods = new();
    private FocusSessionSnapshot _snapshot;
    private FocusMethod? _activeMethod;
    private bool _loadingMethod;
    private bool _disposed;

    public FocusSessionPage()
    {
        InitializeComponent();

        _sessionService = new FocusSessionService(_repository);
        _sessionService.StateChanged += SessionService_StateChanged;
        _sessionService.NotificationRequested += _notificationService.Notify;
        _notificationService.InAppNotificationRequested += ShowInAppNotification;

        MethodSelector.ItemsSource = _methods;
        _snapshot = _sessionService.Snapshot;

        foreach (var preset in FocusMethod.Presets)
            _methods.Add(preset.Copy());
        var savedMethods = _repository.LoadMethods()
            .Where(method => method.Kind == FocusMethodKind.Custom)
            .GroupBy(method => method.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        foreach (var custom in savedMethods)
            _methods.Add(custom);

        if (!_methods.Any(method =>
                method.Kind == FocusMethodKind.Custom &&
                string.Equals(method.Name, "Free Mode", StringComparison.OrdinalIgnoreCase)))
        {
            _methods.Add(new FocusMethod
            {
                Name = "Free Mode",
                Kind = FocusMethodKind.Custom,
                FocusMinutes = 25,
                ShortBreakMinutes = 5,
                LongBreakMinutes = 15,
                LongBreakInterval = 4,
                TargetCycles = 4,
                AutoStartNextPhase = false
            });
        }
        if (_methods.Count > 0)
            MethodSelector.SelectedIndex = 0;

        RenderSnapshot(_snapshot);
    }

    private void MethodSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingMethod || MethodSelector.SelectedItem is not FocusMethod method)
            return;

        _loadingMethod = true;
        FocusMinutesInput.Text = method.FocusMinutes.ToString(CultureInfo.InvariantCulture);
        ShortBreakInput.Text = method.ShortBreakMinutes.ToString(CultureInfo.InvariantCulture);
        LongBreakInput.Text = method.LongBreakMinutes.ToString(CultureInfo.InvariantCulture);
        LongBreakIntervalInput.Text = method.LongBreakInterval.ToString(CultureInfo.InvariantCulture);
        TargetCyclesInput.Text = method.TargetCycles.ToString(CultureInfo.InvariantCulture);
        AutoStartCheckBox.IsChecked = method.AutoStartNextPhase;
        _loadingMethod = false;
        _activeMethod = method.Copy();
        var isFreeMode = method.Kind == FocusMethodKind.Custom;
        CustomSettingsPanel.Visibility = isFreeMode ? Visibility.Visible : Visibility.Collapsed;
        SaveMethodButton.Visibility = isFreeMode ? Visibility.Visible : Visibility.Collapsed;
        FeedbackText.Text = isFreeMode
            ? "Free Mode · set your own focus and break durations"
            : $"{method.Name} · fixed durations";
        RenderSnapshot(_sessionService.Snapshot);
    }

    private void SaveMethod_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildMethod(out var method))
            return;

        method.Name = MethodSelector.SelectedItem is FocusMethod selected &&
                      selected.Kind == FocusMethodKind.Custom
            ? selected.Name
            : "Custom " + method.FocusMinutes + "/" + method.ShortBreakMinutes;

        var existing = _methods.FirstOrDefault(item =>
            item.Kind == FocusMethodKind.Custom && item.Name == method.Name);
        if (existing is not null)
        {
            var index = _methods.IndexOf(existing);
            _methods[index] = method;
            MethodSelector.SelectedItem = method;
        }
        else
        {
            _methods.Add(method);
            MethodSelector.SelectedItem = method;
        }

        _activeMethod = method.Copy();
        _repository.SaveMethods(_methods.Where(item => item.Kind == FocusMethodKind.Custom));
        FeedbackText.Text = $"Saved {method.Name}";
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBuildMethod(out var method))
            return;

        try
        {
            _activeMethod = method.Copy();
            _sessionService.Start(method, null, null);
            FeedbackText.Text = "Focus session started";
        }
        catch (ArgumentOutOfRangeException ex)
        {
            FeedbackText.Text = ex.Message;
        }
    }

    private bool TryBuildMethod(out FocusMethod method)
    {
        method = new FocusMethod();
        if (!ReadPositive(FocusMinutesInput, 1, 240, "Focus duration", out var focus) ||
            !ReadPositive(ShortBreakInput, 1, 90, "Short break", out var shortBreak) ||
            !ReadPositive(LongBreakInput, 1, 120, "Long break", out var longBreak) ||
            !ReadPositive(LongBreakIntervalInput, 1, 12, "Long break interval", out var interval) ||
            !ReadPositive(TargetCyclesInput, 1, 24, "Cycle count", out var cycles))
            return false;

        var selected = MethodSelector.SelectedItem as FocusMethod;
        if (selected?.Kind != FocusMethodKind.Custom)
        {
            method = selected?.Copy() ?? new FocusMethod();
            return true;
        }

        method = new FocusMethod
        {
            Name = selected?.Name ?? "Custom",
            Kind = selected?.Kind ?? FocusMethodKind.Custom,
            FocusMinutes = focus,
            ShortBreakMinutes = shortBreak,
            LongBreakMinutes = longBreak,
            LongBreakInterval = interval,
            TargetCycles = cycles,
            AutoStartNextPhase = AutoStartCheckBox.IsChecked == true
        };
        return true;
    }

    private bool ReadPositive(TextBox input, int min, int max, string label, out int value)
    {
        if (!int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ||
            value < min || value > max)
        {
            FeedbackText.Text = $"{label}: enter a value from {min} to {max}";
            input.Focus();
            input.SelectAll();
            return false;
        }
        return true;
    }

    private void PauseResume_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot.Status == FocusSessionStatus.Paused)
            _sessionService.Resume();
        else
            _sessionService.Pause();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => _sessionService.Skip();
    private void End_Click(object sender, RoutedEventArgs e) => _sessionService.End();

    private void SessionService_StateChanged(FocusSessionSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(new Action(() => RenderSnapshot(snapshot)));
    }

    private void RenderSnapshot(FocusSessionSnapshot snapshot)
    {
        _snapshot = snapshot;
        var displayRemaining = snapshot.Status == FocusSessionStatus.Idle
            ? TimeSpan.FromMinutes(_activeMethod?.FocusMinutes ?? 25)
            : snapshot.Remaining;
        TimerText.Text = FormatTime(displayRemaining);
        PhaseText.Text = snapshot.Phase switch
        {
            FocusPhase.Focus => "FOCUS",
            FocusPhase.ShortBreak => "SHORT BREAK",
            FocusPhase.LongBreak => "LONG BREAK",
            _ => "FOCUS"
        };
        SessionStatusText.Text = snapshot.Status.ToString().ToUpperInvariant();
        TaskTitleText.Text = string.IsNullOrWhiteSpace(snapshot.TaskTitle)
            ? "Make room for focused work"
            : snapshot.TaskTitle;
        CycleText.Text = $"{snapshot.CompletedCycles} / {snapshot.TargetCycles} cycles · {snapshot.TotalFocusTime.TotalMinutes:0} min focused";

        var method = _activeMethod
                     ?? _methods.FirstOrDefault(item => item.Name == snapshot.MethodName)
                     ?? MethodSelector.SelectedItem as FocusMethod;
        var phaseMinutes = method is null ? 25 : snapshot.Phase switch
        {
            FocusPhase.Focus => method.FocusMinutes,
            FocusPhase.ShortBreak => method.ShortBreakMinutes,
            FocusPhase.LongBreak => method.LongBreakMinutes,
            _ => method.FocusMinutes
        };
        PhaseProgress.Value = phaseMinutes > 0
            ? Math.Clamp(100 * (1 - snapshot.Remaining.TotalMinutes / phaseMinutes), 0, 100)
            : 0;

        var active = snapshot.Status is FocusSessionStatus.Running or FocusSessionStatus.Paused;
        StartButton.IsEnabled = !active;
        PauseButton.IsEnabled = active;
        PauseBars.Visibility = snapshot.Status == FocusSessionStatus.Paused
            ? Visibility.Collapsed
            : Visibility.Visible;
        ResumeGlyph.Visibility = snapshot.Status == FocusSessionStatus.Paused
            ? Visibility.Visible
            : Visibility.Collapsed;
        SkipButton.IsEnabled = active;
        EndButton.IsEnabled = active;
        MethodSelector.IsEnabled = !active;
        SaveMethodButton.IsEnabled = StartButton.IsEnabled &&
                                     MethodSelector.SelectedItem is FocusMethod selected &&
                                     selected.Kind == FocusMethodKind.Custom;
        CustomSettingsPanel.IsEnabled = !active;
    }

    private void ShowInAppNotification(string message)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            FeedbackText.Text = message;
            SessionStatusText.Text = "NOTICE";
        }));
    }

    private static string FormatTime(TimeSpan value)
    {
        var seconds = Math.Max(0, (long)value.TotalSeconds);
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds % 3600:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sessionService.Dispose();
        _notificationService.Dispose();
    }
}