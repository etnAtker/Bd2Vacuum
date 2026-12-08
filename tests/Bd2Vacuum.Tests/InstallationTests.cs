using System.Security.Cryptography;
using Bd2Vacuum;

internal static class InstallationTests
{
    private const string Plugin = "BepInEx/plugins/Bd2Vacuum";
    private const string Config = "BepInEx/config/io.github.bd2vacuum.gameprobe.cfg";

    public static void Run(Action<string, Action> check)
    {
        check("首次安装 BepInEx 不安装探针，再次安装不写文件", () =>
        {
            var fixture = new Fixture();
            ProbeInstallation.InstallBepInEx(fixture.Game, fixture.Package);
            Assert(File.ReadAllText(Path.Combine(fixture.Game, "BepInEx/core/BepInEx.dll")) == "loader-core", "加载器未安装");
            Assert(File.Exists(Path.Combine(fixture.Game, "winhttp.dll")), "引导文件未安装");
            Assert(File.ReadAllText(Path.Combine(fixture.Game, "BepInEx/config/BepInEx.cfg")).Contains("HideManagerGameObject = true"), "首次安装配置缺失");
            Assert(!Directory.Exists(Path.Combine(fixture.Game, "BepInEx/plugins")) && !File.Exists(Path.Combine(fixture.Game, Config)), "安装加载器时写入了探针");
            var before = Snapshot(fixture.Game);
            Assert(ProbeInstallation.InstallBepInEx(fixture.Game, fixture.Package) == "BepInEx 已存在，未执行安装。", "重复安装提示不正确");
            Unchanged(before, Snapshot(fixture.Game));
        });
        check("已有 BepInEx 目录时不读取安装包或补齐文件", () =>
        {
            var fixture = new Fixture();
            Directory.CreateDirectory(Path.Combine(fixture.Game, "BepInEx"));
            var before = Snapshot(fixture.Game);
            Assert(ProbeInstallation.InstallBepInEx(fixture.Game, Path.Combine(fixture.Root, "missing-package")) == "BepInEx 已存在，未执行安装。", "已有目录仍尝试安装");
            Unchanged(before, Snapshot(fixture.Game));
            Assert(!File.Exists(Path.Combine(fixture.Game, "BepInEx/core/BepInEx.dll")), "已有目录被补齐");
        });
        check("已有加载器引导文件时不覆盖或创建 BepInEx 目录", () =>
        {
            foreach (var marker in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
            {
                var fixture = new Fixture(); fixture.PutGame(marker, "existing-bootstrap");
                var before = Snapshot(fixture.Game);
                Assert(ProbeInstallation.InstallBepInEx(fixture.Game, fixture.Package) == "BepInEx 已存在，未执行安装。", "已有引导文件仍尝试安装");
                Unchanged(before, Snapshot(fixture.Game));
                Assert(!Directory.Exists(Path.Combine(fixture.Game, "BepInEx")), "已有引导文件时创建了目录");
            }
        });
        check("未安装加载器时拒绝安装探针且不写文件", () =>
        {
            var fixture = new Fixture(); var before = Snapshot(fixture.Game);
            var rejected = false;
            try { ProbeInstallation.InstallProbe(fixture.Game, fixture.Package); }
            catch (InvalidOperationException error) { rejected = error.Message.Contains("请先安装 BepInEx"); }
            Assert(rejected, "未提示先安装加载器"); Unchanged(before, Snapshot(fixture.Game));
        });
        check("探针安装与重装只更新自身目录和配置", () =>
        {
            var fixture = new Fixture();
            fixture.PutGame("BepInEx/core/BepInEx.dll", "existing-loader");
            fixture.PutGame("winhttp.dll", "existing-bootstrap");
            fixture.PutGame("BepInEx/config/BepInEx.cfg", "[Chainloader]\nHideManagerGameObject = false\n");
            fixture.PutGame("BepInEx/plugins/Other/Other.dll", "other-plugin");
            fixture.PutGame("BepInEx/plugins/Bd2PcRoutines.GameProbe/Bd2PcRoutines.GameProbe.dll", "legacy-probe");
            fixture.PutGame(Plugin + "/Bd2Vacuum.GameProbe.dll", "old-probe");
            var before = OutsideProbe(Snapshot(fixture.Game));
            ProbeInstallation.InstallProbe(fixture.Game, fixture.Package);
            Assert(File.ReadAllText(Path.Combine(fixture.Game, Plugin, "Bd2Vacuum.GameProbe.dll")) == "new-probe", "探针未更新");
            Assert(File.ReadAllText(Path.Combine(fixture.Game, Plugin, "Bd2Vacuum.GameProbe.dll.bak")) == "old-probe", "原探针未备份");
            Assert(File.ReadAllText(Path.Combine(fixture.Game, Config)).Contains(typeof(ProbeInstallation).Module.ModuleVersionId.ToString("D")), "自身兼容配置未更新");
            Unchanged(before, OutsideProbe(Snapshot(fixture.Game)));
            ProbeInstallation.InstallProbe(fixture.Game, fixture.Package);
            Assert(File.ReadAllText(Path.Combine(fixture.Game, Plugin, "Bd2Vacuum.GameProbe.dll.bak")) == "old-probe", "同版本重装覆盖了备份");
            Unchanged(before, OutsideProbe(Snapshot(fixture.Game)));
        });
        check("游戏程序集不匹配时拒绝更新探针且不写文件", () =>
        {
            var fixture = new Fixture(); fixture.PutGame("BepInEx/core/BepInEx.dll", "existing-loader");
            File.WriteAllText(Path.Combine(fixture.Package, "game-mvid.txt"), Guid.NewGuid().ToString("D"));
            var before = Snapshot(fixture.Game); var rejected = false;
            try { ProbeInstallation.InstallProbe(fixture.Game, fixture.Package); }
            catch (InvalidOperationException error) { rejected = error.Message.Contains("游戏版本与探针包不一致"); }
            Assert(rejected, "未拒绝不匹配的游戏程序集"); Unchanged(before, Snapshot(fixture.Game));
        });
    }

    private static Dictionary<string, (string Hash, long Modified)> Snapshot(string directory) =>
        Directory.GetFiles(directory, "*", SearchOption.AllDirectories).ToDictionary(
            file => Path.GetRelativePath(directory, file).Replace('\\', '/'),
            file => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))), File.GetLastWriteTimeUtc(file).Ticks));
    private static Dictionary<string, (string Hash, long Modified)> OutsideProbe(Dictionary<string, (string Hash, long Modified)> files) =>
        files.Where(file => !file.Key.StartsWith(Plugin + "/", StringComparison.Ordinal) && file.Key != Config)
            .ToDictionary(file => file.Key, file => file.Value);
    private static void Unchanged(Dictionary<string, (string Hash, long Modified)> before, Dictionary<string, (string Hash, long Modified)> after) =>
        Assert(before.Count == after.Count && before.All(file => after.TryGetValue(file.Key, out var value) && value == file.Value), "文件内容、路径或修改时间发生变化");
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class Fixture
    {
        public string Root { get; }
        public string Game => Path.Combine(Root, "game");
        public string Package => Path.Combine(Root, "package");
        public Fixture()
        {
            var repository = new DirectoryInfo(AppContext.BaseDirectory);
            while (repository != null && !File.Exists(Path.Combine(repository.FullName, "Bd2Vacuum.slnx"))) repository = repository.Parent;
            Root = Path.Combine(repository!.FullName, "artifacts/installation-tests", Guid.NewGuid().ToString("N"));
            PutGame("BrownDust II.exe", "fixture-game-marker");
            var assembly = Path.Combine(Game, "BrownDust II_Data/Managed/Assembly-CSharp.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(assembly)!);
            File.Copy(typeof(ProbeInstallation).Assembly.Location, assembly);
            Put(Path.Combine(Package, "game-mvid.txt"), typeof(ProbeInstallation).Module.ModuleVersionId.ToString("D") + "\n");
            PutPackage("winhttp.dll", "loader-bootstrap");
            PutPackage("doorstop_config.ini", "loader-config");
            PutPackage(".doorstop_version", "loader-version");
            PutPackage("BepInEx/core/BepInEx.dll", "loader-core");
            PutPackage(Plugin + "/Bd2Vacuum.GameProbe.dll", "new-probe");
            PutPackage(Plugin + "/licenses/license.txt", "probe-license");
        }
        public void PutGame(string path, string content) => Put(Path.Combine(Game, path), content);
        private void PutPackage(string path, string content) => Put(Path.Combine(Package, "files", path), content);
        private static void Put(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, content);
        }
    }
}
