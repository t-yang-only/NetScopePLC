using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace NetScopePLC;

internal sealed record InventoryEntry(string Area, string Address, string Name, string Kind,
    string Status, string RecordedAt, string Source, string Subnet, string Vendor, string Mac, string Host,
    string Upstream = "")
{
    public string HostLabel => Name == Host ? "" : Host;
    private readonly string _searchable = string.Join('\n', Area, Address, Name, Kind, Status, RecordedAt, Source, Subnet, Vendor, Mac, Host, Upstream);
    public bool Matches(string search) => string.IsNullOrEmpty(search) ||
        _searchable.Contains(search, StringComparison.OrdinalIgnoreCase);
}

internal static class Inventory
{
    public static Stream OpenExample() => typeof(Inventory).Assembly.GetManifestResourceStream("inventory-example.csv")
        ?? throw new InvalidDataException("缺少示例台账。");

    private static string KindHint(string name, string host)
    {
        string? hint = name switch
        {
            _ when name.Contains("相机") || name.Contains("摄像") => "摄像设备",
            _ when name.Contains("触摸屏") => "HMI",
            _ when name.Contains("交换机") => "交换机",
            _ when name.Contains("打印机") => "打印机",
            _ when name.Contains("机器人") => "工业机器人",
            _ when name.Contains("变频器") => "变频器",
            _ when name.Contains("工控机") => "工控机",
            _ => OfflineDb.InventoryHostLabel(host)
        };
        return hint == null ? "未分类" : hint + "（推测）";
    }

    private static readonly Regex MacFormat = new(
        @"\A(?:[\da-f]{12}|(?:[\da-f]{2}:){5}[\da-f]{2}|(?:[\da-f]{2}-){5}[\da-f]{2}|(?:[\da-f]{4}\.){2}[\da-f]{4})\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string VendorHint(string mac)
    {
        if (mac.Length == 0) return "—";
        if (!MacFormat.IsMatch(mac)) return "MAC 不适用";
        var hex = mac.Replace(":", "").Replace("-", "").Replace(".", "");
        if (hex.Length != 12 || !hex.All(Uri.IsHexDigit) || hex == "000000000000" || (Convert.ToByte(hex[..2], 16) & 1) != 0)
            return "MAC 不适用";
        if (OfflineDb.IsRandomMac(hex)) return "本地管理地址";
        return OfflineDb.VendorFor(hex) is { } vendor ? vendor + "（MAC 注册）" : "未知厂商";
    }

    public static List<InventoryEntry> ReadFiles(IEnumerable<string> paths)
    {
        var entries = new List<InventoryEntry>();
        foreach (var path in paths)
        {
            using var stream = File.OpenRead(path);
            ReadFile(stream, Path.GetFileName(path), entries);
        }
        return entries;
    }

    public static List<InventoryEntry> Example()
    {
        using var stream = OpenExample();
        var entries = new List<InventoryEntry>();
        ReadFile(stream, "inventory-example.csv", entries);
        return entries;
    }

    private static void ReadFile(Stream stream, string file, List<InventoryEntry> entries)
    {
        using var reader = new TextFieldParser(stream, new UTF8Encoding(false, true), true);
        reader.SetDelimiters(Path.GetExtension(file).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? "\t" : ",");
        try
        {
            var columns = reader.ReadFields() ?? throw new InvalidDataException($"{file} 没有表头");
            int Column(params string[] names)
            {
                int found = -1;
                for (int i = 0; i < columns.Length; i++)
                {
                    if (!names.Contains(columns[i].Trim(), StringComparer.OrdinalIgnoreCase)) continue;
                    if (found >= 0)
                        throw new InvalidDataException($"{file} 第 {found + 1} 列和第 {i + 1} 列均表示「{names[0]}」，请只保留一列。");
                    found = i;
                }
                return found;
            }
            int area = Column("区域", "分区", "Area", "Zone"), ip = Column("IP", "IPv4", "IP地址", "Address");
            int name = Column("名称", "设备名称", "Name"), kind = Column("类型", "设备类型", "Type");
            int status = Column("状态", "Status"), time = Column("记录时间", "更新时间", "Timestamp", "RecordedAt");
            int source = Column("来源", "Source");
            int subnet = Column("网段", "子网", "Subnet", "CIDR"), host = Column("主机名", "Hostname", "Host");
            int mac = Column("MAC", "MAC地址", "MAC Address"), vendor = Column("厂商", "厂家", "Vendor", "Manufacturer");
            int upstream = Column("上联IP", "上联 IP", "上级IP", "UpstreamIP", "ParentIP");
            if (area < 0 || ip < 0) throw new InvalidDataException($"{file} 缺少「区域」或「IP」列，请参考模板。");
            var start = entries.Count;
            while (!reader.EndOfData)
            {
                var line = reader.LineNumber;
                if (reader.ReadFields() is not { } row) break;
                string Field(int index, string fallback = "—") => index >= 0 && index < row.Length && !string.IsNullOrWhiteSpace(row[index])
                    ? row[index].Trim() : fallback;
                var zone = Field(area, "");
                var address = Field(ip);
                if (row.Length != columns.Length || zone.Length == 0 || !IPv4.IsValid(address))
                    throw new InvalidDataException($"{file} 第 {line} 行：请检查列数、区域和 IPv4 地址。");
                var cidr = Field(subnet, "");
                if (cidr.Length > 0 && (!IPNetwork.TryParse(cidr, out var network) || network.ToString() != cidr ||
                    !network.Contains(IPAddress.Parse(address))))
                    throw new InvalidDataException($"{file} 第 {line} 行：请填写包含本行 IP 的完整 IPv4 网段，例如 192.0.2.0/24。");
                var hostname = Field(host, "");
                var label = Field(name, hostname.Length == 0 ? "—" : hostname);
                var type = Field(kind, "");
                var physical = Field(mac, "");
                var maker = Field(vendor, "");
                entries.Add(new(zone, address, label, type.Length > 0 ? type : KindHint(label, hostname),
                    Field(status, "未确认"), Field(time), Field(source, file), cidr.Length == 0 ? "未填写" : cidr,
                    maker.Length > 0 ? maker : VendorHint(physical), physical, hostname, Field(upstream, "")));
            }
            if (entries.Count == start) throw new InvalidDataException($"{file} 没有设备记录。");
        }
        catch (MalformedLineException ex) { throw new InvalidDataException($"{file} 第 {ex.LineNumber} 行格式错误。", ex); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException($"{file} 请另存为 UTF-8 编码后重试。", ex); }
    }
}
