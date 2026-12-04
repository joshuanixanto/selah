using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;

namespace Selah.Views;

public partial class MirrorPage : UserControl
{
    private CancellationTokenSource? _captureCancellation;
    private Task? _captureTask;
    private bool _isCameraEnabled = true;
    private volatile bool _isMirrored = true;

    public MirrorPage()
    {
        InitializeComponent();
        IsVisibleChanged += MirrorPage_IsVisibleChanged;
    }

    private async void MirrorPage_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible && _isCameraEnabled)
            await StartCameraAsync();
        else
            await StopCameraAsync();
    }

    private async Task StartCameraAsync()
    {
        if (_captureTask is { IsCompleted: false })
            return;

        _captureCancellation?.Dispose();
        _captureCancellation = new CancellationTokenSource();
        var token = _captureCancellation.Token;

        CameraMessageText.Text = "Starting camera...";
        CameraPlaceholder.Visibility = Visibility.Visible;
        CameraStatusText.Text = "CONNECTING";
        CameraToggleButton.Content = "Turn camera off";
        CameraToggleButton.IsEnabled = false;

        _captureTask = Task.Run(() => CaptureLoop(token), token);
        await Task.Delay(250);

        if (IsVisible && _isCameraEnabled)
            CameraToggleButton.IsEnabled = true;
    }

    private void CaptureLoop(CancellationToken cancellationToken)
    {
        try
        {
            using var capture = new VideoCapture(0, VideoCaptureAPIs.DSHOW);
            if (!capture.IsOpened())
            {
                Dispatcher.BeginInvoke(new Action(() => ShowCameraUnavailable(
                    "Camera unavailable. Check camera access in Windows Settings.")));
                return;
            }

            using var frame = new Mat();
            using var mirroredFrame = new Mat();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                CameraStatusText.Text = "LIVE";
                CameraStatusText.Foreground = (Brush)FindResource("AccentBrush");
                CameraPlaceholder.Visibility = Visibility.Collapsed;
                CameraToggleButton.IsEnabled = true;
            }));

            while (!cancellationToken.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty())
                {
                    Thread.Sleep(25);
                    continue;
                }

                Mat displayFrame;
                if (_isMirrored)
                {
                    Cv2.Flip(frame, mirroredFrame, FlipMode.Y);
                    displayFrame = mirroredFrame;
                }
                else
                {
                    displayFrame = frame;
                }

                var bitmap = BitmapSource.Create(
                    displayFrame.Width,
                    displayFrame.Height,
                    96,
                    96,
                    PixelFormats.Bgr24,
                    null,
                    displayFrame.Data,
                    checked((int)(displayFrame.Step() * displayFrame.Height)),
                    checked((int)displayFrame.Step()));
                bitmap.Freeze();

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsVisible && _isCameraEnabled)
                        CameraPreview.Source = bitmap;
                }));

                Thread.Sleep(33);
            }
        }
        catch (Exception ex)
        {
            Dispatcher.BeginInvoke(new Action(() => ShowCameraUnavailable(
                $"Unable to start camera: {ex.Message}")));
        }
    }

    private void ShowCameraUnavailable(string message)
    {
        CameraPreview.Source = null;
        CameraPlaceholder.Visibility = Visibility.Visible;
        CameraMessageText.Text = message;
        CameraStatusText.Text = "UNAVAILABLE";
        CameraStatusText.Foreground = (Brush)FindResource("MutedTextBrush");
        CameraToggleButton.Content = "Try camera again";
        CameraToggleButton.IsEnabled = true;
        _isCameraEnabled = false;
    }

    private async Task StopCameraAsync()
    {
        var cancellation = _captureCancellation;
        if (cancellation is null)
            return;

        cancellation.Cancel();

        if (_captureTask is not null)
            await _captureTask;

        _captureTask = null;
        _captureCancellation = null;
        cancellation.Dispose();

        CameraPreview.Source = null;
        CameraPlaceholder.Visibility = Visibility.Visible;
        CameraMessageText.Text = "Camera is off";
        CameraStatusText.Text = "CAMERA OFF";
        CameraStatusText.Foreground = (Brush)FindResource("MutedTextBrush");
        CameraToggleButton.Content = "Turn camera on";
        CameraToggleButton.IsEnabled = true;
    }

    private async void CameraToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCameraEnabled)
        {
            _isCameraEnabled = false;
            await StopCameraAsync();
        }
        else
        {
            _isCameraEnabled = true;
            await StartCameraAsync();
        }
    }

    private void MirrorToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _isMirrored = !_isMirrored;
        MirrorToggleButton.Content = _isMirrored ? "Mirror: On" : "Mirror: Off";
        MirrorToggleButton.Foreground = _isMirrored
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("PrimaryTextBrush");
    }

    public void Shutdown()
    {
        _isCameraEnabled = false;
        _captureCancellation?.Cancel();
    }
}
