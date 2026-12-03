using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using Selah.Models;
using Selah.Services;

namespace Selah;

/// <summary>
/// Owns the floating island window, navigation, lightweight local interactions and transitions.
/// Feature integrations are deliberately kept outside this window and will be added as services.
/// </summary>
public partial class MainWindow : Window
{
    private const double IdleWidth = 112;
    private const double IdleHeight = 5;
    private const double HoverWidth = 180;
    private const double HoverHeight = 26;
    private const double LiveWidth = 260;
    private const double LiveHeight = 28;
    private const double AlertWidth = 460;
    private const double AlertHeight = 72;
    private const double ExpandedWidth = 780;
    private const double ExpandedHeight = 250;
    private const double TopOffset = 0;
    // WPF's animation clock renders on the active compositor cadence.
    private static readonly TimeSpan TransitionDuration = TimeSpan.FromMilliseconds(120);

    private readonly ThemeService _themeService = new();
    private readonly TaskService _taskService = new();
    private readonly NaturalLanguageTaskParser _taskParser = new();
    private readonly BibleService _bibleService = new();
    private BibleVerse? _currentBibleVerse;
    private int _bibleStreak;
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _mediaRefreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _mediaProgressTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly MediaPlayerService _mediaPlayer = new();
    private readonly ReminderSettingsStore _reminderSettingsStore = new();
    private readonly ReminderSettings _reminderSettings;
    private DateTime? _lastWeekStart;
    private bool _equalizerIsAnimating;
    private readonly ReminderSchedulerService _reminderScheduler;
    private bool _mediaIsPlaying;
    private bool _isRefreshingMedia;
    private byte[]? _lastArtworkBytes;
    private BitmapImage? _currentArtwork;
    private int _focusSessionDurationSeconds = 25 * 60;
    private bool _isPinned;
    private bool _alertActive;
    private string _previousPageName = "Home";
    private readonly List<FrameworkElement> _pages = [];
    private readonly ObservableCollection<TaskItem> _tasks = [];
    private readonly ObservableCollection<DateTime> _weekDates = [];
    private readonly ObservableCollection<DateTime> _calendarDates = [];
    private DateTime _selectedCalendarDate = DateTime.Today;
    private double _mediaPositionSeconds;
    private double _mediaDurationSeconds;
    private DateTimeOffset _mediaPositionUpdatedAt = DateTimeOffset.UtcNow;
    private double _mediaMinimumSeekSeconds;
    private double _mediaMaximumSeekSeconds;
    private bool _mediaCanSeek;
    private bool _isExpanded;
    private bool _isHovered;
    private bool _focusRunning;
    private int _focusRemainingSeconds = 25 * 60;
    private DateTime? _selectedTaskDueAt;
    private bool _isLoadingTasks;

