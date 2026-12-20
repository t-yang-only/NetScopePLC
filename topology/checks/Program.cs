using NetScopePLC;

if (args is ["--check-latest"])
{
    Console.WriteLine($"GitHub: v{(await ReleaseUpdates.CheckAsync(CancellationToken.None)).ToString(3)}");
    return;
}

int count = 0;
void Check(bool result, string name)
{
    if (!result) throw new Exception(name);
    count++;
}
void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { count++; return; }
    throw new Exception(name);
}

TopologyChecks.Run(Check);
var dir = Directory.CreateTempSubdirectory("NetScopeOffline-");
string FileIn(string name, string text)
{
    var file = Path.Combine(dir.FullName, name);
    File.WriteAllText(file, text);
    return file;
}
try
{
    await RescueChecks.Run(dir.FullName, Check, (action, name) =>
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { count++; return; }
        throw new Exception(name);
    });
    var example = Inventory.Example();
    var map = new InventoryTopology(example).Layout(example);
    Check(map.Lines == 6 && map.Issues == 0 && map.Groups.Count == 2, "内置台账的拓扑不正确");
    var sample = FileIn("legacy.csv", "区域,IP,名称,类型,状态,网段\n一号线,192.0.2.10,定位相机,工业相机,采集中,192.0.2.0/24\n二号线,192.0.2.10,检测相机,,,192.0.2.0/27\n");
    var other = FileIn("Line3.tsv", "IP\tArea\tName\n192.0.2.10\t3\tCAM-C\n");
    var rows = Inventory.ReadFiles([sample, other]);
    Check(rows.Count == 3 && rows.Select(r => r.Area).Distinct().Count() == 3, "不同区域的相同地址被合并");
    Check(rows[1].Status == "未确认" && rows[2].Status == "未确认", "空值或缺列被错误标记为离线");
    Check(rows[2].Source == "Line3.tsv" && rows[2].Matches("cam-c"), "来源或搜索不正确");
    Check(rows[0].Kind == "工业相机" && rows[1].Kind.Contains("推测") && rows[1].Status == "未确认", "推断类型覆盖清单或改变设备状态");
    Check(rows[1].Subnet == "192.0.2.0/27" && rows[2].Subnet == "未填写", "不应猜测旧清单的网段");
    var detailed = FileIn("vendor.csv", "Area,IP,Host,MAC,Vendor,CIDR\nA,192.0.2.1,CAM-2,00:BC:99:00:00:01,,192.0.2.0/26\n" +
        "B,198.51.100.2,SWITCH-A,02:BC:99:00:00:02,,198.51.100.0/24\nC,192.0.2.2,printer,00:BC:99:11:22:33,清单厂商,\n" +
        "D,192.0.2.3,,00:BC:99,,\nE,192.0.2.4,,00:BC:99:00:00:01,,\n");
    var devices = Inventory.ReadFiles([detailed]);
    var tricky = Inventory.ReadFiles([FileIn("names.csv", "区域,IP,主机名,MAC\n" +
        "A,192.0.2.6,research-office,0:0:BC:99:000001\nA,192.0.2.7,node.camera.test,\n" +
        "A,192.0.2.8,IPC-17,\nA,192.0.2.9,cell-PLC02.site,\nA,192.0.2.11,panasonic,\n")]);
    Check(tricky[0].Kind == "未分类", "research-office 被子串 arch 误判为 Linux");
    Check(tricky[0].Vendor == "MAC 不适用", "错误分组的 MAC 不应给出厂商");
    Check(tricky[1].Kind == "未分类", "域名尾部不应决定设备类型");
    Check(tricky[2].Kind == "未分类", "IPC 可能是工控机，不能只凭该缩写判为相机");
    Check(tricky[3].Kind == "PLC（推测）" && tricky[4].Kind == "未分类", "主机名标记的边界错误");
    Check(devices[0].Kind == "网络摄像头（推测）" && devices[0].Matches("hikvision"), "未正确使用主机名和厂商库");
    Check(devices[1].Kind == "交换机（推测）" && devices[1].Vendor == "本地管理地址", "本地管理 MAC 被认成厂商");
    Check(devices[2].Kind == "网络打印机（推测）" && devices[2].Vendor == "清单厂商", "覆盖明确厂商或标签错误");
    Check(devices[3].Vendor == "MAC 不适用" && devices[4].Kind == "未分类", "仅凭前缀误认厂商或仅凭厂商断言设备类型");
    Reject<InvalidDataException>(() => Inventory.ReadFiles([FileIn("mismatch.csv", "区域,IP,网段\nA,192.0.2.35,192.0.2.0/27")]), "地址不在指定网段");
    Reject<InvalidDataException>(() => Inventory.ReadFiles([FileIn("links.csv", "区域,IP,上联IP,ParentIP\nA,192.0.2.35,192.0.2.1,192.0.2.2")]), "上联列重复时不应擅自采用第一列");
    Reject<InvalidDataException>(() => Inventory.ReadFiles([FileIn("addresses.csv", "区域,IP, ip \nA,192.0.2.35,192.0.2.1")]), "IP 列重复时不能确定设备地址");
    Reject<InvalidDataException>(() => Inventory.ReadFiles([FileIn("short.csv", "区域,IP,网段\nA,10.0.0.35,10.0/8")]), "拒绝非标准缩写网段");
    var links = Inventory.ReadFiles([FileIn("lower.tsv", "Zone\tIPv4\tParentIP\nA\t192.0.2.2\t192.0.2.1"),
        FileIn("upper.csv", "分区,地址说明,IP地址\nA,示例,192.0.2.1")]);
    Check(new InventoryTopology(links).Layout(links).Lines == 1, "多文件导入时未解析上联别名或跨文件关系");
    var csv = FileIn("quoted.csv", "区域,IP,名称\nA,192.0.2.1,\"检测,一号\"\n");
    Check(Inventory.ReadFiles([csv]).Single().Name == "检测,一号", "带逗号的名称");
    foreach (string bad in new[] { "区域,IP\n", "IP,Name\n192.0.2.10,Camera", "区域,IP\n,192.0.2.10", "区域,IP\nA,::1", "区域,IP\nA,192.0.2.10,extra" })
        Reject<InvalidDataException>(() => Inventory.ReadFiles([sample, FileIn("bad.csv", bad)]), bad);
}
finally
{
    foreach (var file in dir.GetFiles()) file.Delete();
    dir.Delete();
}

