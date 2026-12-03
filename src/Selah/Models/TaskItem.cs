using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Selah.Models;

public sealed class TaskItem : INotifyPropertyChanged
{
    private string _title = string.Empty;
    private bool _isCompleted;
    private DateTime? _dueAt;

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnPropertyChanged();
        }
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted == value) return;
            _isCompleted = value;
            OnPropertyChanged();
        }
    }

    public DateTime? DueAt
    {
        get => _dueAt;
        set
        {
            if (_dueAt == value) return;
            _dueAt = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DueLabel));
        }
    }

    [JsonIgnore]
    public string DueLabel => DueAt is null
        ? string.Empty
        : DueAt.Value.ToString(DueAt.Value.TimeOfDay == TimeSpan.Zero
            ? "ddd, dd MMM yyyy"
            : "ddd, dd MMM · HH:mm");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
