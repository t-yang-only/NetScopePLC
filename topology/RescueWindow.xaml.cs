using System.Windows;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetScopePLC;

public partial class RescueWindow : Window
{
    private Guid _id;
    private readonly bool _admin;
    private readonly RecoveryStore _store = RecoveryStore.Local;
    private LocalNetwork? _network;
    private RecoveryPoint? _point;
    private bool _busy;

    public RescueWindow()
    {
        InitializeComponent();
        using var identity = WindowsIdentity.GetCurrent();
        _admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Loaded += (_, _) => ReloadAdapters();
        RefreshState();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => ReloadAdapters();

    internal void ReloadAdapters()
    {
        var previous = _id;
        Adapters.ItemsSource = null;
        try
        {
            var options = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    n.Supports(NetworkInterfaceComponent.IPv4) && Guid.TryParse(n.Id, out _))
                .Select(n => new { Id = Guid.Parse(n.Id), n.Name }).OrderBy(n => n.Name).ToArray();
            Adapters.ItemsSource = options;
            if (options.Any(n => n.Id == previous)) Adapters.SelectedValue = previous;
            else if (options.Length == 0) Report("没有可用的 IPv4 网卡。", "Warning");
        }
        catch (NetworkInformationException ex) { Report("读取网卡失败：" + ex.Message, "Danger"); }
    }

    private void Adapter_Changed(object sender, SelectionChangedEventArgs e)
    {
        _id = Adapters.SelectedValue is Guid guid ? guid : Guid.Empty;
        RefreshState();
    }

    private void RefreshState()
    {
        _network = null;
        _point = null;
        if (_id == Guid.Empty)
        {
            AdapterName.Text = "请选择要检查的本机网卡";
            LinkValue.Text = AddressValue.Text = GatewayValue.Text = DnsValue.Text = "—";
            Finding.Text = "选择网卡后显示本机 IPv4 配置。";
            Finding.Foreground = (Brush)FindResource("Ink");
            PointSummary.Text = "恢复点按网卡分别保存。";
            Plan.Text = "查看和保存配置无需管理员权限。执行修复或恢复时，请以管理员身份运行程序。";
            SaveButton.IsEnabled = RestoreButton.IsEnabled = RepairButton.IsEnabled = false;
            PointButtons.Visibility = Visibility.Collapsed;
            Report("选择网卡不会更改配置。");
            return;
        }
        try
        {
            var state = WindowsNetwork.Read(_id);
            _network = state;
            AdapterName.Text = state.Name + "   ·   " + DateTime.Now.ToString("HH:mm:ss") + " 检查";
            LinkValue.Text = state.Connected ? "已连接" : "未连接";
            AddressValue.Text = state.AddressText;
            GatewayValue.Text = state.Gateway.Length == 0 ? "未配置" : state.Gateway;
            DnsValue.Text = state.Dns.Length == 0 ? "未配置" : string.Join("、", state.Dns);
            Finding.Text = state.Finding;
            Finding.Foreground = (Brush)FindResource(state.Ready && !state.Multiple ? "Ink" : "Warning");
            Plan.Text = !state.Connected || state.Multiple ? "当前不执行自动修复，请处理上方提示后重新检查。"
                : state.Dhcp ? "一键修复将为这张网卡续租 DHCP，刷新本机 DNS 缓存，并复查地址。"
                : "一键修复仅刷新本机 DNS 缓存。需要撤销改址时，请选择「恢复此配置」。";
        }
        catch (Exception ex)
        {
            AdapterName.Text = "无法读取所选网卡";
            Finding.Text = ex.Message;
            Finding.Foreground = (Brush)FindResource("Danger");
            LinkValue.Text = AddressValue.Text = GatewayValue.Text = DnsValue.Text = "—";
            Plan.Text = "请先检查本机网卡和 IPv4 设置。";
        }

        SaveButton.IsEnabled = _network is { Ready: true, Multiple: false };
        try
        {
            _point = _store.Load(_id);
            PointSummary.Text = _point == null ? "暂无恢复点。网络正常时可保存当前 IPv4 和 DNS 配置。"
                : $"{_point.SavedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss}   ·   {_point.Summary}";
        }
        catch (Exception ex) { PointSummary.Text = "无法读取恢复点：" + ex.Message; }
        PointButtons.Visibility = _point != null ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.IsEnabled = _admin && _network is { Multiple: false } && _point != null;
        RepairButton.IsEnabled = _admin && _network is { Multiple: false, Connected: true };
        if (!_admin) Plan.Text += "  请以管理员身份重新打开程序以执行修复或恢复。";
        Report("仅检查本机，不代表外部网络可用。");
    }

