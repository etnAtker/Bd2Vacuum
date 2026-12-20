using System.IO.Compression;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;

namespace Bd2Vacuum.Loader;

[DataContract]
internal sealed class PackageManifest
{
    [DataMember(Name = "version")] public string Version = "";
    [DataMember(Name = "gameVersion")] public string GameVersion = "";
    [DataMember(Name = "gameMvid")] public string GameMvid = "";
    [DataMember(Name = "minimumLoaderVersion")] public string MinimumLoaderVersion = "";
    [DataMember(Name = "buildId")] public string BuildId = "";
    [DataMember(Name = "size")] public int Size = 0;
    [DataMember(Name = "sha256")] public string Sha256 = "";
    [DataMember(Name = "channel")] public string Channel = "";

    public const int MaxBytes = 16384;
    public bool Development => Channel == "dev";
    public string Label => Development ? $"{Version}+dev.{BuildId.Substring(0, 8)}" : Version;

    public bool AcceptsRelease(Version candidate)
    {
        var installed = new Version(Version);
        return Development ? candidate >= installed : candidate > installed;
    }

    public string? ReloadRejection(PackageManifest candidate)
    {
        if (candidate.Development && !Development) return "正式版切回开发版请退出游戏后部署";
        if (!candidate.Development && !AcceptsRelease(new Version(candidate.Version)))
            return Development ? "正式包版本低于当前开发版" : "正式版仅接受更高版本";
        if (candidate.Development && Sha256 == candidate.Sha256) return "已是当前构建";
        return null;
    }

    public static bool IsVersion(string value) => System.Version.TryParse(value, out var parsed) &&
        parsed.Build >= 0 && parsed.Revision == -1 && parsed.ToString() == value;

    public static PackageManifest Parse(byte[] json, bool? development)
    {
        if (json.Length > MaxBytes) throw new InvalidDataException("更新清单过大");
        var m = ReadJson<PackageManifest>(json);
        if (!IsVersion(m.Version) || !IsVersion(m.MinimumLoaderVersion) ||
            string.IsNullOrWhiteSpace(m.GameVersion) || m.GameVersion.Any(c => c < '0' || c > '9') ||
            !Guid.TryParseExact(m.GameMvid, "D", out _) || !Guid.TryParseExact(m.BuildId, "D", out _) ||
            m.Size <= 0 || m.Size > Package.MaxBytes || m.Sha256?.Length != 64 || !m.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("更新清单无效");
        if (m.Channel != "dev" && m.Channel != "release") throw new InvalidDataException("更新清单无效");
        if (development.HasValue && m.Development != development.Value) throw new InvalidDataException("业务包类型与当前版本不符");
        return m;
    }

    public bool Matches(PackageManifest other) => Channel == other.Channel && Version == other.Version &&
        GameVersion == other.GameVersion && GameMvid == other.GameMvid &&
        MinimumLoaderVersion == other.MinimumLoaderVersion && BuildId == other.BuildId &&
        Size == other.Size && Sha256 == other.Sha256;

    public static T ReadJson<T>(byte[] data) where T : class
    {
        using var input = new MemoryStream(data, false);
        return new DataContractJsonSerializer(typeof(T)).ReadObject(input) as T ?? throw new InvalidDataException("JSON 内容为空");
    }

    public byte[] Json()
    {
        using var buffer = new MemoryStream();
        new DataContractJsonSerializer(typeof(PackageManifest)).WriteObject(buffer, this);
        return buffer.ToArray();
    }
}

internal sealed class Package
{
    public const string Asset = "Bd2Vacuum.Runtime.zip", ManifestFile = "manifest.json", Dll = "Bd2Vacuum.Runtime.dll";
    public const int MaxBytes = 8 * 1024 * 1024;
    public PackageManifest Manifest { get; }
    public byte[] Image { get; }

    private Package(PackageManifest manifest, byte[] image) { Manifest = manifest; Image = image; }

    public static string Digest(byte[] data)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
    }

    public static byte[] Pack(PackageManifest manifest, byte[] image)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] bytes)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(bytes, 0, bytes.Length);
            }
            Add(ManifestFile, manifest.Json());
            Add(Dll, image);
        }
        return buffer.ToArray();
    }

    public static byte[] ReadBounded(Stream stream, int limit)
    {
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("数据超出大小限制");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    // 只按固定名称读取到内存，不向磁盘解压任何远端路径。
    public static Package Read(byte[] data, bool? development)
    {
        if (data.Length > MaxBytes) throw new InvalidDataException("业务包过大");
        using var buffer = new MemoryStream(data, false);
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        if (zip.Entries.Count != 2) throw new InvalidDataException("业务包目录无效");
        byte[] Entry(string name, int limit)
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException("业务包缺少 " + name);
            using var stream = entry.Open();
            return ReadBounded(stream, limit);
        }
        var manifest = PackageManifest.Parse(Entry(ManifestFile, PackageManifest.MaxBytes), development);
        var image = Entry(Dll, manifest.Size);
        if (image.Length != manifest.Size || Digest(image) != manifest.Sha256)
            throw new InvalidDataException("业务模块 SHA-256 不符");
        return new Package(manifest, image);
    }
}
