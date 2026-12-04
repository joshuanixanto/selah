using System.IO;
using Selah.Models;

namespace Selah.Services;

/// <summary>
/// Owns the session clock independently of page visibility. Timer callbacks run
/// on a worker thread; subscribers must marshal UI updates to the WPF Dispatcher.
/// </summary>
public sealed class FocusSessionService : IDisposable
{
    private readonly object _sync = new();
    private readonly FocusSessionRepository _repository;
    private System.Threading.Timer? _timer;
    private FocusMethod? _method;
    private FocusSessionStatus _status = FocusSessionStatus.Idle;
    private FocusPhase _phase = FocusPhase.Focus;
    private DateTimeOffset _phaseStartedAt;
    private DateTimeOffset _phaseEndsAt;
    private TimeSpan _remainingWhenPaused;
    private TimeSpan _completedFocusTime;
    private int _completedCycles;
    private DateTimeOffset _sessionStartedAt;
    private Guid? _taskId;
    private string? _taskTitle;
    private bool _disposed;

    public event Action<FocusSessionSnapshot>? StateChanged;
    public event Action<string>? NotificationRequested;

    public FocusSessionService(FocusSessionRepository repository)
    {
        _repository = repository;
    }

    public FocusSessionSnapshot Snapshot
    {
        get { lock (_sync) return CreateSnapshot(DateTimeOffset.UtcNow); }
    }

    public void Start(FocusMethod method, Guid? taskId = null, string? taskTitle = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        Validate(method);

        FocusSessionSnapshot snapshot;
        lock (_sync)
        {
            ThrowIfDisposed();
            _timer?.Dispose();
            _method = method.Copy();
            _status = FocusSessionStatus.Running;
            _phase = FocusPhase.Focus;
            _completedFocusTime = TimeSpan.Zero;
            _completedCycles = 0;
            _taskId = taskId;
            _taskTitle = taskTitle;
            _sessionStartedAt = DateTimeOffset.UtcNow;
            BeginPhaseLocked(FocusPhase.Focus, _sessionStartedAt);
            _timer = new System.Threading.Timer(Tick, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250));
            snapshot = CreateSnapshot(DateTimeOffset.UtcNow);
        }

