using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Selah.Services;

/// <summary>
/// Delivers milestones to the page and the Windows notification area.
/// The shell balloon is created temporarily and removed after it is displayed.
/// </summary>
public sealed class FocusNotificationService : IDisposable
{
    private const uint NotifyIconAdd = 0x00000000;
    private const uint NotifyIconModify = 0x00000001;
    private const uint NotifyIconDelete = 0x00000002;
    private const uint NotifyIconFlagIcon = 0x00000002;
    private const uint NotifyIconFlagTip = 0x00000004;
    private const uint NotifyIconFlagInfo = 0x00000010;
    private const uint NotifyInfo = 0x00000001;
    private const uint ApplicationIconId = 32512;

    private System.Threading.Timer? _hideTimer;
    private NotifyIconData _data;
    private bool _iconAdded;
    private bool _disposed;

    public event Action<string>? InAppNotificationRequested;

    public void Notify(string message)
    {
        InAppNotificationRequested?.Invoke(message);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            new Action(() => ShowWindowsNotification(message)));
    }

    private void ShowWindowsNotification(string message)
    {
        if (_disposed || System.Windows.Application.Current?.MainWindow is not { } window)
            return;

        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
                return;

            _data = new NotifyIconData
            {
                Size = (uint)Marshal.SizeOf<NotifyIconData>(),
                WindowHandle = handle,
                Id = 0x53454C,
                Flags = NotifyIconFlagIcon | NotifyIconFlagTip,
                IconHandle = LoadIcon(IntPtr.Zero, new IntPtr(ApplicationIconId)),
                Tip = "Selah Focus",
                Info = string.Empty,
                InfoTitle = string.Empty
            };

            if (!_iconAdded)
                _iconAdded = Shell_NotifyIcon(NotifyIconAdd, ref _data);

            if (!_iconAdded)
                return;

            _data.Flags = NotifyIconFlagInfo;
            _data.InfoTitle = "Selah Focus";
            _data.Info = message.Length > 255 ? message[..255] : message;
            _data.InfoFlags = NotifyInfo;
            _data.Timeout = 5000;
            Shell_NotifyIcon(NotifyIconModify, ref _data);

            _hideTimer?.Dispose();
            _hideTimer = new System.Threading.Timer(_ =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                    new Action(RemoveTrayIcon)), null, 7000, Timeout.Infinite);
        }
        catch
        {
            // Notification delivery must never interrupt an active focus timer.
        }
    }

    private void RemoveTrayIcon()
    {
        if (!_iconAdded)
            return;

        Shell_NotifyIcon(NotifyIconDelete, ref _data);
        _iconAdded = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hideTimer?.Dispose();
        RemoveTrayIcon();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr WindowHandle;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr IconHandle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;

        public uint State;
        public uint StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;

        public uint Timeout;
        public uint InfoFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;

        public uint InfoVersion;
        public Guid ItemGuid;
        public IntPtr BalloonIcon;
    }
}