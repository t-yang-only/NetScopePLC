using NetScopePLC;

internal static class RescueChecks
{
    public static async Task Run(string directory, Action<bool, string> check, Action<Action, string> reject)
    {
        var id = Guid.NewGuid();
        var store = new RecoveryStore(directory);
        var address = new LocalNetwork(id, 17, "产线 A", true, false, "192.0.2.10", 24, "192.0.2.1",
            ["192.0.2.2", "192.0.2.3"], false, true, false);
        var auto = address with { Dhcp = true };
        var leased = auto with { Address = "192.0.2.100" };
        var noLease = auto with { Address = "169.254.1.1", Prefix = 16, Gateway = "" };
        var manual = address.Capture(address.Dns);
        var automatic = leased.Capture([]);

        using (store.Lock(id))
        {
            reject(() => store.Lock(id).Dispose(), "同时改址未被拦截");
            store.Save(manual);
            store.Save(automatic);
        }
        var reopened = new RecoveryStore(directory);
        check(automatic.SameAs(reopened.Load(id)) && automatic.Address == "" && automatic.Gateway == "", "恢复 DHCP 不应固化旧租约");
        check(reopened.Load(Guid.NewGuid()) == null, "不同网卡未隔离");
        reopened.Remove(id);
        check(reopened.Load(id) == null, "删除后仍有恢复点");
        reopened.Save(manual);
        check(manual.SameAs(reopened.Load(id)), "重启后未读取静态备份");
        check(!manual.SameAs(manual with { Dns = ["192.0.2.5"] }), "恢复点变化未检测");
        var backupPath = Path.Combine(directory, $"{id:N}.json");
        File.WriteAllText(backupPath, "{}");
        reject(() => reopened.Load(id), "空恢复点未拒绝");
        File.WriteAllText(backupPath, System.Text.Json.JsonSerializer.Serialize(manual with { AdapterId = Guid.NewGuid() }));
        reject(() => reopened.Load(id), "不同网卡的恢复点未拒绝");
        reject(() => (manual with { Dns = ["invalid"] }).Validate(id), "无效 DNS 未拦截");
        reject(() => (manual with { Prefix = 33 }).Validate(id), "无效前缀未拦截");
        check(IPv4.Mask(24) == "255.255.255.0" && IPv4.Mask(27) == "255.255.255.224", "恢复掩码错误");

        var current = address;
        string[] dns = [];
        var calls = new List<string[]>();
        Action<string[]>? after = null;
        Task Run(string tool, string[] args)
        {
            calls.Add([tool, ..args]);
            after?.Invoke(args);
            return Task.CompletedTask;
        }
        var rescue = new NetworkRescue(() => current, () => dns, Run, attempts: 1);
        async Task RejectAsync(Func<Task> action, string name)
        {
            try { await action(); }
            catch (InvalidOperationException) { check(true, name); return; }
            throw new Exception(name);
        }

        await rescue.RepairAsync(address, _ => { });
        check(calls.Single().SequenceEqual(["ipconfig.exe", "/flushdns"]), "静态网卡不应续租或更改配置");
        after = _ => current = address with { Address = "192.0.2.20" };
        await RejectAsync(() => rescue.RepairAsync(address, _ => { }), "静态配置已变化不应宣称保留成功");
        calls.Clear();
        current = noLease;
        check(!current.Ready && current.Finding.Contains("续租"), "未识别自动私有地址");
        after = args => { if (args[0] == "/renew") current = leased; };
        await rescue.RepairAsync(current, _ => { });
        check(calls.Count == 2 && calls[0].SequenceEqual(["ipconfig.exe", "/renew", "产线 A"]) &&
            calls[1].SequenceEqual(["ipconfig.exe", "/flushdns"]), "续租必须只针对所选网卡且不提前释放地址");
        after = null;
        current = noLease;
        await RejectAsync(() => rescue.RepairAsync(current, _ => { }), "执行成功但未取得租约不应报成功");
        calls.Clear();
        foreach (var blocked in new[] { auto with { Name = "*" }, auto with { Connected = false }, auto with { Multiple = true } })
        {
            current = blocked;
            await RejectAsync(() => rescue.RepairAsync(blocked, _ => { }), "未阻止不明确的目标网卡");
        }
        current = auto;
        await RejectAsync(() => rescue.RepairAsync(address, _ => { }), "未发现预览后地址模式变化");
        current = address with { Index = 23 };
        await RejectAsync(() => rescue.RestoreAsync(address, automatic, _ => { }), "未发现接口索引变化");
        current = address with { Dns = ["192.0.2.6"] };
        await RejectAsync(() => rescue.RestoreAsync(address, automatic, _ => { }), "未发现外部 DNS 修改");
        current = address;
        var unavailable = new NetworkRescue(() => current, () => throw new InvalidOperationException(), Run);
        await RejectAsync(() => unavailable.RestoreAsync(address, automatic, _ => { }), "无法读取 DNS 时仍改址");
        check(calls.Count == 0, "校验失败仍执行操作");
        current = address;
        after = _ => current = leased;
        await rescue.RestoreAsync(address, automatic, _ => { });
        check(calls.Single().SequenceEqual(["netsh.exe", "interface", "ipv4", "set", "address", "name=17",
            "source=dhcp", "store=persistent"]), "自动 DNS 已生效时只恢复 DHCP 地址模式");
        calls.Clear();
        after = args =>
        {
            if (args[3] == "address") current = address;
            if (args[3] == "dnsservers") dns = args[2] == "set" ? [address.Dns[0]] : address.Dns;
        };
        await rescue.RestoreAsync(leased, manual, _ => { });
        check(calls.Count == 3 && calls[0].Contains("gateway=192.0.2.1") && calls[1].Contains("address=192.0.2.2")
            && calls[2].Contains("index=2") && calls[2].Contains("address=192.0.2.3"), "静态网关或多 DNS 恢复顺序错误");
        calls.Clear();
        after = null;
        await rescue.RestoreAsync(address, manual, _ => { });
        check(calls.Count == 0, "重复恢复不应重写相同配置");
        var stale = current = address with { Dns = [address.Dns[0]] };
        await RejectAsync(() => rescue.RestoreAsync(stale, manual, _ => { }), "备用 DNS 未生效仍报告恢复成功");
        current = address;
        await RejectAsync(() => rescue.RestoreAsync(address, automatic, _ => { }), "命令成功但状态未变不能报恢复成功");
        current = address with { Duplicate = true, Preferred = false };
        await RejectAsync(() => rescue.RestoreAsync(address, manual, _ => { }), "有地址冲突仍报告恢复成功");
        check(!address.SameSettings(address with { Dns = ["192.0.2.11"] }), "未识别恢复前 DNS 已被外部修改");
        check(address.SameSettings(address with { Dns = [..address.Dns] }), "未变更的 DNS 重新读取后被判为不同");
        calls.Clear();
        current = leased;
        after = _ => dns = [];
        await rescue.RestoreAsync(leased, automatic, _ => { });
        check(calls.Single().SequenceEqual(["netsh.exe", "interface", "ipv4", "set", "dnsservers", "name=17",
            "source=dhcp"]), "只需恢复自动 DNS 时不应重写 DHCP 地址");
        calls.Clear();
        after = _ => throw new InvalidOperationException("模拟命令失败");
        await RejectAsync(() => rescue.RepairAsync(leased, _ => { }), "错误未传递到界面");
        check(calls.Count == 1, "续租失败后继续执行了其他操作");
    }
}
