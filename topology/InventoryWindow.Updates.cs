using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NetScopePLC;

public partial class InventoryWindow
{
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly CancellationTokenSource _updateLifetime = new();
    private Forms.NotifyIcon? _notification;
    private Version? _notifiedVersion;
    private bool _checking;

    private void InitializeUpdates()
    {
        AutoUpdateBox.IsChecked = ReleaseUpdates.Automatic;
        _updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        Loaded += async (_, _) =>
        {
            if (AutoUpdateBox.IsChecked != true) return;
            _updateTimer.Start();
            await CheckForUpdateAsync();
        };
        Closed += (_, _) =>
        {
            _updateTimer.Stop();
            _updateLifetime.Cancel();
            _updateLifetime.Dispose();
            _notification?.Dispose();
        };
    }

    private async void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        var enabled = AutoUpdateBox.IsChecked == true;
        try { ReleaseUpdates.Automatic = enabled; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            AutoUpdateBox.IsChecked = !enabled;
            UpdateStatus.Text = "无法保存更新偏好";
            return;
        }
        _updateTimer.IsEnabled = enabled;
        if (enabled) await CheckForUpdateAsync();
        else UpdateStatus.Text = "自动提醒已关闭";
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdateAsync(manual: true);

    private async Task CheckForUpdateAsync(bool manual = false)
    {
        if (_checking) return;
        _checking = true;
        CheckUpdatesButton.IsEnabled = false;
        var token = _updateLifetime.Token;
        if (manual) UpdateStatus.Text = "正在检查…";
        try
        {
            var latest = await ReleaseUpdates.CheckAsync(token);
            if (token.IsCancellationRequested || (!manual && AutoUpdateBox.IsChecked != true)) return;
            DisplayRelease(latest, manual, ShowUpdateNotification);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or UriFormatException)
        {
            if (!token.IsCancellationRequested && (manual || AutoUpdateBox.IsChecked == true))
                UpdateStatus.Text = manual ? "检查失败，请稍后重试" : "未能检查更新";
        }
        finally
        {
            _checking = false;
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private void DisplayRelease(Version latest, bool manual, Action<Version> notify)
    {
        if (latest <= ReleaseUpdates.Current)
        {
            OpenReleaseButton.Visibility = Visibility.Collapsed;
            UpdateStatus.Text = manual ? "已是最新版本" : "";
            return;
        }
        UpdateStatus.Text = "";
        OpenReleaseButton.Content = $"新版本 v{latest.ToString(3)}  ↗";
        OpenReleaseButton.Visibility = Visibility.Visible;
        if (latest == _notifiedVersion) return;
        _notifiedVersion = latest;
        notify(latest);
    }

    internal bool CheckUpdateDisplay()
    {
        int count = 0;
        var next = new Version(ReleaseUpdates.Current.Major + 1, 0, 0, 0);
        DisplayRelease(next, false, _ => count++);
        DisplayRelease(next, false, _ => count++);
        if (OpenReleaseButton.Visibility != Visibility.Visible || count != 1) return false;
        DisplayRelease(ReleaseUpdates.Current, true, _ => count++);
        return OpenReleaseButton.Visibility == Visibility.Collapsed && count == 1;
    }

    private void ShowUpdateNotification(Version version)
    {
        try
        {
            if (_notification is null)
            {
                _notification = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Information, Text = "NetScope PLC" };
                _notification.BalloonTipClicked += (_, _) => OpenRelease();
                _notification.DoubleClick += (_, _) => OpenRelease();
                _notification.BalloonTipClosed += (_, _) => _notification.Visible = false;
            }
            _notification.Visible = true;
            _notification.ShowBalloonTip(10000, "NetScope PLC 有新版本",
                $"v{version.ToString(3)} 已发布，点击查看 GitHub 更新说明。", Forms.ToolTipIcon.Info);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException)
        {
            // 系统通知不可用时，窗口内仍保留新版本入口。
        }
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e) => OpenRelease();

    private void OpenRelease()
    {
        try { Process.Start(new ProcessStartInfo(ReleaseUpdates.LatestPage) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"请用浏览器访问：{ReleaseUpdates.LatestPage}", "打开发布页失败");
        }
    }
}
