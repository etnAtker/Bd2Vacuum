using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

const string version = "5.4.23.6";
const string hash = "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755";
const string target = "win-x64";
var root = FindRoot();
try
{
    var agentBuild = args.Contains("--agent");
    var outputArgument = Array.IndexOf(args, "--output-directory");
    if (outputArgument >= 0 && outputArgument + 1 >= args.Length) throw new ArgumentException("--output-directory 缺少路径");
    if (agentBuild && outputArgument >= 0) throw new ArgumentException("--agent 使用固定构建目录，不能与 --output-directory 同用");
    if (agentBuild)
    {
        var temporary = Path.Combine(root, "artifacts/agent/tmp");
        Directory.CreateDirectory(temporary);
        Environment.SetEnvironmentVariable("TEMP", temporary);
        Environment.SetEnvironmentVariable("TMP", temporary);
    }
    var gameArgument = Array.IndexOf(args, "--game-directory");
    if (gameArgument >= 0 && gameArgument + 1 >= args.Length)
        throw new ArgumentException("--game-directory 缺少路径");
    var deps = Path.Combine(root, "artifacts/deps/bepinex-" + version);
    Directory.CreateDirectory(deps);
    var archive = Path.Combine(deps, "BepInEx_win_x64_" + version + ".zip");
    if (!File.Exists(archive))
    {
        using var http = new HttpClient(); http.DefaultRequestHeaders.UserAgent.ParseAdd("Bd2Vacuum.Build/0.1");
        await File.WriteAllBytesAsync(archive, await http.GetByteArrayAsync($"https://github.com/BepInEx/BepInEx/releases/download/v{version}/BepInEx_win_x64_{version}.zip"));
    }
    if (!Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archive))).Equals(hash, StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("BepInEx 包的 SHA-256 不符");
    var unpacked = Path.Combine(deps, "unpacked"); ZipFile.ExtractToDirectory(archive, unpacked, true);
    if (args.Contains("--prepare-dependencies"))
    {
        Console.WriteLine("BepInEx 编译依赖已准备：" + unpacked);
        Console.WriteLine("请配置 Directory.Build.local.props 中的 GameDirectory，然后重新加载 IDE 项目。");
        return;
    }
    var configuredGame = gameArgument >= 0 ? args[gameArgument + 1] :
        Run(["msbuild", Path.Combine(root, "src/Bd2Vacuum/Bd2Vacuum.csproj"), "-nologo", "-getProperty:GameDirectory"], captureOutput: true);
    if (string.IsNullOrWhiteSpace(configuredGame))
        throw new ArgumentException("请复制 Directory.Build.local.props.example 为 Directory.Build.local.props 并填写 GameDirectory，或使用 --game-directory 指定游戏安装目录。");
    var game = Path.GetFullPath(configuredGame, root);
    var assembly = Path.Combine(game, "BrownDust II_Data/Managed/Assembly-CSharp.dll");
    using var pe = new PEReader(File.OpenRead(assembly));
    var metadata = pe.GetMetadataReader();
    var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D");
    var project = Path.Combine(root, "src/Bd2Vacuum/Bd2Vacuum.csproj");
    var pluginVersion = Run(["msbuild", project, "-nologo", "-getProperty:Version"], captureOutput: true);
    var publish = outputArgument >= 0 ? Path.GetFullPath(args[outputArgument + 1], root) :
        agentBuild ? Path.Combine(root, "artifacts/builds", pluginVersion) : Path.Combine(root, "artifacts/publish", pluginVersion + "-" + target);
    Console.WriteLine("构建输出：" + publish);
    Run(["build", project, "-c", "Release", "--verbosity", "quiet", "-p:GameDirectory=" + game,
        "-p:BepInExDirectory=" + unpacked, "-p:GameMvid=" + mvid]);
    if (args.Contains("--test")) Run(["run", "--project", Path.Combine(root, "tests/Bd2Vacuum.Tests"), "-c", "Release",
        "-p:PluginAssembly=" + Path.Combine(root, "src/Bd2Vacuum/bin/Release/netstandard2.1/Bd2Vacuum.dll")]);
    var folder = Path.Combine(publish, "BepInEx/plugins/Bd2Vacuum");
    var dll = Path.Combine(folder, "Bd2Vacuum.dll");
    var output = Path.Combine(root, "src/Bd2Vacuum/bin/Release/netstandard2.1");
    Copy(Path.Combine(output, "Bd2Vacuum.dll"), dll);
    if (agentBuild) Copy(Path.Combine(output, "Bd2Vacuum.pdb"), Path.Combine(root, "artifacts/agent/symbols", pluginVersion, "Bd2Vacuum.pdb"));
    Copy(Path.Combine(root, "THIRD_PARTY_NOTICES.md"), Path.Combine(folder, "THIRD_PARTY_NOTICES.md"));
    Copy(Path.Combine(root, "LICENSE"), Path.Combine(folder, "LICENSE"));
    foreach (var source in Directory.GetFiles(Path.Combine(root, "licenses")))
        Copy(source, Path.Combine(folder, "licenses", Path.GetFileName(source)));
    File.WriteAllText(Path.Combine(folder, "game-mvid.txt"), mvid + "\n");
    Verify(dll, pluginVersion, mvid);
    // 初装包独立放置，已有 BepInEx 时只更新插件目录。
    Copy(archive, Path.Combine(publish, Path.GetFileName(archive)));
    Console.WriteLine($"已核对插件 {pluginVersion} 和游戏 MVID {mvid}，发行文件 {dll}");
}
catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }

static void Verify(string file, string version, string mvid)
{
    using var dll = new PEReader(File.OpenRead(file));
    var metadata = dll.GetMetadataReader();
    if (metadata.GetAssemblyDefinition().Version.ToString(3) != version)
        throw new InvalidDataException("插件程序集版本不符");
    var types = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).ToArray();
    var info = types.Single(t => metadata.GetString(t.Name) == "PluginInfo");
    var field = info.GetFields().Select(metadata.GetFieldDefinition).Single(f => metadata.GetString(f.Name) == "GameMvid");
    var bytes = metadata.GetBlobBytes(metadata.GetConstant(field.GetDefaultValue()).Value);
    if (System.Text.Encoding.Unicode.GetString(bytes) != mvid)
        throw new InvalidDataException("插件内嵌的游戏 MVID 不符");
    var plugin = types.Single(t => metadata.GetString(t.Name) == "Plugin");
    var attribute = plugin.GetCustomAttributes().Select(metadata.GetCustomAttribute).Single(a =>
        a.Constructor.Kind == HandleKind.MemberReference &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)metadata.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent).Name) == "BepInPlugin");
    var data = metadata.GetBlobReader(attribute.Value);
    if (data.ReadUInt16() != 1 || data.ReadSerializedString() != "io.github.bd2vacuum" ||
        data.ReadSerializedString() != "棕色吸尘器" || data.ReadSerializedString() != version)
        throw new InvalidDataException("BepInEx 插件标识或版本不符");
}

static string FindRoot()
{
    for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        if (File.Exists(Path.Combine(directory.FullName, "Bd2Vacuum.slnx"))) return directory.FullName;
    throw new DirectoryNotFoundException("未找到项目根目录");
}
static string Run(string[] arguments, bool captureOutput = false)
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = captureOutput, WorkingDirectory = FindRoot() };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 dotnet");
    var output = captureOutput ? process.StandardOutput.ReadToEnd() : "";
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException("构建或测试失败：" + process.ExitCode);
    return output.Trim();
}
static void Copy(string source, string destination)
{
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(source, destination, true);
}