const string mask = "255.255.255.0";
IPv4.ValidateSettings("192.0.2.10", mask, "192.0.2.1", "");
foreach (var (address, subnet, gateway, dns) in new[]
{
    ("192.0.2.10", mask, "", "bad"), ("192.0.2.10", "255.0.255.0", "", ""),
    ("192.0.2.10", mask, "192.0.3.1", ""), ("192.0.2.10", mask, "192.0.2.10", ""),
    ("192.0.2.0", mask, "", ""), ("192.0.2.255", mask, "", ""),
    ("127.1", mask, "", ""), ("::1", mask, "", "")
}) Reject<InvalidOperationException>(() => IPv4.ValidateSettings(address, subnet, gateway, dns), $"不应接受 {address} {subnet} {gateway} {dns}");

const string tags = "https://github.com/t-yang-only/NetScopePLC/releases/tag/";
Version Parse(string tag) => ReleaseUpdates.ParseRelease(new Uri(tags + tag));
Check(Parse("v0.12.0") == Parse("0.12") && Parse("0.12") == new Version(0,12,0,0), "相同版本误报");
Check(Parse("v0.10.0") > Parse("v0.9.9") && Parse("v0.12.1") > Parse("v0.12.0"), "版本顺序");
foreach (var invalid in new[] { "v0.13.0-rc.1", "v0.12.0+beta", "latest", "v0.12.0/other" })
    Reject<InvalidDataException>(() => Parse(invalid), invalid);
Reject<InvalidDataException>(() => ReleaseUpdates.ParseRelease(new Uri("https://github.com/other/repo/releases/tag/v1.0")), "其他项目");
Console.WriteLine($"PASS: {count} offline checks");
