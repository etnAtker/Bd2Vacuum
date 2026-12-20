using System.Net.Http;
using System.Runtime.Serialization;

namespace Bd2Vacuum.Loader;

[DataContract]
internal sealed class Release
{
    [DataMember(Name = "tag_name")] public string Tag = "";
    [DataMember(Name = "draft")] public bool Draft = false;
    [DataMember(Name = "prerelease")] public bool Prerelease = false;
    [DataMember(Name = "assets")] public Asset[] Assets = Array.Empty<Asset>();

    [DataContract]
    internal sealed class Asset
    {
        [DataMember(Name = "name")] public string Name = "";
    }

    public static IEnumerable<Release> Candidates(byte[] json, PackageManifest? installed) =>
        PackageManifest.ReadJson<Release[]>(json).Where(r => !r.Draft && !r.Prerelease &&
            r.Tag != null && r.Tag.StartsWith("v", StringComparison.Ordinal) && PackageManifest.IsVersion(r.Tag.Substring(1)) &&
            (installed == null || installed.AcceptsRelease(new Version(r.Tag.Substring(1)))) &&
            r.Assets != null && r.Assets.Any(a => a.Name == Package.ManifestFile) && r.Assets.Any(a => a.Name == Package.Asset))
        .OrderByDescending(r => new Version(r.Tag.Substring(1)));
}

internal sealed class ReleaseFeed : IDisposable
{
    private const string Repo = "etnAtker/Bd2Vacuum";
    private readonly HttpClient client;
    private readonly Version loader;
    private readonly string game;

    public ReleaseFeed(string game, Version loader, HttpMessageHandler? handler = null)
    {
        this.game = game;
        this.loader = loader;
        client = handler == null ? new HttpClient() : new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Bd2Vacuum/" + loader);
        client.Timeout = TimeSpan.FromSeconds(25);
        client.MaxResponseContentBufferSize = Package.MaxBytes;
    }

    // 所有地址由固定仓库、三段版本和固定附件名组成，不使用远端清单中的下载地址。
    private static string Asset(string version, string name) =>
        $"https://github.com/{Repo}/releases/download/v{version}/{name}";

    private async Task<byte[]> Get(string uri, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("更新地址必须使用 HTTPS");
        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }

    public async Task<PackageManifest?> Check(PackageManifest? installed, CancellationToken token)
    {
        var releases = await Get($"https://api.github.com/repos/{Repo}/releases?per_page=100", token).ConfigureAwait(false);
        var needsLoader = false;
        foreach (var release in Release.Candidates(releases, installed))
        {
            var version = release.Tag.Substring(1);
            var data = await Get(Asset(version, Package.ManifestFile), token).ConfigureAwait(false);
            var manifest = PackageManifest.Parse(data, false);
            if (manifest.Version != version) throw new InvalidDataException("发布标签与清单不符");
            if (manifest.GameMvid != game) continue;
            if (new Version(manifest.MinimumLoaderVersion) > loader)
            {
                needsLoader = true;
                continue;
            }
            return manifest;
        }
        if (needsLoader) throw new InvalidDataException("请安装新版完整包");
        return null;
    }

    public async Task<byte[]> Download(PackageManifest expected, CancellationToken token)
    {
        var bytes = await Get(Asset(expected.Version, Package.Asset), token).ConfigureAwait(false);
        var m = Package.Read(bytes, false).Manifest;
        if (!m.Matches(expected) || m.GameMvid != game || new Version(m.MinimumLoaderVersion) > loader)
            throw new InvalidDataException("下载的业务包与所选更新不一致");
        return bytes;
    }

    public void Dispose() => client.Dispose();
}
