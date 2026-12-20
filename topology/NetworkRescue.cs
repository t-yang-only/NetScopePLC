namespace NetScopePLC;

internal sealed record LocalNetwork(Guid Id, int Index, string Name, bool Connected, bool Dhcp,
    string Address, int Prefix, string Gateway, string[] Dns, bool Multiple, bool Preferred, bool Duplicate)
{
    public bool Ready => Connected && Preferred && !Duplicate && IPv4.IsValid(Address)
        && Address != "0.0.0.0" && !(Dhcp && Address.StartsWith("169.254.", StringComparison.Ordinal));

    public string AddressText => (Dhcp ? "DHCP" : "静态") + "  ·  " + (Address.Length == 0 ? "未取得地址" : $"{Address}/{Prefix}");
    public bool SameSettings(LocalNetwork other) => Id == other.Id && Index == other.Index &&
        Name == other.Name && Dhcp == other.Dhcp && Address == other.Address && Prefix == other.Prefix &&
        Gateway == other.Gateway && Dns.SequenceEqual(other.Dns) && Multiple == other.Multiple;
    public string Finding => !Connected ? "链路未连接，请先检查网线、无线连接或网卡开关。"
        : Multiple ? "存在多个 IPv4 地址或默认网关，请手动核对，已停用自动修复。"
        : Duplicate ? "Windows 检测到地址冲突，请核对地址分配。"
        : !Ready ? Dhcp ? "尚未取得可用的 DHCP 地址，可尝试续租。" : "静态地址不可用，请核对配置或恢复先前设置。"
        : Gateway.Length == 0 ? "没有 IPv4 默认网关。仅用于本地设备通信时可以是正常配置。"
        : Dns.Length == 0 ? "未列出 IPv4 DNS 服务器，按名称访问可能受影响。"
        : "本机 IPv4 配置齐全，未验证外部网络连通性。";

    public void EnsureSingle(Guid expected)
    {
        if (Id == Guid.Empty || Id != expected || Index <= 0 || Multiple)
            throw new InvalidOperationException("网卡已变化或包含多组配置，请重新检查。");
    }

    public RecoveryPoint Capture(string[] dns)
    {
        EnsureSingle(Id);
        var point = new RecoveryPoint(Id, DateTimeOffset.Now, Dhcp, Dhcp ? "" : Address,
            Dhcp ? 0 : Prefix, Dhcp ? "" : Gateway, dns);
        point.Validate(Id);
        return point;
    }
}

internal sealed class NetworkRescue(Func<LocalNetwork> inspect, Func<string[]> dnsOverride,
    Func<string, string[], Task> run, int attempts = 20)
{
    private LocalNetwork Current(LocalNetwork expected)
    {
        var current = inspect();
        current.EnsureSingle(expected.Id);
        if (current.Index != expected.Index || current.Name != expected.Name)
            throw new InvalidOperationException("网卡已更换或改名，请重新检查。");
        return current;
    }

    public async Task<string> RepairAsync(LocalNetwork expected, Action<string> progress)
    {
        var current = Current(expected);
        if (!current.Connected || !current.SameSettings(expected)) throw new InvalidOperationException("连接或地址模式已变化，请重新检查。");
        if (current.Dhcp)
        {
            if (string.IsNullOrWhiteSpace(current.Name) || current.Name.IndexOfAny(['*', '?', '"']) >= 0 ||
                current.Name.StartsWith('/') || current.Name.StartsWith('-'))
                throw new InvalidOperationException("无法唯一指定该网卡进行续租。");
            progress("正在为所选网卡续租 DHCP…");
            await run("ipconfig.exe", ["/renew", current.Name]);
        }

        progress("正在刷新本机 DNS 缓存…");
        await run("ipconfig.exe", ["/flushdns"]);
        progress("正在重新检查本机配置…");
        bool Repaired(LocalNetwork s) => s.Ready && (expected.Dhcp ? s.Dhcp : s.SameSettings(expected));
        var state = await WaitAsync(expected, Repaired);
        if (!Repaired(state))
            throw new InvalidOperationException("仍未确认可用的本机 IPv4 配置。" + state.Finding);
        return current.Dhcp ? "已执行 DHCP 续租并刷新 DNS 缓存。" : "已刷新 DNS 缓存，保留原静态配置。";
    }

    public async Task RestoreAsync(LocalNetwork expected, RecoveryPoint point, Action<string> progress)
    {
        point.Validate(expected.Id);
        var current = Current(expected);
        if (!current.SameSettings(expected)) throw new InvalidOperationException("配置已变化，请重新检查。");
        var name = $"name={current.Index}";
        // 先验证当前 DNS 可读，避免改完地址后才发现无法处理 DNS。
        _ = dnsOverride();
        if (!point.Matches(current))
        {
            progress("正在恢复地址和默认网关…");
            string[] settings = point.Dhcp ? ["source=dhcp"] :
                ["source=static", $"address={point.Address}", $"mask={IPv4.Mask(point.Prefix)}",
                 $"gateway={(point.Gateway.Length == 0 ? "none" : point.Gateway)}"];
            await run("netsh.exe", ["interface", "ipv4", "set", "address", name, .. settings, "store=persistent"]);
        }

        var servers = point.Dns;
        if (!servers.SequenceEqual(dnsOverride()))
        {
            progress("正在恢复 DNS 设置…");
            Current(expected);
            string[] settings = servers.Length == 0 ? ["source=dhcp"] :
                ["source=static", $"address={servers[0]}", "validate=no"];
            await run("netsh.exe", ["interface", "ipv4", "set", "dnsservers", name, .. settings]);
            for (var i = 1; i < servers.Length; i++)
            {
                Current(expected);
                await run("netsh.exe", ["interface", "ipv4", "add", "dnsservers", name,
                    $"address={servers[i]}", $"index={i + 1}", "validate=no"]);
            }
        }
        progress("正在核对恢复结果…");
        bool Matches(LocalNetwork s) => point.Matches(s) && !s.Duplicate &&
            (point.Dhcp || !s.Connected || s.Preferred) &&
            point.Dns.SequenceEqual(dnsOverride()) &&
            (!s.Connected || servers.Length == 0 || servers.SequenceEqual(s.Dns));
        if (!Matches(await WaitAsync(expected, Matches)))
            throw new InvalidOperationException("未能确认地址和 DNS 已恢复，请核对系统设置。");
    }

    private async Task<LocalNetwork> WaitAsync(LocalNetwork expected, Func<LocalNetwork, bool> matches)
    {
        var state = Current(expected);
        for (int i = 1; i < attempts && !matches(state); i++)
        {
            await Task.Delay(250);
            state = Current(expected);
        }
        return state;
    }
}
