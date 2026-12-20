using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetScopePLC;

// 不固化 DHCP 租约。DNS 空数组表示自动，非空表示按原顺序恢复。
internal sealed record RecoveryPoint(Guid AdapterId, DateTimeOffset SavedAt,
    bool Dhcp, string Address, int Prefix, string Gateway, string[] Dns)
{
    [JsonIgnore]
    public string Summary => (Dhcp ? "DHCP 自动获取" : $"{Address}/{Prefix} · 网关 {(Gateway.Length == 0 ? "无" : Gateway)}")
        + " · DNS " + (Dns.Length == 0 ? "自动" : string.Join("、", Dns));

    public void Validate(Guid id)
    {
        if (id == Guid.Empty || AdapterId != id || SavedAt == default || Address is null || Gateway is null ||
            Dns is null or { Length: > 16 } || Dns.Any(x => !IPv4.IsValid(x)))
            throw new InvalidDataException("恢复点无效或不属于所选网卡。");
        if (Dhcp)
        {
            if (Address.Length != 0 || Prefix != 0 || Gateway.Length != 0)
                throw new InvalidDataException("自动地址恢复点包含冲突的静态配置。");
        }
        else IPv4.ValidateSettings(Address, IPv4.Mask(Prefix), Gateway, "");
    }

    public bool Matches(LocalNetwork state) => state.Id == AdapterId && !state.Multiple && state.Dhcp == Dhcp &&
        (Dhcp || (state.Address == Address && state.Prefix == Prefix && state.Gateway == Gateway));

    public bool SameAs(RecoveryPoint? other) => other != null && this == (other with { Dns = Dns }) &&
        Dns.SequenceEqual(other.Dns);
}

internal sealed class RecoveryStore(string directory)
{
    public static readonly RecoveryStore Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetScopePLC", "TopologyRecovery"));

    private string FileFor(Guid id) => Path.Combine(directory, $"{id:N}.json");

    public FileStream Lock(Guid id)
    {
        Directory.CreateDirectory(directory);
        try { return File.Open(Path.Combine(directory, $"{id:N}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("无法锁定网卡，请检查是否有其他窗口正在改址。", ex); }
    }

    public RecoveryPoint? Load(Guid id)
    {
        var path = FileFor(id);
        if (!File.Exists(path)) return null;
        using var file = File.OpenRead(path);
        if (file.Length > 16384) throw new InvalidDataException("恢复点文件过大。");
        var point = JsonSerializer.Deserialize<RecoveryPoint>(file);
        if (point is null) throw new InvalidDataException("无法识别恢复点。");
        point.Validate(id);
        return point;
    }

    // 由持有网卡锁的调用方保存，写入完成后再替换旧文件。
    public void Save(RecoveryPoint point)
    {
        point.Validate(point.AdapterId);
        Directory.CreateDirectory(directory);
        var path = FileFor(point.AdapterId);
        var staging = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = File.Open(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, point);
                file.Flush(true);
            }
            File.Move(staging, path, overwrite: true);
        }
        finally { File.Delete(staging); }
    }

    public void Remove(Guid id) => File.Delete(FileFor(id));
}
