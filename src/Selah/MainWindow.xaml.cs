using System.Windows.Controls;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Selah.Models;
using Selah.Services;

namespace Selah;

public partial class MainWindow : Window
{
    private const double IdleWidth = 112;
    private const double IdleHeight = 7;
    private const double PeekWidth = 326;
    private const double PeekHeight = 68;
    private const double ExpandedWidth = 520;
    private const double ExpandedHeight = 282;

    private readonly MediaPlayerService _mediaPlayer = new();
    private readonly LyricsService _lyricsService = new();
    private readonly SolidColorBrush _islandBackgroundBrush = new(Color.FromRgb(8, 9, 7));
    private readonly ScaleTransform _playerNavScale = new(1, 1);
    private readonly ScaleTransform _tasksNavScale = new(1, 1);
    private readonly ScaleTransform _bibleNavScale = new(1, 1);
    private readonly ScaleTransform _focusNavScale = new(1, 1);
    private LyricsDocument? _currentLyrics;
    private int _lastRenderedLyricIndex = int.MinValue;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(1000d / 60d) };
    private MediaSessionSnapshot? _snapshot;
    private bool _isExpanded;
    private bool _isClosing;
    private int _transitionVersion;
    private bool _isRefreshing;
    private bool _isSeeking;
    private bool _seekCommitQueued;
    private bool _seekBarDragging;
    private double _seekPreviewSeconds;
    private bool _hasMedia;
    private string? _artworkFingerprint;
    private TimeSpan? _pendingSeekPosition;
    private DateTimeOffset _pendingSeekExpiresAt;

    public MainWindow()
    {
        InitializeComponent();
        IslandSurface.Background = _islandBackgroundBrush;
        PlayerPageButton.RenderTransform = _playerNavScale;
        TasksPageButton.RenderTransform = _tasksNavScale;
        BiblePageButton.RenderTransform = _bibleNavScale;
        FocusPageButton.RenderTransform = _focusNavScale;
        UpdatePageNavigation();
        _refreshTimer.Tick += async (_, _) => await RefreshMediaAsync();
        _progressTimer.Tick += (_, _) => UpdateProgress();

    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionWindow(IdleWidth, IdleHeight);
        StartWaveformAnimations();
        _refreshTimer.Start();
        _progressTimer.Start();
        await RefreshMediaAsync();
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isExpanded)
            return;

        if (!_isClosing && HoverPeekContent.Visibility == Visibility.Visible)
            return;

        // A pointer re-entry cancels the pending close and reverses from the
        // current animated size instead of allowing two transitions to compete.
        _transitionVersion++;
        _isClosing = false;
        NotchContent.Visibility = Visibility.Collapsed;
        ExpandedContent.BeginAnimation(OpacityProperty, null);
        ExpandedContent.Opacity = 1;
        ExpandedContent.Visibility = Visibility.Collapsed;
        HoverPeekContent.Visibility = Visibility.Visible;
        HoverPeekContent.BeginAnimation(OpacityProperty, null);
        HoverPeekContent.Opacity = 1;
        AnimateWindowTo(PeekWidth, PeekHeight, 190);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        CloseToIdle();
    }

    private void CloseToIdle()
    {
        if (_isClosing)
            return;

        _isClosing = true;
        var wasExpanded = _isExpanded;
        _isExpanded = false;
        var transition = ++_transitionVersion;

        // Closing reverses the opening path. If the full player is open,
        // return to the same compact hover state first, then return to idle.
        var visibleContent = wasExpanded ? ExpandedContent : HoverPeekContent;
        var fadeOut = new DoubleAnimation(visibleContent.Opacity, 0,
            TimeSpan.FromMilliseconds(85))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.Stop
        };

        fadeOut.Completed += (_, _) =>
        {
            if (transition != _transitionVersion || !_isClosing)
                return;

            visibleContent.Opacity = 1;
            visibleContent.Visibility = Visibility.Collapsed;

            if (wasExpanded)
            {
                // Restore the hover/peek UI as the intermediate closing state.
                HoverPeekContent.BeginAnimation(OpacityProperty, null);
                HoverPeekContent.Opacity = 1;
                HoverPeekContent.Visibility = Visibility.Visible;

                // Reverse expanded -> peek: rise to peek height, then narrow.
                AnimateWindowTo(PeekWidth, PeekHeight, 220, () =>
                {
                    if (transition != _transitionVersion || !_isClosing)
                        return;

                    // Reverse hover -> idle: rise to notch height, then narrow.
                    AnimateWindowTo(IdleWidth, IdleHeight, 220, () =>
                    {
                        if (transition != _transitionVersion || !_isClosing)
                            return;

                        FinishClose();
                    }, heightFirst: true);
                }, heightFirst: true);
            }
            else
            {
                // Hover -> idle is the direct reverse of the hover opening sequence.
                AnimateWindowTo(IdleWidth, IdleHeight, 220, () =>
                {
                    if (transition != _transitionVersion || !_isClosing)
                        return;

                    FinishClose();
                }, heightFirst: true);
            }
        };

        visibleContent.BeginAnimation(OpacityProperty, fadeOut);

        void FinishClose()
        {
            ExpandedContent.Visibility = Visibility.Collapsed;
            HoverPeekContent.Visibility = Visibility.Collapsed;
            ExpandedContent.Opacity = 1;
            HoverPeekContent.Opacity = 1;
            NotchContent.Visibility = Visibility.Visible;
            ResetToPlayerPage();
            _isClosing = false;
        }
    }


    private Point? _pageSwipeStart;
    private int _activePageIndex;
    private bool _isPageTransitioning;

    private void ExpandedContent_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isExpanded)
            return;

        _pageSwipeStart = e.GetPosition(ExpandedContent);
    }

    private void ExpandedContent_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isExpanded || _pageSwipeStart is not { } start)
            return;

        _pageSwipeStart = null;
        var end = e.GetPosition(ExpandedContent);
        var deltaX = end.X - start.X;
        var deltaY = end.Y - start.Y;

        // Require a deliberate horizontal gesture so ordinary clicks on media
        // controls and task rows do not accidentally change pages.
        if (Math.Abs(deltaX) < 72 || Math.Abs(deltaX) < Math.Abs(deltaY) * 1.25)
            return;

        if (deltaX < 0 && _activePageIndex < 3)
            ShowPage(_activePageIndex + 1);
        else if (deltaX > 0 && _activePageIndex > 0)
            ShowPage(_activePageIndex - 1);
    }

    private void TasksPageButton_Click(object sender, RoutedEventArgs e) => ShowPage(1);

    private void PlayerPageButton_Click(object sender, RoutedEventArgs e) => ShowPage(0);

    private void BiblePageButton_Click(object sender, RoutedEventArgs e) => ShowPage(2);

    private void FocusPageButton_Click(object sender, RoutedEventArgs e) => ShowPage(3);

    private void ShowPage(int targetPageIndex)
    {
        if (_activePageIndex == targetPageIndex || _isPageTransitioning ||
            targetPageIndex is < 0 or > 3)
            return;

        var outgoing = GetPage(_activePageIndex);
        var incoming = GetPage(targetPageIndex);
        var direction = targetPageIndex > _activePageIndex ? 1 : -1;

        _activePageIndex = targetPageIndex;
        UpdatePageNavigation();
        AnimatePageTransition(outgoing, incoming, direction);
    }

    private FrameworkElement GetPage(int pageIndex) => pageIndex switch
    {
        0 => PlayerPageContent,
        1 => TaskPageContent,
        2 => BiblePageContent,
        3 => FocusPageContent,
        _ => PlayerPageContent
    };

    private void ResetToPlayerPage()
    {
        _activePageIndex = 0;
        _isPageTransitioning = false;
        foreach (var page in new FrameworkElement[] { PlayerPageContent, TaskPageContent, BiblePageContent, FocusPageContent })
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Visibility = ReferenceEquals(page, PlayerPageContent)
                ? Visibility.Visible
                : Visibility.Collapsed;
            page.RenderTransform = Transform.Identity;
            page.Opacity = 1;
        }
        UpdatePageNavigation();
    }

    private void UpdatePageNavigation()
    {
        var activeBackground = (Brush)new BrushConverter().ConvertFromString("#302F25")!;
        var inactiveBackground = Brushes.Transparent;
        var activeForeground = (Brush)new BrushConverter().ConvertFromString("#F1EEE5")!;
        var inactiveForeground = (Brush)new BrushConverter().ConvertFromString("#969486")!;

        var buttons = new[]
        {
            (Button: PlayerPageButton, Scale: _playerNavScale, Index: 0),
            (Button: TasksPageButton, Scale: _tasksNavScale, Index: 1),
            (Button: BiblePageButton, Scale: _bibleNavScale, Index: 2),
            (Button: FocusPageButton, Scale: _focusNavScale, Index: 3)
        };

        foreach (var item in buttons)
        {
            var selected = _activePageIndex == item.Index;
            item.Button.Background = selected ? activeBackground : inactiveBackground;
            item.Button.Foreground = selected ? activeForeground : inactiveForeground;
            AnimateNavigationScale(item.Scale, selected ? 1.22 : 1.0);
        }
    }

    private static void AnimateNavigationScale(ScaleTransform transform, double targetScale)
    {
        var animation = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private void AnimatePageTransition(FrameworkElement outgoing, FrameworkElement incoming, double slideDirection)
    {
        _isPageTransitioning = true;

        var outgoingTransform = new TranslateTransform();
        var incomingTransform = new TranslateTransform();
        outgoing.RenderTransform = outgoingTransform;
        incoming.RenderTransform = incomingTransform;
        incoming.Opacity = 1;
        incoming.Visibility = Visibility.Visible;

        var duration = TimeSpan.FromMilliseconds(190);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var outgoingSlide = new DoubleAnimation(0, -slideDirection * 34, duration)
        {
            EasingFunction = easing
        };
        var incomingSlide = new DoubleAnimation(slideDirection * 34, 0, duration)
        {
            EasingFunction = easing
        };
        var incomingFade = new DoubleAnimation(0.72, 1, duration)
        {
            EasingFunction = easing
        };
        var outgoingFade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(145))
        {
            EasingFunction = easing
        };

        outgoingSlide.Completed += (_, _) =>
        {
            outgoing.Visibility = Visibility.Collapsed;
            outgoing.RenderTransform = Transform.Identity;
            incoming.RenderTransform = Transform.Identity;
            outgoing.BeginAnimation(OpacityProperty, null);
            incoming.BeginAnimation(OpacityProperty, null);
            outgoing.Opacity = 1;
            incoming.Opacity = 1;
            _isPageTransitioning = false;
        };

        outgoingTransform.BeginAnimation(TranslateTransform.XProperty, outgoingSlide);
        incomingTransform.BeginAnimation(TranslateTransform.XProperty, incomingSlide);
        incoming.BeginAnimation(OpacityProperty, incomingFade);
        outgoing.BeginAnimation(OpacityProperty, outgoingFade);
    }

    private void IslandSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isExpanded)
            return;

        _transitionVersion++;
        _isClosing = false;
        _isExpanded = true;
        HoverPeekContent.Visibility = Visibility.Collapsed;
        ExpandedContent.Visibility = Visibility.Visible;
        AnimateWindowTo(ExpandedWidth, ExpandedHeight, 210);
        e.Handled = true;
    }

    private void AnimateWindowTo(double width, double height, int durationMs, Action? completed = null, bool heightFirst = false)
    {
        // Opening: widen first, then change height.
        // Closing: change height first, then narrow.
        var startWidth = ActualWidth;
        var startHeight = ActualHeight;
        var startLeft = Left;

        // Preserve the current rendered size when cancelling an in-flight transition.
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        BeginAnimation(LeftProperty, null);
        Width = startWidth;
        Height = startHeight;
        Left = startLeft;
        Top = 0;

        var duration = TimeSpan.FromMilliseconds(durationMs);
        var targetLeft = (SystemParameters.PrimaryScreenWidth - width) / 2;

        void AnimateWidth(Action? next)
        {
            var widthAnimation = new DoubleAnimation(ActualWidth, width, duration)
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            var leftAnimation = new DoubleAnimation(Left, targetLeft, duration)
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };

            widthAnimation.Completed += (_, _) =>
            {
                Width = width;
                next?.Invoke();
            };
            leftAnimation.Completed += (_, _) => Left = targetLeft;
            BeginAnimation(WidthProperty, widthAnimation);
            BeginAnimation(LeftProperty, leftAnimation);
        }

        void AnimateHeight(Action? next)
        {
            var heightAnimation = new DoubleAnimation(ActualHeight, height, duration)
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            heightAnimation.Completed += (_, _) =>
            {
                Height = height;
                next?.Invoke();
            };
            BeginAnimation(HeightProperty, heightAnimation);
        }

        if (heightFirst)
            AnimateHeight(() => AnimateWidth(completed));
        else
            AnimateWidth(() => AnimateHeight(completed));
    }

    private void PositionWindow(double width, double height)
    {
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        Width = width;
        Height = height;
        Left = (SystemParameters.PrimaryScreenWidth - width) / 2;
        Top = 0;
    }

    private void StartWaveformAnimations()
    {
        AnimateWave(Wave1, 5, 15, 330, 0);
        AnimateWave(Wave2, 7, 20, 410, 70);
        AnimateWave(Wave3, 8, 22, 360, 130);
        AnimateWave(Wave4, 6, 17, 440, 40);
        AnimateWave(Wave5, 4, 13, 310, 100);
    }

    private static void AnimateWave(System.Windows.Shapes.Rectangle bar, double from, double to, int duration, int delay)
    {
        // Keep layout dimensions fixed; animate only the render transform.
        // Animating Height forces repeated layout passes and can make the island
        // feel uneven when the UI thread is busy.
        bar.Height = to;
        bar.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, from / to);
        bar.RenderTransform = scale;

        var animation = new DoubleAnimation(from / to, 1, TimeSpan.FromMilliseconds(duration))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private async Task RefreshMediaAsync()
    {
        if (_isRefreshing || _isSeeking) return;
        _isRefreshing = true;
        try
        {
            var snapshot = await _mediaPlayer.GetCurrentMediaAsync();
            if (snapshot is not null && _pendingSeekPosition is { } pending)
            {
                var providerPosition = snapshot.Position;
                if (Math.Abs((providerPosition - pending).TotalSeconds) <= 2.0)
                {
                    _pendingSeekPosition = null;
                }
                else if (DateTimeOffset.UtcNow < _pendingSeekExpiresAt)
                {
                    // Some media providers acknowledge a seek before publishing
                    // the updated timeline. Keep the requested position visible
                    // briefly instead of snapping the slider back to stale data.
                    snapshot = snapshot with
                    {
                        Position = pending,
                        PositionTimestamp = DateTimeOffset.UtcNow
                    };
                }
                else
                {
                    _pendingSeekPosition = null;
                }
            }
            else if (snapshot is null)
            {
                _pendingSeekPosition = null;
            }

            _snapshot = snapshot;
            _hasMedia = snapshot is not null;

            if (snapshot is null)
            {
                MiniTitle.Text = "Nothing playing";
                MiniArtist.Text = "Start music on your device";
                TrackTitle.Text = "Nothing playing";
                TrackArtist.Text = "Play music in a supported app";
                SourceAppText.Text = "WINDOWS MEDIA SESSION";
                
                LyricsStatusText.Text = "No track selected";
                _currentLyrics = null;
                SetArtwork(null);
                SeekBarSurface.IsEnabled = false;
                SeekBarSurface.Opacity = 0.45;
                _seekPreviewSeconds = 0;
                UpdateSeekBarVisual(0);
                DurationText.Text = "0:00";
                PositionText.Text = "0:00";
                PlayPauseButton.Content = "\uE768";
                Waveform.Visibility = Visibility.Collapsed;
                return;
            }

            MiniTitle.Text = snapshot.Title;
            MiniArtist.Text = snapshot.Artist;
            TrackTitle.Text = snapshot.Title;
            TrackArtist.Text = snapshot.Artist;
            SourceAppText.Text = snapshot.AppName.ToUpperInvariant();
            _currentLyrics = await _lyricsService.GetLyricsAsync(snapshot.Title, snapshot.Artist, snapshot.Duration);
            _lastRenderedLyricIndex = int.MinValue;
            RenderLyrics(0);
            PlayPauseButton.Content = snapshot.IsPlaying ? "\uE769" : "\uE768";
            var canSeek = snapshot.CanSeek && snapshot.Duration > TimeSpan.Zero;
            SeekBarSurface.IsEnabled = canSeek;
            SeekBarSurface.Opacity = canSeek ? 1 : 0.45;
            DurationText.Text = FormatTime(snapshot.Duration);
            Waveform.Visibility = snapshot.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
            SetArtwork(snapshot.ArtworkBytes);
            UpdateProgress();
        }
        catch (Exception ex)
        {
            LyricsStatusText.Text = "Unable to load media information";
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void UpdateProgress()
    {
        if (_snapshot is null || _snapshot.Duration <= TimeSpan.Zero) return;

        var elapsed = _snapshot.IsPlaying
            ? Math.Max(0, (DateTimeOffset.UtcNow - _snapshot.PositionTimestamp).TotalSeconds)
            : 0;
        var position = Math.Clamp(_snapshot.Position.TotalSeconds + elapsed, 0, _snapshot.Duration.TotalSeconds);

        if (!_isSeeking && !_seekBarDragging)
        {
            _seekPreviewSeconds = position;
            UpdateSeekBarVisual(position);
            PositionText.Text = FormatTime(TimeSpan.FromSeconds(position));
        }
        RenderLyrics(position);
    }

    private void RenderLyrics(double positionSeconds)
    {
        if (_currentLyrics is null)
        {
            if (_lastRenderedLyricIndex == -1) return;
            LyricsStatusText.Text = "Lyrics not found for this track";
            _lastRenderedLyricIndex = -1;
            return;
        }

        if (!_currentLyrics.IsSynced)
        {
            if (_lastRenderedLyricIndex == -2) return;
            LyricsStatusText.Text = _currentLyrics.PlainText ?? "Lyrics unavailable";
            _lastRenderedLyricIndex = -2;
            return;
        }

        var lines = _currentLyrics.Lines;
        if (lines.Count == 0)
        {
            LyricsStatusText.Text = "Lyrics unavailable";
            _lastRenderedLyricIndex = -1;
            return;
        }

        var activeIndex = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Timestamp.TotalSeconds <= positionSeconds) activeIndex = i;
            else break;
        }

        if (activeIndex == _lastRenderedLyricIndex) return;
        _lastRenderedLyricIndex = activeIndex;
        LyricsStatusText.Inlines.Clear();

        var first = Math.Max(0, activeIndex - 1);
        var last = Math.Min(lines.Count - 1, Math.Max(activeIndex + 4, 4));
        for (var i = first; i <= last; i++)
        {
            var lineText = string.IsNullOrWhiteSpace(lines[i].Text) ? "♪" : lines[i].Text;
            LyricsStatusText.Inlines.Add(new System.Windows.Documents.Run(lineText + Environment.NewLine)
            {
                Foreground = i == activeIndex
                    ? (Brush)FindResource("PrimaryTextBrush")
                    : (Brush)FindResource("MutedTextBrush"),
                FontWeight = i == activeIndex ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
    }

    private void SeekBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!SeekBarSurface.IsEnabled || _snapshot is null)
            return;

        _seekBarDragging = true;
        _isSeeking = true;
        SeekBarSurface.CaptureMouse();
        UpdateSeekFromPointer(e.GetPosition(SeekBarSurface).X);
        e.Handled = true;
    }

    private void SeekBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_seekBarDragging || !SeekBarSurface.IsMouseCaptured)
            return;

        UpdateSeekFromPointer(e.GetPosition(SeekBarSurface).X);
        e.Handled = true;
    }

    private void SeekBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_seekBarDragging)
            return;

        UpdateSeekFromPointer(e.GetPosition(SeekBarSurface).X);
        _seekBarDragging = false;
        SeekBarSurface.ReleaseMouseCapture();
        QueueSeekCommit();
        e.Handled = true;
    }

    private void SeekBar_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_seekBarDragging)
            return;

        _seekBarDragging = false;
        QueueSeekCommit();
    }

    private void SeekBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateSeekBarVisual(_seekPreviewSeconds);
    }

    private void UpdateSeekFromPointer(double pointerX)
    {
        if (_snapshot is null || _snapshot.Duration <= TimeSpan.Zero)
            return;

        const double horizontalInset = 6;
        var trackWidth = Math.Max(1, SeekBarSurface.ActualWidth - horizontalInset * 2);
        var ratio = Math.Clamp((pointerX - horizontalInset) / trackWidth, 0, 1);
        _seekPreviewSeconds = ratio * _snapshot.Duration.TotalSeconds;
        UpdateSeekBarVisual(_seekPreviewSeconds);
        PositionText.Text = FormatTime(TimeSpan.FromSeconds(_seekPreviewSeconds));
    }

    private void UpdateSeekBarVisual(double positionSeconds)
    {
        if (!IsInitialized)
            return;

        var duration = _snapshot?.Duration.TotalSeconds ?? 0;
        var ratio = duration > 0
            ? Math.Clamp(positionSeconds / duration, 0, 1)
            : 0;

        const double horizontalInset = 6;
        var trackWidth = Math.Max(0, SeekBarSurface.ActualWidth - horizontalInset * 2);
        var thumbCenter = horizontalInset + trackWidth * ratio;

        SeekTrack.Width = trackWidth;
        SeekProgress.Width = trackWidth * ratio;
        Canvas.SetLeft(SeekThumb, thumbCenter - SeekThumb.Width / 2);
        Canvas.SetTop(SeekThumb, (SeekBarSurface.ActualHeight - SeekThumb.Height) / 2);
    }

    private void SeekSlider_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        // Keyboard seeking is intentionally omitted while the custom pointer
        // control replaces WPF Slider. A keyboard-accessible command can be
        // added separately without reintroducing Slider's pointer routing.
    }

    private void QueueSeekCommit()
    {
        if (!_isSeeking || _seekCommitQueued) return;

        _seekCommitQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(async () => await CommitSeekAsync()));
    }

    private async Task CommitSeekAsync()
    {
        if (_snapshot is null || !SeekBarSurface.IsEnabled)
        {
            _isSeeking = false;
            _seekCommitQueued = false;
            return;
        }

        var requested = TimeSpan.FromSeconds(Math.Clamp(
            _seekPreviewSeconds, 0, _snapshot.Duration.TotalSeconds));

        try
        {
            var accepted = await _mediaPlayer.SeekAsync(requested);
            if (accepted)
            {
                _pendingSeekPosition = requested;
                _pendingSeekExpiresAt = DateTimeOffset.UtcNow.AddSeconds(2.5);
                _snapshot = _snapshot with
                {
                    Position = requested,
                    PositionTimestamp = DateTimeOffset.UtcNow
                };
                _seekPreviewSeconds = requested.TotalSeconds;
                UpdateSeekBarVisual(_seekPreviewSeconds);
                PositionText.Text = FormatTime(requested);
                
            }
            else
            {
                _pendingSeekPosition = null;
                
                _isSeeking = false;
                _seekCommitQueued = false;
                await RefreshMediaAsync();
            }
        }
        catch (Exception ex)
        {
            _pendingSeekPosition = null;
            
            _isSeeking = false;
            _seekCommitQueued = false;
            await RefreshMediaAsync();
        }
        finally
        {
            _isSeeking = false;
            _seekCommitQueued = false;
        }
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

    private void SetArtwork(byte[]? bytes)
    {
        var fingerprint = bytes is { Length: > 0 } ? Convert.ToHexString(SHA256.HashData(bytes)) : null;
        if (fingerprint == _artworkFingerprint) return;
        _artworkFingerprint = fingerprint;
        var image = CreateArtwork(bytes);
        ArtworkImage.Source = image;
        MiniArtwork.Source = image;
        UpdateArtworkBackground(bytes);
    }

    private void UpdateArtworkBackground(byte[]? artworkBytes)
    {
        var dominantColor = DominantColorService.ExtractDominantColor(artworkBytes);
        var targetColor = dominantColor is { } dominant
            ? BlendWithIslandBase(dominant, 0.24)
            : Color.FromRgb(8, 9, 7);

        var animation = new ColorAnimation(_islandBackgroundBrush.Color, targetColor,
            TimeSpan.FromMilliseconds(420))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        _islandBackgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
    }

    private static Color BlendWithIslandBase(Color color, double tintAmount)
    {
        const byte baseRed = 8;
        const byte baseGreen = 9;
        const byte baseBlue = 7;

        return Color.FromRgb(
            (byte)(baseRed + (color.R - baseRed) * tintAmount),
            (byte)(baseGreen + (color.G - baseGreen) * tintAmount),
            (byte)(baseBlue + (color.B - baseBlue) * tintAmount));
    }

    private static BitmapImage? CreateArtwork(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 512;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatTime(TimeSpan value)
    {
        var seconds = Math.Max(0, (long)value.TotalSeconds);
        return seconds >= 3600
            ? $"{seconds / 3600}:{(seconds % 3600) / 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }

    protected override void OnClosed(EventArgs e)
    {
        _refreshTimer.Stop();
        _progressTimer.Stop();
        _mediaPlayer.Dispose();
        FocusPageContent.Dispose();
        base.OnClosed(e);
    }
}