        StateChanged?.Invoke(snapshot);
        NotificationRequested?.Invoke($"Focus started · {_method!.Name}");
    }

    public void Pause()
    {
        FocusSessionSnapshot snapshot;
        lock (_sync)
        {
            if (_status != FocusSessionStatus.Running) return;
            var now = DateTimeOffset.UtcNow;
            if (_phase == FocusPhase.Focus)
                _completedFocusTime += Min(now - _phaseStartedAt, _phaseEndsAt - _phaseStartedAt);
            _remainingWhenPaused = MaxZero(_phaseEndsAt - now);
            _status = FocusSessionStatus.Paused;
            _timer?.Dispose();
            _timer = null;
            snapshot = CreateSnapshot(now);
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Resume()
    {
        FocusSessionSnapshot snapshot;
        lock (_sync)
        {
            if (_status != FocusSessionStatus.Paused) return;
            var now = DateTimeOffset.UtcNow;
            _phaseStartedAt = now;
            _phaseEndsAt = now + _remainingWhenPaused;
            _status = FocusSessionStatus.Running;
            _timer = new Timer(Tick, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250));
            snapshot = CreateSnapshot(now);
        }
        StateChanged?.Invoke(snapshot);
        NotificationRequested?.Invoke(_phase == FocusPhase.Focus ? "Focus resumed" : "Break resumed");
    }

    public void Skip()
    {
        string message;
        FocusSessionSnapshot snapshot;
        FocusSessionRecord? record = null;
        lock (_sync)
        {
            if (_status is not (FocusSessionStatus.Running or FocusSessionStatus.Paused) || _method is null)
                return;

            if (_status == FocusSessionStatus.Running && _phase == FocusPhase.Focus)
                _completedFocusTime += Min(DateTimeOffset.UtcNow - _phaseStartedAt, _phaseEndsAt - _phaseStartedAt);

            message = AdvancePhaseLocked(DateTimeOffset.UtcNow);
            if (_status == FocusSessionStatus.Completed)
            {
                record = CreateRecord(DateTimeOffset.UtcNow);
                _timer?.Dispose();
                _timer = null;
            }
            else if (_status == FocusSessionStatus.Paused)
            {
                _timer?.Dispose();
                _timer = null;
            }
            snapshot = CreateSnapshot(DateTimeOffset.UtcNow);
        }
        if (record is not null) PersistRecord(record);
        StateChanged?.Invoke(snapshot);
        NotificationRequested?.Invoke(message);
    }

    public void End()
    {
        FocusSessionSnapshot snapshot;
        FocusSessionRecord? record;
        lock (_sync)
        {
            if (_status is FocusSessionStatus.Idle or FocusSessionStatus.Completed or FocusSessionStatus.Interrupted)
                return;

            var now = DateTimeOffset.UtcNow;
            if (_status == FocusSessionStatus.Running && _phase == FocusPhase.Focus)
                _completedFocusTime += Min(now - _phaseStartedAt, _phaseEndsAt - _phaseStartedAt);

            _status = FocusSessionStatus.Interrupted;
            _timer?.Dispose();
            _timer = null;
            record = CreateRecord(now);
            snapshot = CreateSnapshot(now);
        }
        if (record is not null) PersistRecord(record);
        StateChanged?.Invoke(snapshot);
        NotificationRequested?.Invoke("Focus session ended");
    }

    private void Tick(object? state)
    {
        FocusSessionSnapshot snapshot;
        string? notification = null;
        FocusSessionRecord? record = null;

        lock (_sync)
        {
            if (_status != FocusSessionStatus.Running || _method is null)
                return;

            var now = DateTimeOffset.UtcNow;
            if (now >= _phaseEndsAt)
            {
                if (_phase == FocusPhase.Focus)
                    _completedFocusTime += _phaseEndsAt - _phaseStartedAt;

                notification = AdvancePhaseLocked(now);
                if (_status == FocusSessionStatus.Completed)
                {
                    record = CreateRecord(now);
                    _timer?.Dispose();
                    _timer = null;
                }
                else if (_status == FocusSessionStatus.Paused)
                {
                    _timer?.Dispose();
                    _timer = null;
                }
            }
            snapshot = CreateSnapshot(now);
        }

        if (record is not null) PersistRecord(record);
        StateChanged?.Invoke(snapshot);
        if (notification is not null) NotificationRequested?.Invoke(notification);
    }

    private string AdvancePhaseLocked(DateTimeOffset now)
    {
        if (_method is null) return "Focus session ended";

        if (_phase == FocusPhase.Focus)
        {
            _completedCycles++;
            if (_completedCycles >= _method.TargetCycles)
            {
                _status = FocusSessionStatus.Completed;
                return "Focus session completed";
            }

            var isLongBreak = _completedCycles % _method.LongBreakInterval == 0;
            var next = isLongBreak ? FocusPhase.LongBreak : FocusPhase.ShortBreak;
            BeginPhaseLocked(next, now);
            if (!_method.AutoStartNextPhase)
            {
                _status = FocusSessionStatus.Paused;
                _remainingWhenPaused = TimeSpan.FromMinutes(next == FocusPhase.LongBreak
                    ? _method.LongBreakMinutes : _method.ShortBreakMinutes);
            }
            return next == FocusPhase.LongBreak ? "Long break started" : "Short break started";
        }

        BeginPhaseLocked(FocusPhase.Focus, now);
        if (!_method.AutoStartNextPhase)
        {
            _status = FocusSessionStatus.Paused;
            _remainingWhenPaused = TimeSpan.FromMinutes(_method.FocusMinutes);
        }
        return "Break completed · Focus is ready";
    }

    private void BeginPhaseLocked(FocusPhase phase, DateTimeOffset now)
    {
        if (_method is null) return;
        _phase = phase;
        _phaseStartedAt = now;
        var minutes = phase switch
        {
            FocusPhase.Focus => _method.FocusMinutes,
            FocusPhase.ShortBreak => _method.ShortBreakMinutes,
            FocusPhase.LongBreak => _method.LongBreakMinutes,
            _ => _method.FocusMinutes
        };
        _remainingWhenPaused = TimeSpan.FromMinutes(minutes);
        _phaseEndsAt = now + _remainingWhenPaused;
    }

    private FocusSessionSnapshot CreateSnapshot(DateTimeOffset now)
    {
        var remaining = _status == FocusSessionStatus.Paused
            ? _remainingWhenPaused
            : _status == FocusSessionStatus.Running ? MaxZero(_phaseEndsAt - now) : TimeSpan.Zero;

        var focusTime = _completedFocusTime;
        if (_status == FocusSessionStatus.Running && _phase == FocusPhase.Focus)
            focusTime += Min(now - _phaseStartedAt, _phaseEndsAt - _phaseStartedAt);

        return new FocusSessionSnapshot(
            _status, _phase, remaining, focusTime, _completedCycles,
            _method?.TargetCycles ?? 0, _method?.Name ?? "Pomodoro", _taskTitle);
    }

    private FocusSessionRecord? CreateRecord(DateTimeOffset endedAt)
    {
        if (_method is null) return null;
        return new FocusSessionRecord
        {
            MethodName = _method.Name,
            TaskId = _taskId,
            TaskTitle = _taskTitle,
            StartedAt = _sessionStartedAt,
            EndedAt = endedAt,
            CompletedCycles = _completedCycles,
            TargetCycles = _method.TargetCycles,
            ConfiguredFocusMinutes = _method.FocusMinutes,
            ActualFocusMinutes = _completedFocusTime.TotalMinutes,
            Status = _status
        };
    }

    private void PersistRecord(FocusSessionRecord record)
    {
        try
        {
            _repository.SaveSession(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NotificationRequested?.Invoke("Session finished, but its history could not be saved");
        }
    }

    private static void Validate(FocusMethod method)
    {
        if (method.FocusMinutes is < 1 or > 240 ||
            method.ShortBreakMinutes is < 1 or > 90 ||
            method.LongBreakMinutes is < 1 or > 120 ||
            method.LongBreakInterval is < 1 or > 12 ||
            method.TargetCycles is < 1 or > 24)
            throw new ArgumentOutOfRangeException(nameof(method), "Focus method values are outside the supported range.");
    }

    private static TimeSpan MaxZero(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;
    private static TimeSpan Min(TimeSpan first, TimeSpan second) => first < second ? MaxZero(first) : MaxZero(second);
    private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(FocusSessionService)); }

    public void Dispose()
    {
        FocusSessionRecord? record = null;
        lock (_sync)
        {
            if (_disposed) return;

            var now = DateTimeOffset.UtcNow;
            if (_status is FocusSessionStatus.Running or FocusSessionStatus.Paused)
            {
                if (_status == FocusSessionStatus.Running && _phase == FocusPhase.Focus)
                    _completedFocusTime += Min(now - _phaseStartedAt, _phaseEndsAt - _phaseStartedAt);

                _status = FocusSessionStatus.Interrupted;
                record = CreateRecord(now);
            }

            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }

        if (record is not null)
        {
            try { _repository.SaveSession(record); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}