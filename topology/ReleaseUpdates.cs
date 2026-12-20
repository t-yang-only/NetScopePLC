using System.IO;
using System.Net;
using System.Net.Http;

namespace NetScopePLC;

internal static class ReleaseUpdates
{
    private const string Releases = "https://github.com/t-yang-only/NetScopePLC/releases/";
    public const string LatestPage = Releases + "latest";
    private const string TagPrefix = Releases + "tag/";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static readonly Version Current = typeof(ReleaseUpdates).Assembly.GetName().Version!;
    private static readonly string OptIn = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NetScopePLC", "topology-updates");

    public static bool Automatic
    {
        get => File.Exists(OptIn);
        set
        {
            if (value)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OptIn)!);
                File.WriteAllText(OptIn, "");
            }
            else
            {
                File.Delete(OptIn);
            }
        }
    }

    // GitHub 的 /latest 指向最新正式版。只读取 Location，不跟随跳转或下载资源。
    public static async Task<Version> CheckAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestPage);
        request.Headers.UserAgent.ParseAdd($"NetScopePLC/{Current.ToString(3)}");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect or HttpStatusCode.SeeOther)
            || response.Headers.Location is not { } location)
            throw new HttpRequestException($"GitHub 返回 HTTP {(int)response.StatusCode}，未取得正式版信息");
        return ParseRelease(new Uri(new Uri(LatestPage), location));
    }

    internal static Version ParseRelease(Uri uri)
    {
        if (!uri.AbsoluteUri.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("发布地址不属于本项目");
        var tag = uri.AbsoluteUri[TagPrefix.Length..];
        if (tag.StartsWith('v') || tag.StartsWith('V')) tag = tag[1..];
        if (tag.Any(c => c != '.' && !char.IsAsciiDigit(c)) || !Version.TryParse(tag, out var version) || version.Revision > 0)
            throw new InvalidDataException("无法识别正式版版本号");
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build), 0);
    }
}
