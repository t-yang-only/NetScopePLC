using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NetScopePLC;

internal static class WindowsNetwork
{
    public static LocalNetwork Read(Guid id)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => Guid.TryParse(n.Id, out var guid) && guid == id)
            ?? throw new InvalidOperationException("原网卡已移除，请刷新列表。");
        var config = nic.GetIPProperties();
        var v4 = config.GetIPv4Properties() ?? throw new InvalidOperationException("网卡未启用 IPv4。");
        var addresses = config.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).ToArray();
        var gateways = config.GatewayAddresses.Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork).ToArray();
        var dns = config.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToArray();
        var ip = addresses.FirstOrDefault();
        return new LocalNetwork(id, v4.Index, nic.Name, nic.OperationalStatus == OperationalStatus.Up,
            v4.IsDhcpEnabled, ip?.Address.ToString() ?? "", ip?.PrefixLength ?? 0,
            gateways.FirstOrDefault()?.Address.ToString() ?? "", dns,
            addresses.Length > 1 || gateways.Length > 1,
            ip?.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred,
            ip?.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Duplicate);
    }

    // 不把动态下发的 DNS 固化为静态配置。只读接口中显式指定的 IPv4 DNS。
    public static string[] ReadDnsOverride(Guid id)
    {
        using var key = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{id:B}")
            ?? throw new InvalidOperationException("无法读取该网卡的 DNS 设置。");
        var raw = key.GetValue("NameServer");
        if (raw == null) return [];
        if (raw is not string text) throw new InvalidOperationException("无法确认当前 DNS 的配置方式。");
        var servers = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (servers.Any(s => !IPv4.IsValid(s))) throw new InvalidOperationException("当前 DNS 配置无法完整备份，已取消修改。");
        return servers;
    }

    public static NetworkRescue For(Guid id) => new(() => Read(id), () => ReadDnsOverride(id), RunAsync);

    public static async Task RunAsync(string tool, string[] args)
    {
        if (tool is not ("ipconfig.exe" or "netsh.exe")) throw new ArgumentException(nameof(tool));
        var encoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = encoding, StandardErrorEncoding = encoding
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"无法启动 {tool}");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            throw new TimeoutException($"{tool} 执行超时，请复查当前网卡设置。");
        }
        var detail = ((await stderr) + "\n" + (await stdout)).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(detail.Length == 0 ? $"{tool} 返回 {process.ExitCode}" : detail);
    }
}
