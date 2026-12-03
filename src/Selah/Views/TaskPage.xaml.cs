using System.Collections.ObjectModel;
using System.Globalization;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Selah.Models;
using Selah.Services;

namespace Selah.Views;

public partial class TaskPage : UserControl
{
    private const string TitlePlaceholder = "Add a task...";
    private const string DatePlaceholder = "dd MMM yyyy";
    private const string TimePlaceholder = "HH:mm";

    private readonly TaskService _taskService = new();
    private readonly ObservableCollection<TaskItem> _tasks = new();
    private ICollectionView? _tasksView;
    private string _activeFilter = "Today";
    private TaskItem? _editingTask;

    public TaskPage()
    {
        InitializeComponent();
        TasksList.ItemsSource = _tasks;
        _tasksView = CollectionViewSource.GetDefaultView(_tasks);
        _tasksView.Filter = FilterTask;
        Loaded += TaskPage_Loaded;
    }

    private void TaskPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_tasks.Count > 0)
            return;

        foreach (var task in _taskService.Load())
            _tasks.Add(task);

        RefreshTaskCount();
        UpdateFilterAppearance();
        _tasksView?.Refresh();
    }

    private bool FilterTask(object item)
    {
        if (item is not TaskItem task || task.IsCompleted)
            return false;

        var today = DateTime.Today;
        return _activeFilter switch
        {
            "Today" => task.DueAt is { } due && due.Date <= today,
            "Upcoming" => task.DueAt is { } due && due.Date > today,
            "Anytime" => task.DueAt is null,
            _ => true
        };
    }

    private void TaskFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string filter })
            return;

        _activeFilter = filter;
        _tasksView?.Refresh();
        UpdateFilterAppearance();
        EmptyStateText.Text = _tasksView?.IsEmpty == true
            ? filter == "Today" ? "Nothing due today" : $"No {filter.ToLowerInvariant()} tasks"
            : string.Empty;
        EmptyStateText.Visibility = _tasksView?.IsEmpty == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateFilterAppearance()
    {
        var filters = new[]
        {
            (TodayFilterButton, "Today"),
            (UpcomingFilterButton, "Upcoming"),
            (AnytimeFilterButton, "Anytime"),
            (AllFilterButton, "All")
        };

        foreach (var (button, name) in filters)
        {
            var selected = _activeFilter == name;
            button.Background = selected
                ? (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#302F25")!
                : System.Windows.Media.Brushes.Transparent;
            button.Foreground = selected
                ? (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!
                : (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        }
    }

    private void TaskTitleInput_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (TaskTitleInput.Text == TitlePlaceholder)
        {
            TaskTitleInput.Text = string.Empty;
            TaskTitleInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;
        }
    }

    private void TaskTitleInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TaskTitleInput.Text))
        {
            TaskTitleInput.Text = TitlePlaceholder;
            TaskTitleInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        }
    }

    private void DueDateInput_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DueDateInput.Text == DatePlaceholder)
            DueDateInput.Clear();
        DueDateInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;
    }

    private void DueDateInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DueDateInput.Text))
            DueDateInput.Text = DatePlaceholder;
        if (DueDateInput.Text == DatePlaceholder)
            DueDateInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
    }

    private void DueTimeInput_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DueTimeInput.Text == TimePlaceholder)
            DueTimeInput.Clear();
        DueTimeInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;
    }

    private void DueTimeInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DueTimeInput.Text))
            DueTimeInput.Text = TimePlaceholder;
        if (DueTimeInput.Text == TimePlaceholder)
            DueTimeInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
    }

    private void TaskTitleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTask_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        var title = TaskTitleInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(title) || title == TitlePlaceholder)
        {
            TaskStatusText.Text = "Enter a task name first";
            return;
        }

        DateTime? dueAt = null;
        var dateText = DueDateInput.Text.Trim();
        var timeText = DueTimeInput.Text.Trim();
        var hasDate = !string.IsNullOrWhiteSpace(dateText) && dateText != DatePlaceholder;
        var hasTime = !string.IsNullOrWhiteSpace(timeText) && timeText != TimePlaceholder;

        if (hasDate)
        {
            if (!DateTime.TryParseExact(dateText,
                    new[] { "d MMM yyyy", "dd MMM yyyy", "yyyy-MM-dd" },
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                TaskStatusText.Text = "Date format: 04 Dec 2026";
                return;
            }

            var time = TimeSpan.Zero;
            if (hasTime && !TimeSpan.TryParseExact(timeText,
                    new[] { "h\\:mm", "hh\\:mm" },
                    CultureInfo.InvariantCulture, out time))
            {
                TaskStatusText.Text = "Time format: 09:30";
                return;
            }

            dueAt = date.Date.Add(time);
        }
        else if (hasTime)
        {
            TaskStatusText.Text = "Add a date when setting a time";
            return;
        }

        if (_editingTask is not null)
        {
            _editingTask.Title = title;
            _editingTask.DueAt = dueAt;
            _editingTask = null;
            TaskStatusText.Text = "Task updated";
            TaskSubmitButton.Content = "+";
            CancelEditButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            var task = new TaskItem { Title = title, DueAt = dueAt };
            _tasks.Insert(0, task);
            TaskStatusText.Text = "Task added";
        }

        PersistTasks();
        _tasksView?.Refresh();
        TaskTitleInput.Clear();
        DueDateInput.Text = DatePlaceholder;
        DueDateInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        DueTimeInput.Text = TimePlaceholder;
        DueTimeInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        TaskTitleInput.Focus();
        RefreshTaskCount();
    }

    private void TaskCompletion_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            PersistTasks();
            _tasksView?.Refresh();
            RefreshTaskCount();
        }
    }

    private void EditTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskItem task })
            return;

        _editingTask = task;
        TaskTitleInput.Text = task.Title;
        TaskTitleInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;

        if (task.DueAt is { } dueAt)
        {
            DueDateInput.Text = dueAt.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            DueTimeInput.Text = dueAt.TimeOfDay == TimeSpan.Zero
                ? TimePlaceholder
                : dueAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            DueDateInput.Text = DatePlaceholder;
            DueTimeInput.Text = TimePlaceholder;
        }

        var muted = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        DueDateInput.Foreground = DueDateInput.Text == DatePlaceholder
            ? muted
            : (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;
        DueTimeInput.Foreground = DueTimeInput.Text == TimePlaceholder
            ? muted
            : (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#F1EEE5")!;

        TaskSubmitButton.Content = "✓";
        CancelEditButton.Visibility = Visibility.Visible;
        TaskStatusText.Text = "Editing task";
        TaskTitleInput.Focus();
        TaskTitleInput.CaretIndex = TaskTitleInput.Text.Length;
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        _editingTask = null;
        TaskTitleInput.Text = TitlePlaceholder;
        TaskTitleInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        DueDateInput.Text = DatePlaceholder;
        DueDateInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        DueTimeInput.Text = TimePlaceholder;
        DueTimeInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        TaskSubmitButton.Content = "+";
        CancelEditButton.Visibility = Visibility.Collapsed;
        TaskStatusText.Text = "Edit cancelled";
    }

    private void DeleteTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskItem task })
            return;

        _tasks.Remove(task);
        PersistTasks();
        _tasksView?.Refresh();
        TaskStatusText.Text = "Task deleted";
        RefreshTaskCount();
    }


    private void PersistTasks()
    {
        try
        {
            _taskService.Save(_tasks);
        }
        catch
        {
            TaskStatusText.Text = "Unable to save tasks";
        }
    }

    private void RefreshTaskCount()
    {
        var remaining = _tasks.Count(task => !task.IsCompleted);
        TaskCountText.Text = remaining.ToString(CultureInfo.InvariantCulture);
        if (_tasksView?.IsEmpty == true)
        {
            EmptyStateText.Text = _activeFilter == "Today" ? "Nothing due today" : $"No {_activeFilter.ToLowerInvariant()} tasks";
            EmptyStateText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyStateText.Visibility = Visibility.Collapsed;
        }
    }
}
