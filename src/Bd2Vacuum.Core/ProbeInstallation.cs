using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace Bd2Vacuum;

public sealed record GameProcess(int Id, string Name, string Directory)
{
    public string Label => $"{Name} · PID {Id}";
}

public static class ProbeInstallation
{
    public static string? ReadVersion(string file)
    {
        if (!File.Exists(file)) return null;
        using var pe = new PEReader(File.OpenRead(file));
        return pe.GetMetadataReader().GetAssemblyDefinition().Version.ToString(3);
    }

    public static GameProcess[] FindGames() => Process.GetProcessesByName("BrownDust II").Select(process =>
    {
        using (process)
            return new GameProcess(process.Id, process.ProcessName, Path.GetDirectoryName(process.MainModule?.FileName) ?? "");
    }).OrderBy(process => process.Id).ToArray();

    public static string InstallBepInEx(string gameDirectory, string packageDirectory)
    {
        var game = Path.GetFullPath(gameDirectory);
        if (Directory.Exists(Path.Combine(game, "BepInEx")) ||
            new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" }.Any(file => File.Exists(Path.Combine(game, file))))
            return "BepInEx 已存在，未执行安装。";
        if (!File.Exists(Path.Combine(game, "BrownDust II.exe"))) throw new FileNotFoundException("所选目录中没有 BrownDust II.exe");
        var source = Path.Combine(packageDirectory, "files");
        var plugins = Path.Combine("BepInEx", "plugins") + Path.DirectorySeparatorChar;
        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories)
            .Select(file => (Source: file, Relative: Path.GetRelativePath(source, file)))
            .Where(file => !file.Relative.StartsWith(plugins, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var file in files)
            if (File.Exists(Path.Combine(game, file.Relative)))
                return "安装目标已存在，未执行安装：" + file.Relative;
        foreach (var file in files)
        {
            var destination = Path.Combine(game, file.Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file.Source, destination);
        }
        var config = Path.Combine(game, "BepInEx/config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "BepInEx.cfg"), "[Chainloader]\nHideManagerGameObject = true\n", new UTF8Encoding(false));
        return "BepInEx 已安装。请继续安装探针。";
    }

    public static string InstallProbe(string gameDirectory, string packageDirectory)
    {
        var game = Path.GetFullPath(gameDirectory);
        if (!File.Exists(Path.Combine(game, "BepInEx/core/BepInEx.dll")))
            throw new InvalidOperationException("请先安装 BepInEx，再安装探针。");
        var assembly = Path.Combine(game, "BrownDust II_Data/Managed/Assembly-CSharp.dll");
        using var pe = new PEReader(File.OpenRead(assembly));
        var metadata = pe.GetMetadataReader();
        var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("D");
        var expected = File.ReadAllText(Path.Combine(packageDirectory, "game-mvid.txt")).Trim();
        if (mvid != expected) throw new InvalidOperationException("游戏版本与探针包不一致，请重新构建探针包");
        var plugin = Path.Combine("BepInEx", "plugins", "Bd2Vacuum");
        var source = Path.Combine(packageDirectory, "files", plugin);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(game, plugin, Path.GetRelativePath(source, file));
            if (File.Exists(destination) && SameFile(file, destination)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(destination)) File.Copy(destination, destination + ".bak", true);
            File.Copy(file, destination, true);
        }
        var config = Path.Combine(game, "BepInEx/config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "io.github.bd2vacuum.gameprobe.cfg"),
            "[Compatibility]\nExpectedModuleVersionId = " + expected + "\n", new UTF8Encoding(false));
        return "探针已安装。请完全退出并重启游戏，然后刷新进程并连接。";
    }
    private static bool SameFile(string first, string second) =>
        SHA256.HashData(File.ReadAllBytes(first)).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(second)));
}
