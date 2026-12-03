using System.Collections.ObjectModel;
using System.Globalization;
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

    public TaskPage()
    {
        InitializeComponent();
        TasksList.ItemsSource = _tasks;
        Loaded += TaskPage_Loaded;
    }

    private void TaskPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_tasks.Count > 0)
            return;

        foreach (var task in _taskService.Load())
            _tasks.Add(task);

        RefreshTaskCount();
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

        var task = new TaskItem { Title = title, DueAt = dueAt };
        _tasks.Insert(0, task);
        PersistTasks();
        TaskTitleInput.Clear();
        DueDateInput.Text = DatePlaceholder;
        DueDateInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        DueTimeInput.Text = TimePlaceholder;
        DueTimeInput.Foreground = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString("#969486")!;
        TaskTitleInput.Focus();
        TaskStatusText.Text = "Task added";
        RefreshTaskCount();
    }

    private void TaskCompletion_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            PersistTasks();
            RefreshTaskCount();
        }
    }

    private void DeleteTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskItem task })
            return;

        _tasks.Remove(task);
        PersistTasks();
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
        EmptyStateText.Visibility = _tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