    public MainWindow()
    {
        _reminderSettings = _reminderSettingsStore.Load();
        _bibleStreak = _reminderSettings.CurrentStreak;
        InitializeComponent();
        BibleReminderToggle.IsChecked = _reminderSettings.IsEnabled;
        BibleReminderTimeInput.Text = _reminderSettings.ReminderTime.ToString("HH:mm");
        SettingsReminderTimeInput.Text = _reminderSettings.ReminderTime.ToString("HH:mm");
        BibleStreakText.Text = $"{_reminderSettings.CurrentStreak}-day streak";
        _pages.Add(HomePage);
        _pages.Add(MusicPage);
        _pages.Add(TasksPage);
        _pages.Add(FocusPage);
        _pages.Add(BiblePage);
        _pages.Add(WeatherPage);
        _pages.Add(TrayPage);
        _pages.Add(ClipsPage);
        _pages.Add(CalendarPage);
        _pages.Add(SystemPage);
        _pages.Add(MirrorPage);
        _pages.Add(ThemesPage);
        _pages.Add(SettingsPage);
        TaskList.ItemsSource = _tasks;
        DashboardTaskList.ItemsSource = _tasks;
        CalendarTaskList.ItemsSource = _tasks;
        HomeWeekStrip.ItemsSource = _weekDates;
        CalendarWeekStrip.ItemsSource = _calendarDates;
        _tasks.CollectionChanged += Tasks_CollectionChanged;
        BibleReminderToggle.Checked += ReminderToggle_Changed;
        BibleReminderToggle.Unchecked += ReminderToggle_Changed;
        BibleReminderTimeInput.TextChanged += ReminderTime_TextChanged;
        SettingsReminderTimeInput.TextChanged += ReminderTime_TextChanged;

        _clockTimer.Tick += (_, _) => UpdateClockDisplay();
        _reminderScheduler = new ReminderSchedulerService(_reminderSettings);
        _reminderScheduler.ReminderDue += ReminderScheduler_ReminderDue;
        _focusTimer.Tick += FocusTimer_Tick;
        _mediaRefreshTimer.Tick += async (_, _) => await RefreshMediaAsync();
        _mediaProgressTimer.Tick += (_, _) => UpdateMediaProgress();
        _clockTimer.Start();
        UpdateFocusDisplay();

        var savedPalette = _themeService.LoadSaved();
        var initialPalette = savedPalette ?? _themeService.GetPreset("Obsidian");
        _themeService.Apply(initialPalette);
        PopulatePaletteInputs(initialPalette);
    }


    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Width = IdleWidth;
        Height = IdleHeight;
        IslandSurface.Width = double.NaN;
        IslandSurface.Height = double.NaN;
        PositionAtTopCenter();
        UpdateClockDisplay();
        TaskDueDatePicker.SelectedDate = DateTime.Today;
        await LoadTasksAsync();
        await InitializeBibleAsync();
        SetActiveNavigation("Home");
        SetCompactState(false, animate: false);
        await InitializeMediaAsync();
        _reminderScheduler.Start();
    }

    private void IslandSurface_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isExpanded && !_alertActive) SetCompactState(true);
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isPinned || _alertActive) return;
        _isExpanded = false;
        ExpandedContent.Visibility = Visibility.Collapsed;
        SetCompactState(false);
    }



    private void IslandSurface_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_isExpanded)
        {
            SetExpanded(true);
            e.Handled = true;
            return;
        }

        DependencyObject? current = e.OriginalSource as DependencyObject;
        while (current is not null && !ReferenceEquals(current, IslandSurface))
        {
            if (current is ButtonBase || current is TextBoxBase || current is ComboBox)
                return;
            current = VisualTreeHelper.GetParent(current);
        }

        // Clicking empty space inside the expanded island does not close it.
        // It collapses automatically only when the pointer leaves the window.
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        if (Keyboard.FocusedElement is TextBoxBase) { Keyboard.ClearFocus(); e.Handled = true; return; }
        if (_alertActive) { DismissReminderAlert(); e.Handled = true; return; }
    }

    private void ExpandButton_Click(object sender, RoutedEventArgs e) => SetExpanded(!_isExpanded);

    private void CollapseButton_Click(object sender, RoutedEventArgs e)
    {
        SetExpanded(false);
        SetCompactState(IslandSurface.IsMouseOver);
    }

    private void UpdateClockDisplay()
    {
        var now = DateTime.Now;
        CompactClockText.Text = now.ToString("HH:mm");
        HomeDateText.Text = now.ToString("MMMM yyyy").ToUpperInvariant();
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        if (_lastWeekStart != monday)
        {
            _lastWeekStart = monday;
            _weekDates.Clear();
            for (var day = 0; day < 7; day++)
                _weekDates.Add(monday.AddDays(day));
        }

        if (_calendarDates.Count != 31 || _calendarDates[15] != now.Date)
        {
            _calendarDates.Clear();
            for (var day = -15; day <= 15; day++)
                _calendarDates.Add(now.Date.AddDays(day));
            _selectedCalendarDate = now.Date;
        }
        if (CalendarDateText is not null && _selectedCalendarDate == now.Date)
            CalendarDateText.Text = now.ToString("dddd, dd MMMM yyyy").ToUpperInvariant();
    }

    /// <summary>
    /// Controls the idle notch and the compact hover/live pill.
    /// The expanded dashboard is deliberately opened only by clicking the pill.
    /// </summary>
    private void SetCompactState(bool hovered, bool animate = true)
    {
        if (_isExpanded) return;

        _isHovered = hovered;
        if (_alertActive) return;
        var live = (_mediaIsPlaying || _focusRunning) && CompactPillToggle.IsChecked.GetValueOrDefault(true);
        var showPill = hovered || live;
        DormantContent.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
        CompactLiveContent.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        CompactContent.Visibility = showPill ? Visibility.Visible : Visibility.Collapsed;
        ExpandedContent.Visibility = Visibility.Collapsed;
        IslandSurface.CornerRadius = showPill ? new CornerRadius(0, 0, 20, 20) : new CornerRadius(0, 0, 8, 8);
        CompactContent.Opacity = showPill ? 1 : 0;
        ExpandedContent.Opacity = 0;
        AnimateWindowBounds(showPill ? (live ? LiveWidth : HoverWidth) : IdleWidth, showPill ? (live ? LiveHeight : HoverHeight) : IdleHeight, animate);
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded) return;

        _isExpanded = expanded;
        if (expanded)
        {
            _previousPageName = _pages.FirstOrDefault(page => page.Visibility == Visibility.Visible)?.Name.Replace("Page", string.Empty) ?? "Home";
            IslandSurface.CornerRadius = new CornerRadius(0, 0, 28, 28);
            CompactContent.Visibility = Visibility.Collapsed;
            AlertContent.Visibility = Visibility.Collapsed;
            ExpandedContent.Visibility = Visibility.Visible;
            ExpandedContent.Opacity = 1;
            CompactContent.Opacity = 0;
            UpdateClockDisplay();
            AnimateWindowBounds(ExpandedWidth, GetExpandedHeightForCurrentPage());
            return;
        }

        ExpandedContent.Visibility = Visibility.Collapsed;
        SetCompactState(IslandSurface.IsMouseOver);
    }


    private void AnimateWindowBounds(double targetWidth, double targetHeight, bool animate = true)
    {
        // Keep the top edge fixed; snap width and animate only the lower edge.
        BeginAnimation(WidthProperty, null);
        BeginAnimation(LeftProperty, null);
        Width = targetWidth;
        Left = GetCenteredLeft(targetWidth);
        BeginAnimation(HeightProperty, null);
        if (!animate) { Height = targetHeight;  return; }
        var currentHeight = Math.Max(ActualHeight, Height);
        Height = currentHeight;
        if (Math.Abs(currentHeight - targetHeight) < 0.5) { Height = targetHeight;  return; }
        
        var animation = new DoubleAnimation(currentHeight, targetHeight, new Duration(TransitionDuration))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) =>
        {
            Height = targetHeight;
            BeginAnimation(HeightProperty, null);
            
        };
        BeginAnimation(HeightProperty, animation);
    }

    private double GetExpandedHeightForCurrentPage()
    {
        var currentPage = _pages.FirstOrDefault(page => page.Visibility == Visibility.Visible);
        var pageName = currentPage?.Name?.Replace("Page", string.Empty, StringComparison.Ordinal) ?? "Home";
        return GetExpandedHeight(pageName);
    }

    private static double GetExpandedHeight(string pageName) => pageName switch
    {
        "Home" => 250,
        "Music" => 240,
        "Tasks" => 265,
        "Focus" => 150,
        "Bible" => 265,
        "Themes" => 265,
        "Settings" => 250,
        "Weather" => 170,
        "Tray" => 170,
        "Clips" => 170,
        "Calendar" => 250,
        "System" => 170,
        "Mirror" => 170,
        _ => ExpandedHeight
    };

    private static double GetCenteredLeft(double windowWidth)
    {
        var area = SystemParameters.WorkArea;
        return area.Left + (area.Width - windowWidth) / 2;
    }

    private void PositionAtTopCenter()
    {
        Left = GetCenteredLeft(Width);
        Top = SystemParameters.WorkArea.Top + TopOffset;
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string pageName }) return;
        if (pageName == "Settings" && _isExpanded)
        {
            var active = _pages.FirstOrDefault(p => p.Visibility == Visibility.Visible)?.Name.Replace("Page", string.Empty) ?? "Home";
            if (active != "Settings") _previousPageName = active;
            pageName = active == "Settings" ? _previousPageName : "Settings";
        }
        var page = _pages.FirstOrDefault(p => p.Name == pageName + "Page");
        if (page is null) return;

        foreach (var item in _pages)
            item.Visibility = ReferenceEquals(item, page) ? Visibility.Visible : Visibility.Collapsed;

        SetActiveNavigation(pageName);
        if (_isExpanded)
            AnimateWindowBounds(ExpandedWidth, GetExpandedHeight(pageName));
    }

    private void SetActiveNavigation(string pageName)
    {
        var tabs = new Dictionary<string, (string Icon, string Label)>(StringComparer.Ordinal)
        {
            ["Home"] = ("⌂", "Home"),
            ["Music"] = ("♫", "Music"),
            ["Tasks"] = ("✓", "Tasks"),
            ["Focus"] = ("◷", "Focus"),
            ["Bible"] = ("▤", "Bible"),
            ["Settings"] = ("⚙", "Settings"),
            ["Weather"] = ("☼", "Weather"),
            ["Tray"] = ("▣", "Tray"),
            ["Clips"] = ("▧", "Clips"),
            ["Calendar"] = ("▦", "Calendar"),
            ["System"] = ("⌘", "System"),
            ["Mirror"] = ("◉", "Mirror"),
            ["Themes"] = ("⚙", "Themes")
        };

        foreach (var button in TopNavigation.Children.OfType<Button>())
        {
            var key = button.Tag?.ToString() ?? string.Empty;
            var isActive = string.Equals(key, pageName, StringComparison.Ordinal);
            if (tabs.TryGetValue(key, out var tab))
                button.Content = isActive ? $"{tab.Icon}  {tab.Label}" : tab.Icon;
            button.Padding = isActive ? new Thickness(11, 5, 11, 5) : new Thickness(8, 5, 8, 5);

            button.Background = isActive
                ? (Brush)(TryFindResource("CardBackgroundBrush") ?? Brushes.Transparent)
                : Brushes.Transparent;
            button.Foreground = (Brush)(TryFindResource(isActive ? "PrimaryTextBrush" : "MutedTextBrush")
                ?? Brushes.Gray);
        }
    }

    private void QuickTimer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string minutesText } ||
            !int.TryParse(minutesText, out var minutes))
            return;

        _focusSessionDurationSeconds = minutes * 60;
        _focusRemainingSeconds = _focusSessionDurationSeconds;
        _focusRunning = true;
        _focusTimer.Start();
        UpdateFocusDisplay();
        FocusStatusText.Text = $"{minutes}-minute focus session in progress.";
        DashboardFocusTimeText.ToolTip = "Focus session running";
        UpdateCompactLiveContent();
    }

    private void TaskSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string schedule })
            return;

        var due = schedule switch
        {
            "30" => DateTime.Now.AddMinutes(30),
            "60" => DateTime.Now.AddHours(1),
            "Tonight" => DateTime.Today.AddHours(20) <= DateTime.Now
                ? DateTime.Today.AddDays(1).AddHours(20)
                : DateTime.Today.AddHours(20),
            "Tomorrow" => DateTime.Today.AddDays(1).AddHours(9),
            _ => DateTime.Now
        };

        _selectedTaskDueAt = due;
        TaskDueDatePicker.SelectedDate = due.Date;
        TaskDueTimeInput.Text = due.ToString("HH:mm");
        TaskDueText.Text = $"Due {due:ddd, dd MMM · HH:mm}";
        TaskInput.ToolTip = "Add a task…";
    }

    private void TaskSetSpecificDue_Click(object sender, RoutedEventArgs e)
    {
        if (TaskDueDatePicker.SelectedDate is not DateTime date ||
            !TimeOnly.TryParse(TaskDueTimeInput.Text, out var time))
        {
            TaskDueText.Text = "Choose a date and enter time as HH:mm";
            return;
        }

        _selectedTaskDueAt = date.Date.Add(time.ToTimeSpan());
        TaskDueText.Text = $"Due {_selectedTaskDueAt:ddd, dd MMM · HH:mm}";
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        AddTask(TaskInput);
    }

    private void TaskInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddTask(TaskInput);
        e.Handled = true;
    }

    private void DashboardAddTask_Click(object sender, RoutedEventArgs e)
    {
        AddTask(DashboardTaskInput);
    }

    private void AddTask(TextBox input)
    {
        var title = input.Text.Trim();
        if (title.Length == 0)
            return;

        var parsed = _taskParser.Parse(title);
        if (string.IsNullOrWhiteSpace(parsed.Title))
            return;

        var task = new TaskItem(parsed.Title, parsed.DueAt ?? _selectedTaskDueAt);
        _selectedTaskDueAt = null;
        TaskDueDatePicker.SelectedDate = DateTime.Today;
        TaskDueTimeInput.Text = "09:00";
        TaskDueText.Text = "No due time selected";
        TaskInput.ToolTip = "Add a task…";
        task.PropertyChanged += Task_PropertyChanged;
        _tasks.Add(task);
        input.Clear();
        UpdateTaskCount();
        input.Focus();
    }


    private async Task LoadTasksAsync()
    {
        _isLoadingTasks = true;
        try
        {
            var loaded = await _taskService.LoadAsync();
            foreach (var task in _tasks)
                task.PropertyChanged -= Task_PropertyChanged;
            _tasks.Clear();
            foreach (var task in loaded)
            {
                task.PropertyChanged += Task_PropertyChanged;
                _tasks.Add(task);
            }
        }
        catch (Exception ex)
        {
            TaskEmptyText.Text = "Could not load tasks: " + ex.Message;
        }
        finally
        {
            _isLoadingTasks = false;
            UpdateTaskCount();
        }
    }

    private async Task SaveTasksAsync()
    {
        try
        {
            await _taskService.SaveAsync(_tasks);
        }
        catch (Exception ex)
        {
            TaskEmptyText.Text = "Could not save tasks: " + ex.Message;
        }
    }

    private void RemoveTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskItem task })
            return;

        task.PropertyChanged -= Task_PropertyChanged;
        _tasks.Remove(task);
        UpdateTaskCount();
    }

    private async void Tasks_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateTaskCount();
        if (!_isLoadingTasks)
            await SaveTasksAsync();
    }

    private void Task_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskItem.IsCompleted))
        {
            UpdateTaskCount();
            _ = SaveTasksAsync();
        }
    }

    private void UpdateTaskCount()
    {
        var completed = _tasks.Count(task => task.IsCompleted);
        var pending = _tasks.Count - completed;

        TaskCountText.Text = $"{pending} open";
        TaskSummaryText.Text = $"{pending} open · {completed} done";
        HomeTaskCountText.Text = $"{pending} pending";
        DashboardTaskSummaryText.Text = $"{pending} open · {completed} done";
        TaskEmptyText.Visibility = _tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var calendarTasks = _tasks.Where(task => task.DueAt.HasValue &&
                task.DueAt.Value.Date == _selectedCalendarDate.Date && !task.IsCompleted)
            .OrderBy(task => task.DueAt).ToList();
        CalendarTaskList.ItemsSource = calendarTasks;
        CalendarEmptyText.Text = $"No tasks or reminders for {_selectedCalendarDate:dd MMM}.";
        CalendarEmptyText.Visibility = calendarTasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusStart_Click(object sender, RoutedEventArgs e)
    {
        if (_focusRemainingSeconds <= 0) _focusRemainingSeconds = _focusSessionDurationSeconds;
        _focusRunning = true;
        _focusTimer.Start();
        FocusStatusText.Text = "Focus session in progress.";
        DashboardFocusTimeText.ToolTip = "Focus session running";
        UpdateCompactLiveContent();
    }

    private void FocusDuration_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string minutesText } || !int.TryParse(minutesText, out var minutes) || minutes <= 0)
            return;

        _focusRunning = false;
        _focusTimer.Stop();
        _focusSessionDurationSeconds = minutes * 60;
        _focusRemainingSeconds = _focusSessionDurationSeconds;
        FocusStatusText.Text = $"{minutes}-minute session selected.";
        DashboardFocusTimeText.ToolTip = "Focus session ready";
        UpdateFocusDisplay();
    }

    private void FocusPause_Click(object sender, RoutedEventArgs e)
    {
        _focusRunning = false;
        _focusTimer.Stop();
        FocusStatusText.Text = "Session paused.";
        DashboardFocusTimeText.ToolTip = "Focus session paused";
        UpdateCompactLiveContent();
    }

    private void FocusReset_Click(object sender, RoutedEventArgs e)
    {
        _focusRunning = false;
        _focusTimer.Stop();
        _focusRemainingSeconds = _focusSessionDurationSeconds;
        FocusStatusText.Text = "Ready when you are.";
        DashboardFocusTimeText.ToolTip = "Focus session ready";
        UpdateFocusDisplay();
    }

    private void FocusTimer_Tick(object? sender, EventArgs e)
    {
        if (!_focusRunning) return;
        if (_focusRemainingSeconds > 0) _focusRemainingSeconds--;
        UpdateFocusDisplay();

        if (_focusRemainingSeconds == 0)
        {
            _focusRunning = false;
            _focusTimer.Stop();
            FocusStatusText.Text = "Session complete. Take a break.";
            DashboardFocusTimeText.ToolTip = "Session complete";
            UpdateCompactLiveContent();
        }
    }

    private void UpdateFocusDisplay()
    {
        var minutes = _focusRemainingSeconds / 60;
        var seconds = _focusRemainingSeconds % 60;
        FocusTimeText.Text = $"{minutes:00}:{seconds:00}";
        DashboardFocusTimeText.Text = FocusTimeText.Text;
        UpdateCompactLiveContent();
    }

    private void ThemePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ThemePicker.SelectedItem is not ComboBoxItem item) return;

        var name = item.Content?.ToString() ?? "Obsidian";
        var palette = _themeService.GetPreset(name);
        _themeService.Apply(palette);
        PopulatePaletteInputs(palette);
        ThemeStatusText.Text = $"'{name}' preset applied. Adjust colors or save your own palette.";
    }

    private void ApplyCustomTheme_Click(object sender, RoutedEventArgs e)
    {
        var palette = BuildPaletteFromInputs();
        if (palette is null) return;

        _themeService.Apply(palette);
        ThemeStatusText.Text = "Custom palette preview applied. Save it to keep it after restarting Selah.";
    }

    private void SaveCustomTheme_Click(object sender, RoutedEventArgs e)
    {
        var palette = BuildPaletteFromInputs();
        if (palette is null) return;

        _themeService.Apply(palette);
        if (_themeService.Save(palette))
            ThemeStatusText.Text = "Custom palette saved locally. Selah will restore it on next launch.";
        else
            ThemeStatusText.Text = "Could not save the palette. Check write access to your AppData folder.";
    }

    private ThemePalette? BuildPaletteFromInputs()
    {
        var palette = new ThemePalette(
            "My Custom Palette",
            BackgroundColorInput.Text.Trim(),
            SurfaceColorInput.Text.Trim(),
            PrimaryColorInput.Text.Trim(),
            SecondaryColorInput.Text.Trim(),
            TextColorInput.Text.Trim(),
            MutedColorInput.Text.Trim(),
            BorderColorInput.Text.Trim(),
            "#55D6A5",
            "#F5C76A",
            "#FF6B78");

        if (ThemeService.IsValid(palette)) return palette;

        ThemeStatusText.Text = "Invalid HEX color. Every field must use the #RRGGBB format.";
        return null;
    }


    private void CalendarDate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DateTime date }) return;
        _selectedCalendarDate = date.Date;
        CalendarDateText.Text = date.ToString("dddd, dd MMMM yyyy").ToUpperInvariant();
        UpdateTaskCount();
    }

    private void CalendarAddReminder_Click(object sender, RoutedEventArgs e)
    {
        var title = CalendarReminderTitleInput.Text.Trim();
        if (title.Length == 0 || !TimeOnly.TryParse(CalendarReminderTimeInput.Text, out var time))
        {
            CalendarDateText.Text = "ENTER A TITLE AND TIME (HH:mm)";
            return;
        }

        var dueAt = _selectedCalendarDate.Date.Add(time.ToTimeSpan());
        var reminder = new TaskItem(title, dueAt);
        reminder.PropertyChanged += Task_PropertyChanged;
        _tasks.Add(reminder);
        CalendarReminderTitleInput.Clear();
        CalendarDateText.Text = $"REMINDER ADDED · {dueAt:ddd, dd MMM HH:mm}";
    }

    private async Task InitializeBibleAsync()
    {
        try
        {
            var verse = await _bibleService.GetRandomAsync();
            if (verse is not null)
                DisplayBibleVerse(verse, "VERSE OF THE DAY");
        }
        catch (Exception ex)
        {
            BibleVerseText.Text = "The offline verse library could not be loaded.";
            BibleVerseReferenceText.Text = ex.Message;
        }
    }

    private void DisplayBibleVerse(BibleVerse verse, string category)
    {
        _currentBibleVerse = verse;
        BibleVerseKindText.Text = category;
        BibleVerseText.Text = verse.Text;
        BibleVerseReferenceText.Text = verse.Reference + "  ·  WEB";
        BibleVerseText.Opacity = 0;
        BibleVerseText.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void BibleTranslation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || BibleTranslationCombo.SelectedItem is not ComboBoxItem item) return;
        var selected = item.Content?.ToString() ?? string.Empty;
        if (selected.StartsWith("WEB", StringComparison.OrdinalIgnoreCase)) return;

        // The bundled offline data currently contains WEB only; never mislabel WEB as another translation.
        BibleCopyStatusText.Text = $"{selected.Split('·')[0].Trim()} text is not installed. WEB remains the available offline translation.";
        BibleTranslationCombo.SelectedIndex = 0;
    }

    private async void BibleRandom_Click(object sender, RoutedEventArgs e)
    {
        var verse = await _bibleService.GetRandomAsync();
        if (verse is not null)
            DisplayBibleVerse(verse, "RANDOM VERSE");
    }

    private async void BibleSearch_Click(object sender, RoutedEventArgs e)
    {
        var results = await _bibleService.SearchAsync(BibleSearchInput.Text);
        BibleSearchResults.ItemsSource = results;
        if (results.Count == 0)
            BibleCopyStatusText.Text = "No offline match";
        else
            BibleCopyStatusText.Text = $"{results.Count} result(s)";
    }

    private async void BibleSearchInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        var results = await _bibleService.SearchAsync(BibleSearchInput.Text);
        BibleSearchResults.ItemsSource = results;
        BibleCopyStatusText.Text = results.Count == 0 ? "No offline match" : $"{results.Count} result(s)";
        e.Handled = true;
    }

    private void BibleSearchResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BibleSearchResults.SelectedItem is BibleVerse verse)
            DisplayBibleVerse(verse, "SEARCH RESULT");
    }

    private void BibleCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_currentBibleVerse is null) return;
        Clipboard.SetText($"\u201c{_currentBibleVerse.Text}\u201d \u2014 {_currentBibleVerse.Reference} (WEB)");
        BibleCopyStatusText.Text = "Copied";
    }

    private void BibleMarkRead_Click(object sender, RoutedEventArgs e)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (_reminderSettings.LastReadDate == today) return;
        _bibleStreak = _reminderSettings.LastReadDate == today.AddDays(-1)
            ? _reminderSettings.CurrentStreak + 1
            : 1;
        _reminderSettings.LastReadDate = today;
        _reminderSettings.CurrentStreak = _bibleStreak;
        _reminderSettingsStore.Save(_reminderSettings);
        BibleStreakText.Text = $"{_bibleStreak}-day streak";
    }

    private async Task InitializeMediaAsync()
    {
        try
        {
            await _mediaPlayer.InitializeAsync();
            await RefreshMediaAsync();
            _mediaRefreshTimer.Start();
            _mediaProgressTimer.Start();
        }
        catch (Exception ex)
        {
            PlayerStatusText.Text = "Media service unavailable: " + ex.Message;
        }
    }

    private async Task RefreshMediaAsync()
    {
        if (_isRefreshingMedia) return;
        _isRefreshingMedia = true;
        try
        {
            var media = await _mediaPlayer.GetCurrentMediaAsync();
            var hasSession = media is not null;
            var wasPlaying = _mediaIsPlaying;
            _mediaIsPlaying = media?.IsPlaying == true;

            PlayerTitleText.Text = hasSession ? media!.Title : "Nothing playing";
            PlayerArtistText.Text = hasSession
                ? (string.IsNullOrWhiteSpace(media!.Artist) ? media!.AppName : media!.Artist)
                : "Start music on your PC";
            PlayerStatusText.Text = hasSession ? media!.PlaybackStatus : "Waiting for a media session";
            DashboardNowPlayingTitle.Text = hasSession ? media!.Title : "Nothing playing";
            DashboardNowPlayingArtist.Text = hasSession
                ? (string.IsNullOrWhiteSpace(media!.Artist) ? media!.AppName : media!.Artist)
                : "Start audio on your PC";

            var artworkBytes = media?.ArtworkBytes;
            if (artworkBytes is not null &&
                (_currentArtwork is null || _lastArtworkBytes is null || !_lastArtworkBytes.AsSpan().SequenceEqual(artworkBytes)))
            {
                // Retry decoding on later refreshes if a provider returns an incomplete thumbnail stream.
                var decodedArtwork = CreateArtwork(artworkBytes);
                _currentArtwork = decodedArtwork;
                _lastArtworkBytes = decodedArtwork is null ? null : artworkBytes.ToArray();
            }
            else if (artworkBytes is null)
            {
                _currentArtwork = null;
                _lastArtworkBytes = null;
            }

            var artwork = _currentArtwork;
            MediaArtworkImage.Source = artwork;
            DashboardArtworkImage.Source = artwork;
            CompactArtworkImage.Source = artwork;
            CompactTrackTitle.Text = hasSession ? media!.Title : "Selah";
            DashboardArtworkImage.Visibility = artwork is null ? Visibility.Collapsed : Visibility.Visible;
            MediaArtworkImage.Visibility = artwork is null ? Visibility.Collapsed : Visibility.Visible;
            MediaArtworkPlaceholder.Visibility = artwork is null ? Visibility.Visible : Visibility.Collapsed;
            DashboardArtworkPlaceholder.Visibility = artwork is null ? Visibility.Visible : Visibility.Collapsed;
            CompactArtworkPlaceholder.Visibility = artwork is null ? Visibility.Visible : Visibility.Collapsed;

            PreviousTrackButton.IsEnabled = hasSession && media!.CanSkipPrevious;
            NextTrackButton.IsEnabled = hasSession && media!.CanSkipNext;
            DashboardPreviousTrackButton.IsEnabled = hasSession && media!.CanSkipPrevious;
            DashboardNextTrackButton.IsEnabled = hasSession && media!.CanSkipNext;
            DashboardPlayPauseButton.IsEnabled = hasSession && media!.CanPlayPause;
            PlayPauseButton.IsEnabled = hasSession && media!.CanPlayPause;
            PlayPauseButton.Content = hasSession && media!.IsPlaying
                ? ((char)0xE769).ToString()
                : ((char)0xE768).ToString();
            DashboardPlayPauseButton.Content = PlayPauseButton.Content;

            if (hasSession && media!.Duration > TimeSpan.Zero)
            {
                _mediaMinimumSeekSeconds = Math.Max(0, (media.MinSeekTime - media.StartTime).TotalSeconds);
                _mediaMaximumSeekSeconds = media.MaxSeekTime > media.StartTime
                    ? (media.MaxSeekTime - media.StartTime).TotalSeconds
                    : media.Duration.TotalSeconds;
                _mediaDurationSeconds = media.Duration.TotalSeconds;
                _mediaPositionSeconds = media.Position.TotalSeconds;
                // Use the timestamp attached to the Windows timeline sample, not the time
                // at which this async refresh happened to finish.
                _mediaPositionUpdatedAt = media.PositionTimestamp;
                _mediaCanSeek = media.CanSeek && _mediaMaximumSeekSeconds > _mediaMinimumSeekSeconds;

                foreach (var seekBar in new[] { PlayerSeekBar, DashboardSeekBar })
                {
                    seekBar.Minimum = _mediaMinimumSeekSeconds;
                    seekBar.Maximum = Math.Max(_mediaMinimumSeekSeconds + 0.1, _mediaMaximumSeekSeconds);
                    seekBar.IsEnabled = _mediaCanSeek;
                }
                PlayerDurationText.Text = FormatMediaTime(media.Duration);
                UpdateMediaProgress();
            }
            else
            {
                _mediaPositionSeconds = 0;
                _mediaDurationSeconds = 0;
                _mediaCanSeek = false;
                foreach (var seekBar in new[] { PlayerSeekBar, DashboardSeekBar })
                {
                    seekBar.Minimum = 0;
                    seekBar.Maximum = 100;
                    seekBar.Value = 0;
                    seekBar.IsEnabled = false;
                }
                PlayerPositionText.Text = "0:00";
                PlayerDurationText.Text = "0:00";
            }
            UpdateCompactLiveContent();
            if (wasPlaying != _mediaIsPlaying) UpdateEqualizerAnimation();
        }
        catch (Exception ex)
        {
            PlayerStatusText.Text = "Could not read media session: " + ex.Message;
        }
        finally
        {
            _isRefreshingMedia = false;
        }
    }

    private void UpdateMediaProgress()
    {
        if (_mediaDurationSeconds <= 0) return;
        var elapsed = _mediaIsPlaying
            ? Math.Max(0, (DateTimeOffset.UtcNow - _mediaPositionUpdatedAt).TotalSeconds)
            : 0;
        var upperBound = Math.Max(_mediaMinimumSeekSeconds, Math.Min(_mediaMaximumSeekSeconds, _mediaDurationSeconds));
        var position = Math.Clamp(_mediaPositionSeconds + elapsed, _mediaMinimumSeekSeconds, upperBound);

        if (!PlayerSeekBar.IsMouseCaptureWithin) PlayerSeekBar.Value = position;
        if (!DashboardSeekBar.IsMouseCaptureWithin) DashboardSeekBar.Value = position;
        PlayerPositionText.Text = FormatMediaTime(TimeSpan.FromSeconds(position));
    }

    private void UpdateCompactLiveContent()
    {
        if (!IsLoaded || _isExpanded || _alertActive) return;
        CompactStatusText.Text = _focusRunning ? FocusTimeText.Text : (_mediaIsPlaying ? "LIVE" : "—");
        CompactTrackTitle.Text = string.IsNullOrWhiteSpace(PlayerTitleText.Text) ? "Selah" : PlayerTitleText.Text;
        UpdateEqualizerAnimation();
        if ((_mediaIsPlaying || _focusRunning) && CompactPillToggle.IsChecked.GetValueOrDefault(true))
        {
            CompactContent.Visibility = Visibility.Visible;
            CompactContent.Opacity = 1;
            CompactLiveContent.Visibility = Visibility.Visible;
            DormantContent.Visibility = Visibility.Collapsed;
            IslandSurface.CornerRadius = new CornerRadius(0, 0, 20, 20);
            if (!_isHovered) AnimateWindowBounds(LiveWidth, LiveHeight);
        }
        else if (!_isHovered) SetCompactState(false);
    }

    private void UpdateEqualizerAnimation()
    {
        if (_mediaIsPlaying)
        {
            if (_equalizerIsAnimating) return;
            _equalizerIsAnimating = true;
            EqBar1.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(4, 10, TimeSpan.FromMilliseconds(320)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            EqBar2.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(7, 13, TimeSpan.FromMilliseconds(410)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            EqBar3.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(5, 11, TimeSpan.FromMilliseconds(360)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            return;
        }

        _equalizerIsAnimating = false;
        EqBar1.BeginAnimation(FrameworkElement.HeightProperty, null);
        EqBar2.BeginAnimation(FrameworkElement.HeightProperty, null);
        EqBar3.BeginAnimation(FrameworkElement.HeightProperty, null);
        EqBar1.Height = 6; EqBar2.Height = 11; EqBar3.Height = 8;
    }

    private void ReminderScheduler_ReminderDue(object? sender, EventArgs e)
    {
        _reminderSettingsStore.Save(_reminderSettings);
        ShowReminderAlert();
    }

    private void ShowReminderAlert()
    {
        _alertActive = true;
        _isExpanded = false;
        AlertVerseReferenceText.Text = _currentBibleVerse?.Reference ?? "Daily Bible reading";
        CompactContent.Visibility = Visibility.Collapsed;
        ExpandedContent.Visibility = Visibility.Collapsed;
        AlertContent.Visibility = Visibility.Visible;
        AlertContent.Opacity = 1;
        IslandSurface.CornerRadius = new CornerRadius(0, 0, 24, 24);
        AnimateWindowBounds(AlertWidth, AlertHeight);
    }

    private void DismissReminderAlert()
    {
        _alertActive = false;
        AlertContent.Visibility = Visibility.Collapsed;
        AlertContent.Opacity = 0;
        SetCompactState(false);
    }

    private void ReminderDismiss_Click(object sender, RoutedEventArgs e) => DismissReminderAlert();

    private void ReminderReadNow_Click(object sender, RoutedEventArgs e)
    {
        _alertActive = false;
        BibleMarkRead_Click(sender, e);
        foreach (var page in _pages) page.Visibility = page == BiblePage ? Visibility.Visible : Visibility.Collapsed;
        SetActiveNavigation("Bible");
        SetExpanded(true);
    }

    private void ContextPin_Click(object sender, RoutedEventArgs e) => SetPinned(!_isPinned);

    private void PinToggle_Click(object sender, RoutedEventArgs e) => SetPinned(!_isPinned);

    private void SetPinned(bool pinned)
    {
        _isPinned = pinned;
        PinButton.Foreground = (Brush)(TryFindResource(pinned ? "PrimaryTextBrush" : "MutedTextBrush") ?? Brushes.Gray);
        PinButton.ToolTip = pinned ? "Island pinned" : "Pin / unpin island";
        PinButton.Content = pinned ? "◆" : "⌖";
    }

    private void ReminderToggle_Changed(object sender, RoutedEventArgs e)
    {
        _reminderSettings.IsEnabled = BibleReminderToggle.IsChecked == true;
        _reminderSettingsStore.Save(_reminderSettings);
        _reminderScheduler.CheckNow();
    }

    private void ReminderTime_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox input || !TimeOnly.TryParse(input.Text, out var time)) return;
        _reminderSettings.ReminderTime = time;
        _reminderSettingsStore.Save(_reminderSettings);
        if (BibleReminderTimeInput.Text != time.ToString("HH:mm")) BibleReminderTimeInput.Text = time.ToString("HH:mm");
        if (SettingsReminderTimeInput.Text != time.ToString("HH:mm")) SettingsReminderTimeInput.Text = time.ToString("HH:mm");
        _reminderScheduler.CheckNow();
    }

    private void ContextSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_isExpanded) SetExpanded(true);
        foreach (var page in _pages) page.Visibility = page == SettingsPage ? Visibility.Visible : Visibility.Collapsed;
        SetActiveNavigation("Settings");
        AnimateWindowBounds(ExpandedWidth, GetExpandedHeight("Settings"));
    }

    private void ContextExit_Click(object sender, RoutedEventArgs e) => Close();

    private static BitmapImage? CreateArtwork(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
            return null;

        try
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 512;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatMediaTime(TimeSpan value)
    {
        var totalSeconds = Math.Max(0, (long)value.TotalSeconds);
        var hours = totalSeconds / 3600;
        var minutes = (totalSeconds % 3600) / 60;
        var seconds = totalSeconds % 60;

        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{totalSeconds / 60}:{seconds:00}";
    }

    private void PlayerSeekBar_Seek(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Preview events run before Slider updates its Value. Defer until the
        // current input event has completed so we seek to the clicked position.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            await SeekToSelectedPositionAsync(PlayerSeekBar)));
    }

    private async void PlayerSeekBar_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        await SeekToSelectedPositionAsync(PlayerSeekBar);
    }

    private void DashboardSeekBar_Seek(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            await SeekToSelectedPositionAsync(DashboardSeekBar)));
    }

    private async Task SeekToSelectedPositionAsync(Slider seekBar)
    {
        if (!seekBar.IsEnabled)
            return;

        var requestedPosition = Math.Clamp(seekBar.Value, _mediaMinimumSeekSeconds, _mediaMaximumSeekSeconds);
        var accepted = await _mediaPlayer.SeekAsync(TimeSpan.FromSeconds(requestedPosition));
        if (!accepted)
        {
            PlayerStatusText.Text = "This media app rejected seeking";
            return;
        }

        // Update optimistically. The next Windows timeline sample will reconcile
        // the displayed position with the media provider's actual playback position.
        _mediaPositionSeconds = requestedPosition;
        _mediaPositionUpdatedAt = DateTimeOffset.UtcNow;
        UpdateMediaProgress();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        await _mediaPlayer.TogglePlayPauseAsync();
        await RefreshMediaAsync();
    }

    private async void PreviousTrack_Click(object sender, RoutedEventArgs e)
    {
        await _mediaPlayer.SkipPreviousAsync();
        await RefreshMediaAsync();
    }

    private async void NextTrack_Click(object sender, RoutedEventArgs e)
    {
        await _mediaPlayer.SkipNextAsync();
        await RefreshMediaAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _mediaRefreshTimer.Stop();
        _mediaProgressTimer.Stop();
        _focusTimer.Stop();
        _clockTimer.Stop();
        _mediaPlayer.Dispose();
        _reminderScheduler.ReminderDue -= ReminderScheduler_ReminderDue;
        _reminderScheduler.Dispose();
        _reminderSettingsStore.Save(_reminderSettings);
        base.OnClosed(e);
    }

    private void PopulatePaletteInputs(ThemePalette palette)
    {
        BackgroundColorInput.Text = palette.Background;
        SurfaceColorInput.Text = palette.Surface;
        PrimaryColorInput.Text = palette.Primary;
        SecondaryColorInput.Text = palette.Secondary;
        TextColorInput.Text = palette.Text;
        MutedColorInput.Text = palette.Muted;
        BorderColorInput.Text = palette.Border;
    }
}
