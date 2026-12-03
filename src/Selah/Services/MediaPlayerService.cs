using System.IO;
using Selah.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Selah.Services;

public sealed class MediaPlayerService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private bool _disposed;

    public async Task InitializeAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
    }

    public async Task<MediaSessionSnapshot?> GetCurrentMediaAsync()
    {
        await InitializeAsync();

        var sessions = _manager?.GetSessions();
        var current = _manager?.GetCurrentSession();
        var session = current is not null &&
                      current.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
            ? current
            : sessions?.FirstOrDefault(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
              ?? current
              ?? sessions?.FirstOrDefault();

        if (session is null)
        {
            _activeSession = null;
            return null;
        }

        _activeSession = session;
        var properties = await session.TryGetMediaPropertiesAsync();
        var playback = session.GetPlaybackInfo();
        var controls = playback?.Controls;
        var timeline = session.GetTimelineProperties();
        var duration = timeline.EndTime > timeline.StartTime
            ? timeline.EndTime - timeline.StartTime
            : TimeSpan.Zero;
        var position = timeline.Position > timeline.StartTime
            ? timeline.Position - timeline.StartTime
            : TimeSpan.Zero;

        if (duration > TimeSpan.Zero && position > duration)
            position = duration;

        var isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        return new MediaSessionSnapshot(
            string.IsNullOrWhiteSpace(properties?.Title) ? "Unknown track" : properties.Title,
            string.IsNullOrWhiteSpace(properties?.Artist) ? "Unknown artist" : properties.Artist,
            FriendlyAppName(session.SourceAppUserModelId),
            isPlaying,
            await ReadArtworkAsync(properties?.Thumbnail),
            position,
            duration,
            timeline.StartTime,
            timeline.MinSeekTime,
            timeline.MaxSeekTime,
            timeline.LastUpdatedTime == default ? DateTimeOffset.UtcNow : timeline.LastUpdatedTime,
            controls?.IsPlayEnabled == true || controls?.IsPauseEnabled == true,
            controls?.IsPreviousEnabled == true,
            controls?.IsNextEnabled == true,
            controls?.IsPlaybackPositionEnabled == true);
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = GetSession();
        if (session is not null)
            await session.TryTogglePlayPauseAsync();
    }

    public async Task SkipPreviousAsync()
    {
        var session = GetSession();
        if (session is not null)
            await session.TrySkipPreviousAsync();
    }

    public async Task SkipNextAsync()
    {
        var session = GetSession();
        if (session is not null)
            await session.TrySkipNextAsync();
    }

    public async Task<bool> SeekAsync(TimeSpan positionFromStart)
    {
        var session = GetSession();
        if (session is null)
            return false;

        var timeline = session.GetTimelineProperties();
        var min = timeline.MinSeekTime;
        var max = timeline.MaxSeekTime < min ? timeline.EndTime : timeline.MaxSeekTime;
        var absoluteTarget = timeline.StartTime + positionFromStart;
        absoluteTarget = TimeSpan.FromTicks(Math.Clamp(absoluteTarget.Ticks, min.Ticks, max.Ticks));

        return await session.TryChangePlaybackPositionAsync(absoluteTarget.Ticks);
    }

    private GlobalSystemMediaTransportControlsSession? GetSession()
    {
        if (_activeSession is not null)
            return _activeSession;

        _activeSession = _manager?.GetCurrentSession();
        return _activeSession;
    }

    private static string FriendlyAppName(string appId)
    {
        var id = appId.ToLowerInvariant();
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("msedge")) return "Microsoft Edge";
        if (id.Contains("chrome")) return "Google Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("vlc")) return "VLC";
        if (id.Contains("music")) return "Music";
        if (string.IsNullOrWhiteSpace(appId)) return "Windows media";
        return Path.GetFileNameWithoutExtension(appId.Split('!').Last());
    }

    private static async Task<byte[]?> ReadArtworkAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null)
            return null;

        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 10 * 1024 * 1024)
                return null;

            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[(int)stream.Size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}