using System.Net;
using System.Net.Sockets;

namespace NetScopePLC;

internal static class IPv4
{
    // IPAddress.TryParse 也接受缩写、十六进制和 IPv6；本机设置仅接受标准点分十进制。
    public static bool IsValid(string text) => IPAddress.TryParse(text, out var ip)
        && ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() == text;

    public static string Mask(int prefix)
    {
        if (prefix is < 1 or > 32) throw new InvalidOperationException("IPv4 前缀长度应为 1 至 32");
        Span<byte> bytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, uint.MaxValue << (32 - prefix));
        return new IPAddress(bytes).ToString();
    }

    public static int Prefix(string mask)
    {
        if (!IsValid(mask)) throw new InvalidOperationException("请输入有效的 IPv4 子网掩码");
        var bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(mask).GetAddressBytes());
        var prefix = System.Numerics.BitOperations.LeadingZeroCount(~bits);
        if (prefix == 0 || bits != uint.MaxValue << (32 - prefix))
            throw new InvalidOperationException("子网掩码应连续，例如 255.255.255.0");
        return prefix;
    }

    public static void ValidateSettings(string address, string mask, string gateway, string dns)
    {
        if (!IsValid(address) || IPAddress.Parse(address).GetAddressBytes()[0] is 0 or 127 or >= 224)
            throw new InvalidOperationException("请输入有效的本机 IPv4 单播地址");
        var prefix = Prefix(mask);
        if (gateway.Length > 0 && !IsValid(gateway)) throw new InvalidOperationException("网关格式无效");
        if (dns.Length > 0 && !IsValid(dns)) throw new InvalidOperationException("DNS 格式无效");
        uint Value(string ip) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(ip).GetAddressBytes());
        var hostMask = ~Value(mask);
        bool InvalidHost(uint ip) => prefix < 31 && ((ip & hostMask) == 0 || (ip & hostMask) == hostMask);
        if (InvalidHost(Value(address))) throw new InvalidOperationException("本机 IP 不能使用网络地址或广播地址");
        if (gateway.Length > 0 && (address == gateway || InvalidHost(Value(gateway)) || (Value(address) & Value(mask)) != (Value(gateway) & Value(mask))))
            throw new InvalidOperationException("网关必须是同网段的其他主机地址，请检查或留空");
    }
}
