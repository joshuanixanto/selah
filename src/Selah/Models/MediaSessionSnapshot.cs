namespace Selah.Models;

public sealed record MediaSessionSnapshot(
    string Title,
    string Artist,
    string AppName,
    bool IsPlaying,
    byte[]? ArtworkBytes,
    TimeSpan Position,
    TimeSpan Duration,
    TimeSpan StartTime,
    TimeSpan MinSeekTime,
    TimeSpan MaxSeekTime,
    DateTimeOffset PositionTimestamp,
    bool CanPlayPause,
    bool CanSkipPrevious,
    bool CanSkipNext,
    bool CanSeek);