    private void Report(string message, string color = "Muted")
    {
        Result.Text = message;
        Result.Foreground = (Brush)FindResource(color);
    }

    private async void Repair_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(false);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _network == null) return;
        try
        {
            using var adapterLock = _store.Lock(_id);
            var current = WindowsNetwork.Read(_id);
            if (!current.Ready || !current.SameSettings(_network))
                throw new InvalidOperationException("当前网卡不可用或已变化，请重新检查。");
            var point = current.Capture(WindowsNetwork.ReadDnsOverride(_id));
            if (MessageBox.Show(this, $"网卡：{current.Name}\n{point.Summary}\n\n每张网卡保留一个恢复点。再次保存会替换它。",
                "保存当前配置", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            var confirmed = WindowsNetwork.Read(_id);
            if (!confirmed.Ready || !current.SameSettings(confirmed) || !point.Dns.SequenceEqual(WindowsNetwork.ReadDnsOverride(_id)))
                throw new InvalidOperationException("确认期间网卡配置已变化，请重新检查。");
            _store.Save(point);
            RefreshState();
            Report("已保存当前配置，未更改网卡设置。", "Success");
        }
        catch (Exception ex) { Report("未保存：" + ex.Message, "Danger"); }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_point == null || _network == null) return;
        if (MessageBox.Show(this, $"将「{_network.Name}」恢复为：\n{_point.Summary}\n\n当前连接可能中断，是否继续？",
            "确认恢复", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await ExecuteAsync(true);
    }

    private async Task ExecuteAsync(bool restore)
    {
        if (_busy || !_admin || _network is not { } expected) return;
        _busy = true;
        Adapters.IsEnabled = SaveButton.IsEnabled = PointButtons.IsEnabled = RepairButton.IsEnabled = RefreshButton.IsEnabled = false;
        var message = "";
        var color = "Success";
        try
        {
            using var adapterLock = _store.Lock(_id);
            var rescue = WindowsNetwork.For(_id);
            if (!expected.SameSettings(WindowsNetwork.Read(_id)))
                throw new InvalidOperationException("网卡配置已变化，请确认下方操作仍然适用。");
            if (restore)
            {
                if (_point == null || !_point.SameAs(_store.Load(_id)))
                    throw new InvalidOperationException("恢复点已变化，请核对后再试。");
                await rescue.RestoreAsync(expected, _point, s => Report(s));
                message = "已核对恢复后的配置，请查看上方链路和地址状态。";
            }
            else
            {
                message = await rescue.RepairAsync(expected, s => Report(s));
            }
        }
        catch (Exception ex) { message = "未完成：" + ex.Message; color = "Danger"; }
        finally
        {
            _busy = false;
            Adapters.IsEnabled = PointButtons.IsEnabled = RefreshButton.IsEnabled = true;
            RefreshState();
            if (restore && color == "Success" && _network is not { Ready: true })
            {
                message = "已恢复地址设置，尚未确认网络可用，请查看上方诊断。";
                color = "Warning";
            }
            Report(message, color);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || MessageBox.Show(this, "仅移除本机的这份恢复点，当前网卡设置不变。确定移除？",
            "移除恢复点", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try
        {
            using var adapterLock = _store.Lock(_id);
            if (_point == null || !_point.SameAs(_store.Load(_id)))
                throw new InvalidOperationException("恢复点已变化，请重新检查。");
            _store.Remove(_id);
            RefreshState();
        }
        catch (Exception ex) { Report(ex.Message, "Danger"); }
    }
}
