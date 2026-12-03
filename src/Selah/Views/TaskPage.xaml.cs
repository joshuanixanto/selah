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
    private readonly TaskService _taskService = new();
    private readonly ObservableCollection<TaskItem> _tasks = new();
    private ICollectionView? _tasksView;
    private string _activeFilter = "Today";
    private TaskItem? _editingTask;
    private bool _formattingDateInput;
    private bool _formattingTimeInput;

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

    private void TaskTitleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTask_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void DueDateInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_formattingDateInput || sender is not TextBox input)
            return;

        var digitsBeforeCaret = input.Text.Take(input.CaretIndex).Count(char.IsDigit);
        var digits = new string(input.Text.Where(char.IsDigit).Take(8).ToArray());
        var formatted = digits.Length switch
        {
            <= 2 => digits,
            <= 4 => $"{digits[..2]}/{digits[2..]}",
            _ => $"{digits[..2]}/{digits[2..4]}/{digits[4..]}"
        };

        _formattingDateInput = true;
        input.Text = formatted;
        input.CaretIndex = GetFormattedCaretIndex(digitsBeforeCaret, 2, 4, formatted.Length);
        _formattingDateInput = false;
    }

    private void DueTimeInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_formattingTimeInput || sender is not TextBox input)
            return;

        var digitsBeforeCaret = input.Text.Take(input.CaretIndex).Count(char.IsDigit);
        var digits = new string(input.Text.Where(char.IsDigit).Take(4).ToArray());
        var formatted = digits.Length <= 2 ? digits : $"{digits[..2]}:{digits[2..]}";

        _formattingTimeInput = true;
        input.Text = formatted;
        input.CaretIndex = GetFormattedCaretIndex(digitsBeforeCaret, 2, -1, formatted.Length);
        _formattingTimeInput = false;
    }

    private static int GetFormattedCaretIndex(int digitCount, int firstSeparatorAfter, int secondSeparatorAfter, int textLength)
    {
        var caret = digitCount;
        if (digitCount > firstSeparatorAfter)
            caret++;
        if (secondSeparatorAfter > 0 && digitCount > secondSeparatorAfter)
            caret++;
        return Math.Min(caret, textLength);
    }

    private void DateTimeInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox input || input.SelectionLength != 0 || input.CaretIndex == 0)
            return;

        if (e.Key == Key.Back && input.Text[input.CaretIndex - 1] is '/' or ':')
            input.CaretIndex--;
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        var title = TaskTitleInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            TaskStatusText.Text = "Enter a task name first";
            return;
        }

        DateTime? dueAt = null;
        var dateText = DueDateInput.Text.Trim();
        var timeText = DueTimeInput.Text.Trim();
        var hasDate = !string.IsNullOrWhiteSpace(dateText);
        var hasTime = !string.IsNullOrWhiteSpace(timeText);

        if (hasDate)
        {
            if (!DateTime.TryParseExact(dateText, "dd/MM/yyyy",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                TaskStatusText.Text = "Date format: DD/MM/YYYY";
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
        DueDateInput.Clear();
        DueTimeInput.Clear();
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
            DueDateInput.Text = dueAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            DueTimeInput.Text = dueAt.TimeOfDay == TimeSpan.Zero
                ? string.Empty
                : dueAt.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            DueDateInput.Clear();
            DueTimeInput.Clear();
        }

        TaskSubmitButton.Content = "✓";
        CancelEditButton.Visibility = Visibility.Visible;
        TaskStatusText.Text = "Editing task";
        TaskTitleInput.Focus();
        TaskTitleInput.CaretIndex = TaskTitleInput.Text.Length;
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        _editingTask = null;
        TaskTitleInput.Clear();
        DueDateInput.Clear();
        DueTimeInput.Clear();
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
