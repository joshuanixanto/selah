namespace Selah.Models;

public enum FocusMethodKind
{
    Pomodoro,
    FiftyTwoSeventeen,
    DeepWork,
    FiftyTen,
    Custom
}

public enum FocusPhase
{
    Focus,
    ShortBreak,
    LongBreak
}

public enum FocusSessionStatus
{
    Idle,
    Running,
    Paused,
    Completed,
    Interrupted
}

public sealed class FocusMethod
{
    public string Name { get; set; } = "Pomodoro";
    public FocusMethodKind Kind { get; set; } = FocusMethodKind.Pomodoro;
    public int FocusMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    public int LongBreakInterval { get; set; } = 4;
    public int TargetCycles { get; set; } = 4;
    public bool AutoStartNextPhase { get; set; } = true;

    public FocusMethod Copy() => new()
    {
        Name = Name,
        Kind = Kind,
        FocusMinutes = FocusMinutes,
        ShortBreakMinutes = ShortBreakMinutes,
        LongBreakMinutes = LongBreakMinutes,
        LongBreakInterval = LongBreakInterval,
        TargetCycles = TargetCycles,
        AutoStartNextPhase = AutoStartNextPhase
    };

    public static IReadOnlyList<FocusMethod> Presets { get; } =
    [
        new() { Name = "Pomodoro", Kind = FocusMethodKind.Pomodoro, FocusMinutes = 25, ShortBreakMinutes = 5, LongBreakMinutes = 15, LongBreakInterval = 4, TargetCycles = 4 },
        new() { Name = "52 / 17", Kind = FocusMethodKind.FiftyTwoSeventeen, FocusMinutes = 52, ShortBreakMinutes = 17, LongBreakMinutes = 17, LongBreakInterval = 4, TargetCycles = 4 },
        new() { Name = "Deep Work", Kind = FocusMethodKind.DeepWork, FocusMinutes = 90, ShortBreakMinutes = 20, LongBreakMinutes = 30, LongBreakInterval = 2, TargetCycles = 2 },
        new() { Name = "50 / 10", Kind = FocusMethodKind.FiftyTen, FocusMinutes = 50, ShortBreakMinutes = 10, LongBreakMinutes = 20, LongBreakInterval = 4, TargetCycles = 4 }
    ];
}

public sealed record FocusSessionSnapshot(
    FocusSessionStatus Status,
    FocusPhase Phase,
    TimeSpan Remaining,
    TimeSpan TotalFocusTime,
    int CompletedCycles,
    int TargetCycles,
    string MethodName,
    string? TaskTitle);

public sealed class FocusSessionRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string MethodName { get; set; } = string.Empty;
    public Guid? TaskId { get; set; }
    public string? TaskTitle { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public int CompletedCycles { get; set; }
    public int TargetCycles { get; set; }
    public int ConfiguredFocusMinutes { get; set; }
    public double ActualFocusMinutes { get; set; }
    public FocusSessionStatus Status { get; set; }
}