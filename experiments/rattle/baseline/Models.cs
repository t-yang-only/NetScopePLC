using System.Net;
using System.Net.Sockets;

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

internal static class IPv4
{
    // IPAddress.TryParse 也接受缩写、十六进制和 IPv6；本机设置仅接受标准点分十进制。
    public static bool IsValid(string text) => IPAddress.TryParse(text, out var ip)
        && ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() == text;
}
