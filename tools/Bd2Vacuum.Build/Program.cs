using Bd2Vacuum.Loader;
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
    bool release = args.Contains("--release"), deploy = args.Contains("--deploy");
    if (release && args.Contains("--dev")) throw new ArgumentException("--release 不能与 --dev 同用");
    if (deploy && !release && !args.Contains("--dev"))
        throw new ArgumentException("本地部署请指定 --dev --deploy 或 --release --deploy");
    var agentBuild = args.Contains("--agent");
    var probe = args.Contains("--battle-probe");
    if (probe && (release || !agentBuild || !args.Contains("--dev")))
        throw new ArgumentException("--battle-probe 仅供 --agent --dev 采样");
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
    var archiveBytes = File.ReadAllBytes(archive);
    if (!Convert.ToHexString(SHA256.HashData(archiveBytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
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
    var loaderProject = Path.Combine(root, "src/Bd2Vacuum.Loader/Bd2Vacuum.Loader.csproj");
    string Property(string file, string key) => Run(["msbuild", file, "-nologo", "-getProperty:" + key], captureOutput: true);
    var pluginVersion = Property(project, "Version");
    var minimumLoaderVersion = Property(project, "MinimumLoaderVersion");
    if (!PackageManifest.IsVersion(minimumLoaderVersion))
        throw new InvalidDataException("业务项目必须指定三段数字版本的 MinimumLoaderVersion");
    var loaderVersion = Property(loaderProject, "Version");
    var gameVersion = Property(project, "GameVersion");
    var kind = release ? "release" : "dev";
    var publish = outputArgument >= 0 ? Path.GetFullPath(args[outputArgument + 1], root) :
        agentBuild ? Path.Combine(root, "artifacts/builds", pluginVersion, kind) :
        Path.Combine(root, "artifacts/publish", pluginVersion + "-" + target, kind);
    Console.WriteLine("构建输出：" + publish);
    Run(["build", project, "-c", "Release", "--verbosity", "quiet", "-p:GameDirectory=" + game,
        "-p:BepInExDirectory=" + unpacked, "-p:GameMvid=" + mvid,
        "-p:BattleProbeDirectory=" + (probe ? Path.Combine(root, "artifacts/agent/battle") : "")]);
    var runtime = Path.Combine(root, "src/Bd2Vacuum/bin/Release/netstandard2.1", Package.Dll);
    var loader = Path.Combine(root, "src/Bd2Vacuum.Loader/bin/Release/netstandard2.1/Bd2Vacuum.dll");
    var bundledLoader = ReadLoaderVersion(loader);
    if (bundledLoader != new Version(loaderVersion))
        throw new InvalidDataException("加载器版本与项目不符");
    var image = File.ReadAllBytes(runtime);
    var manifest = new PackageManifest
    {
        Version = pluginVersion, Channel = kind, GameMvid = mvid, GameVersion = gameVersion,
        MinimumLoaderVersion = minimumLoaderVersion,
        BuildId = VerifyRuntime(image, pluginVersion, mvid), Size = image.Length, Sha256 = Package.Digest(image)
    };
    if (!manifest.SupportsLoader(bundledLoader))
        throw new InvalidDataException($"随包加载器 {bundledLoader} 低于业务项目要求的 MinimumLoaderVersion {minimumLoaderVersion}");
    var package = Package.Pack(manifest, image);
    Package.Read(package, !release);
    if (args.Contains("--test") || deploy || release)
        Run(["run", "--project", Path.Combine(root, "tests/Bd2Vacuum.Tests"), "-c", "Release",
            "-p:BepInExDirectory=" + unpacked, "-p:PluginAssembly=" + runtime, "-p:LoaderAssembly=" + loader]);
    var folder = Path.Combine(publish, "BepInEx/plugins/Bd2Vacuum");
    var store = new PackageStore(Path.Combine(publish, "BepInEx/Bd2Vacuum"));
    var files = new List<string> { "Bd2Vacuum.dll", "THIRD_PARTY_NOTICES.md", "LICENSE" };
    files.AddRange(Directory.GetFiles(Path.Combine(root, "licenses")).Select(f => Path.Combine("licenses", Path.GetFileName(f))));
    foreach (var file in files)
        Copy(file == "Bd2Vacuum.dll" ? loader : Path.Combine(root, file), Path.Combine(folder, file));
    PackageStore.Put(store.Current, package);
    if (agentBuild)
    {
        var symbols = Path.Combine(root, "artifacts/agent/symbols", pluginVersion, manifest.BuildId);
        foreach (var path in new[] { runtime, loader })
            Copy(Path.ChangeExtension(path, ".pdb"), Path.Combine(symbols, Path.GetFileNameWithoutExtension(path) + ".pdb"));
    }
    var bepZip = Path.Combine(publish, Path.GetFileName(archive));
    using (var output = new MemoryStream())
    {
        output.Write(archiveBytes);
        output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
            zip.CreateEntryFromFile(Path.Combine(root, "tools/Bd2Vacuum.Build/BepInEx.cfg"), "BepInEx/config/BepInEx.cfg");
        PackageStore.Put(bepZip, output.ToArray());
    }
    if (release)
    {
        PackageStore.Put(Path.Combine(publish, Package.ManifestFile), manifest.Json());
        PackageStore.Put(Path.Combine(publish, Package.Asset), package);
        // 仅打包明确列出的文件，不递归收录输出目录中的其他文件。
        var full = Path.Combine(publish, $"Bd2Vacuum-{pluginVersion}.zip");
        using var zip = new ZipArchive(File.Create(full), ZipArchiveMode.Create);
        foreach (var file in files.Select(f => Path.Combine(folder, f)).Append(store.Current).Append(bepZip))
            zip.CreateEntryFromFile(file, Path.GetRelativePath(publish, file).Replace('\\', '/'));
    }
    Console.WriteLine($"已核对加载器 {loaderVersion}（业务包最低要求 {minimumLoaderVersion}）、业务模块 {manifest.Label} 和游戏 MVID {mvid}");
    if (deploy) Deploy(game, folder, files, package, manifest);
}
catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }

static void Deploy(string game, string folder, List<string> files, byte[] package, PackageManifest update)
{
    var bep = Path.Combine(game, "BepInEx");
    if (!File.Exists(Path.Combine(bep, "core/BepInEx.dll")) || !File.Exists(Path.Combine(game, "winhttp.dll")))
        throw new FileNotFoundException("请先安装 BepInEx");
    var plugins = Path.Combine(bep, "plugins");
    var target = Path.Combine(plugins, "Bd2Vacuum");
    var dll = Path.Combine(target, "Bd2Vacuum.dll");
    if (Directory.Exists(plugins) && Directory.EnumerateFiles(plugins, "Bd2Vacuum.dll", SearchOption.AllDirectories)
        .Any(file => !string.Equals(file, dll, StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("plugins 下存在另一份 Bd2Vacuum.dll");
    var store = new PackageStore(Path.Combine(bep, "Bd2Vacuum"));
    Version? installed = null;
    if (File.Exists(dll))
    {
        try { installed = ReadLoaderVersion(dll); }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidDataException or InvalidOperationException)
        {
            Console.WriteLine("已安装的加载器无效：" + ex.Message);
        }
    }
    if (installed == null || !update.SupportsLoader(installed))
    {
        if (Process.GetProcessesByName("BrownDust II").Length != 0)
        {
            var reason = installed == null ? "未找到有效加载器" : $"当前加载器 {installed}";
            throw new InvalidOperationException($"{reason}，业务包要求加载器 {update.MinimumLoaderVersion} 或更高版本，请退出游戏后重新部署");
        }
        var shell = File.ReadAllBytes(Path.Combine(folder, "Bd2Vacuum.dll"));
        if (File.Exists(dll))
            PackageStore.Put(Path.Combine(store.Root, "previous-loader.dll"), File.ReadAllBytes(dll));
        foreach (var file in files.Where(f => f != "Bd2Vacuum.dll"))
            Copy(Path.Combine(folder, file), Path.Combine(target, file));
        PackageStore.Put(dll, shell);
    }
    else Console.WriteLine($"复用已安装的加载器 {installed}");
    var running = Process.GetProcessesByName("BrownDust II").Length != 0;
    if (File.Exists(store.Current))
    {
        PackageManifest? current = null;
        try { current = store.Read(store.Current).Manifest; }
        catch (InvalidDataException ex) { Console.WriteLine("当前包无效：" + ex.Message); }
        if (current?.Matches(update) == true && !File.Exists(store.Pending))
        {
            Console.WriteLine("已安装同一构建：" + update.Label);
            return;
        }
        if (running && current?.ReloadRejection(update) is { } reason)
            throw new InvalidOperationException(reason);
    }
    var label = (update.Development ? "开发包 " : "正式包 ") + update.Label;
    PackageStore.Put(store.Pending, package);
    if (running)
    {
        Console.WriteLine(label + " 已就绪，等待游戏内空闲重载：" + store.Pending);
    }
    else
    {
        store.Claim();
        store.Commit();
        Console.WriteLine(label + " 已安装：" + store.Current);
    }
}

static string VerifyRuntime(byte[] image, string version, string mvid)
{
    using var dll = new PEReader(new MemoryStream(image, false));
    var metadata = dll.GetMetadataReader();
    if (metadata.GetAssemblyDefinition().Version.ToString(3) != version)
        throw new InvalidDataException("业务程序集版本不符");
    if (Constant(metadata, "PluginInfo", "GameMvid") != mvid || Constant(metadata, "PluginInfo", "Version") != version)
        throw new InvalidDataException("业务模块版本或内嵌的游戏 MVID 不符");
    return metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D");
}

static string Constant(MetadataReader metadata, string type, string name)
{
    var info = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition).Single(t => metadata.GetString(t.Name) == type);
    var field = info.GetFields().Select(metadata.GetFieldDefinition).Single(f => metadata.GetString(f.Name) == name);
    return System.Text.Encoding.Unicode.GetString(metadata.GetBlobBytes(metadata.GetConstant(field.GetDefaultValue()).Value));
}

static Version ReadLoaderVersion(string file)
{
    using var dll = new PEReader(File.OpenRead(file));
    var metadata = dll.GetMetadataReader();
    var version = metadata.GetAssemblyDefinition().Version.ToString(3);
    if (metadata.AssemblyReferences.Select(metadata.GetAssemblyReference).Any(r => metadata.GetString(r.Name) == "Assembly-CSharp"))
        throw new InvalidDataException("加载器依赖不符");
    var types = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition);
    var plugin = types.Single(t => metadata.GetString(t.Name) == "Loader");
    var attribute = plugin.GetCustomAttributes().Select(metadata.GetCustomAttribute).Single(a =>
        a.Constructor.Kind == HandleKind.MemberReference &&
        metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)metadata.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent).Name) == "BepInPlugin");
    var data = metadata.GetBlobReader(attribute.Value);
    if (data.ReadUInt16() != 1 || data.ReadSerializedString() != "io.github.bd2vacuum" ||
        data.ReadSerializedString() != "棕色吸尘器" || data.ReadSerializedString() != version)
        throw new InvalidDataException("BepInEx 插件标识或版本不符");
    return new Version(version);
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
