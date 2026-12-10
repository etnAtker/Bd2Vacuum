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
        Run(["msbuild", Path.Combine(root, "src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj"), "-nologo", "-getProperty:GameDirectory"], captureOutput: true);
    if (string.IsNullOrWhiteSpace(configuredGame))
        throw new ArgumentException("请复制 Directory.Build.local.props.example 为 Directory.Build.local.props 并填写 GameDirectory，或使用 --game-directory 指定游戏安装目录。");
    var game = Path.GetFullPath(configuredGame, root);
    var assembly = Path.Combine(game, "BrownDust II_Data/Managed/Assembly-CSharp.dll");
    using var pe = new PEReader(File.OpenRead(assembly));
    var metadata = pe.GetMetadataReader();
    var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D");
    var mainVersion = Run(["msbuild", Path.Combine(root, "src/Bd2Vacuum.Gui/Bd2Vacuum.Gui.csproj"), "-nologo", "-getProperty:Version"], captureOutput: true);
    var probeVersion = Run(["msbuild", Path.Combine(root, "src/Bd2Vacuum.GameProbe/Bd2Vacuum.GameProbe.csproj"), "-nologo", "-getProperty:Version"], captureOutput: true);
    var versions = mainVersion + "-" + probeVersion;
    var publish = outputArgument >= 0 ? Path.GetFullPath(args[outputArgument + 1], root) :
        agentBuild ? Path.Combine(root, "artifacts/builds", versions) : Path.Combine(root, "artifacts/publish", versions + "-" + target);
    Console.WriteLine("构建输出：" + publish);
    Run(["build", Path.Combine(root, "src/Bd2Vacuum.GameProbe"), "-c", "Release", "--verbosity", "quiet",
        "-p:GameDirectory=" + game, "-p:BepInExDirectory=" + unpacked]);
    if (args.Contains("--test")) Run(["run", "--project", Path.Combine(root, "tests/Bd2Vacuum.Tests"), "-c", "Release"]);
    Run(["publish", Path.Combine(root, "src/Bd2Vacuum.Gui"), "-c", "Release", "-r", target, "-p:PublishAot=true",
        "-p:RuntimeFrameworkVersion=10.0.15", "-p:OptimizationPreference=Size", "-p:DebugType=none",
        "--self-contained", "true", "-o", publish, "--verbosity", "minimal"]);
    var symbols = agentBuild ? Path.Combine(root, "artifacts/agent/symbols", versions + "-" + target) : Path.Combine(root, "artifacts/symbols");
    Directory.CreateDirectory(symbols);
    foreach (var file in Directory.GetFiles(publish, "*.pdb"))
        File.Move(file, Path.Combine(symbols, Path.GetFileName(file)), true);
    var package = Path.Combine(publish, "probe"); var files = Path.Combine(package, "files");
    foreach (var source in Directory.GetFiles(unpacked, "*", SearchOption.AllDirectories))
        Copy(source, Path.Combine(files, Path.GetRelativePath(unpacked, source)));
    Copy(Path.Combine(root, "src/Bd2Vacuum.GameProbe/bin/Release/netstandard2.1/Bd2Vacuum.GameProbe.dll"),
        Path.Combine(files, "BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll"));
    File.WriteAllText(Path.Combine(package, "game-mvid.txt"), mvid + "\n");
    Copy(Path.Combine(root, "THIRD_PARTY_NOTICES.md"), Path.Combine(publish, "THIRD_PARTY_NOTICES.md"));
    Copy(Path.Combine(root, "LICENSE"), Path.Combine(publish, "LICENSE"));
    Copy(Path.Combine(root, "LICENSE"), Path.Combine(files, "BepInEx/plugins/Bd2Vacuum/licenses/Bd2Vacuum-LICENSE.txt"));
    foreach (var source in Directory.GetFiles(Path.Combine(root, "licenses")))
    {
        Copy(source, Path.Combine(publish, "licenses", Path.GetFileName(source)));
        Copy(source, Path.Combine(files, "BepInEx/plugins/Bd2Vacuum/licenses", Path.GetFileName(source)));
    }
    var nuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget/packages");
    foreach (var component in new[] { ("skiasharp.nativeassets.win32", "3.119.4"), ("harfbuzzsharp.nativeassets.win32", "8.3.1.3"), ("avalonia.angle.windows.natives", "2.1.27548.20260419"), ("microsoft.netcore.app.runtime.win-x64", "10.0.15") })
        foreach (var source in Directory.GetFiles(Path.Combine(nuget, component.Item1, component.Item2)).Where(file =>
            Path.GetFileName(file).StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file).StartsWith("THIRD-PARTY-NOTICES", StringComparison.OrdinalIgnoreCase)))
            Copy(source, Path.Combine(publish, "licenses", component.Item1 + "-" + Path.GetFileName(source)));
    Console.WriteLine("发布完成：" + Path.Combine(publish, "Bd2Vacuum.exe"));
    Console.WriteLine("本工具只构建打包，不安装或操作游戏。");
}
catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }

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
