using System.Windows;
using Selah.Models;

namespace Selah.Services;

/// <summary>
/// Delivers focus milestones to the Selah page and the Windows notification area.
/// The in-app event is independent from the legacy Windows shell balloon.
/// </summary>
public sealed class FocusNotificationService : IDisposable
{
    private System.Windows.Forms.NotifyIcon? _notifyIcon;
    private Timer? _hideTimer;

    public event Action<string>? InAppNotificationRequested;

    public void Notify(string message)
    {
        InAppNotificationRequested?.Invoke(message);

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _notifyIcon ??= new System.Windows.Forms.NotifyIcon
                {
                    Icon = System.Drawing.SystemIcons.Application,
                    Text = "Selah Focus",
                    Visible = true
                };
                _notifyIcon.Visible = true;
                _notifyIcon.BalloonTipTitle = "Selah Focus";
                _notifyIcon.BalloonTipText = message;
                _notifyIcon.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info;
                _notifyIcon.ShowBalloonTip(5000);

                _hideTimer?.Dispose();
                _hideTimer = new Timer(_ =>
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (_notifyIcon is not null) _notifyIcon.Visible = false;
                    }), null, 6500, Timeout.Infinite);
            }
            catch
            {
                // Notification delivery must never interrupt an active focus timer.
            }
        });
    }

    public void Dispose()
    {
        _hideTimer?.Dispose();
        _notifyIcon?.Dispose();
        _notifyIcon = null;
    }
}