using System.Text;
using Bd2Vacuum;
using Bd2Vacuum.Loader;

internal static class UpdateTests
{
    private const string Game = "9fe3cfc7-b92c-4ad3-aeb0-1f9ebfe2be93";
    private static readonly Version LoaderVersion = new(1, 0, 1);

    public static void Run(Action<string, Action> check)
    {
#if TEST_PACKAGE
        check("真实业务程序集可在同一进程重复加载，副本身份不同，构建标识不变", () =>
        {
            var original = typeof(TaskRunner).Assembly;
            var bytes = File.ReadAllBytes(original.Location);
            var manifest = Describe(bytes, PluginInfo.Version, PluginInfo.GameMvid);
            manifest.BuildId = original.ManifestModule.ModuleVersionId.ToString("D");
            var package = Package.Read(Package.Pack(manifest, bytes), true);
            var a = System.Reflection.Assembly.Load(ModuleImage.Prepare(package));
            var b = System.Reflection.Assembly.Load(ModuleImage.Prepare(package));
            Assert(a.GetName().Name != b.GetName().Name && a.ManifestModule.ModuleVersionId == b.ManifestModule.ModuleVersionId &&
                a.ManifestModule.ModuleVersionId == original.ManifestModule.ModuleVersionId);
            manifest.GameMvid = Game;
            Reject(() => ModuleImage.Prepare(Package.Read(Package.Pack(manifest, bytes), true)));
        });
#endif
        check("开发构建标识使用 MVID 前八位，不改变三段业务版本", () =>
        {
            var manifest = Describe([1], "0.8.0");
            manifest.BuildId = "0123abcd-1234-5678-9abc-0123456789ab";
            Assert(manifest.Label == "0.8.0+dev.0123abcd" && manifest.Version == "0.8.0");
        });

        check("关闭后台计算时等待已取消的工作退出", () =>
        {
            using var work = new BackgroundWork<string>();
            using var started = new ManualResetEventSlim();
            using var finish = new ManualResetEventSlim();
            work.Get("a", token =>
            {
                started.Set();
                finish.Wait(TimeSpan.FromSeconds(5));
                token.ThrowIfCancellationRequested();
                return "a";
            });
            Assert(started.Wait(TimeSpan.FromSeconds(3)));
            work.Dispose();
            var drain = work.Drain();
            try { Assert(!drain.IsCompleted); }
            finally { finish.Set(); }
            Assert(drain.Wait(TimeSpan.FromSeconds(3)));
        });

        check("开发包与正式包按清单最低版本复用加载器", () =>
        {
            foreach (var dev in new[] { true, false })
            {
                var manifest = Describe([1], development: dev);
                var package = Package.Read(Package.Pack(manifest, [1]), dev);
                Assert(package.Manifest.MinimumLoaderVersion == "1.0.0" &&
                    package.Manifest.SupportsLoader(new(1, 0, 0)) && package.Manifest.SupportsLoader(LoaderVersion));
                manifest.MinimumLoaderVersion = "1.0.1";
                Assert(!package.Manifest.Matches(manifest) && !manifest.SupportsLoader(new(1, 0, 0)) &&
                    manifest.SupportsLoader(LoaderVersion) && manifest.SupportsLoader(new(1, 0, 2)));
                foreach (var invalid in new[] { "", "1.0", "1.0.0.0", "1.0.0-dev" })
                {
                    manifest.MinimumLoaderVersion = invalid;
                    Reject(() => PackageManifest.Parse(manifest.Json(), dev));
                }
            }
        });

        check("指定通道时严格验包，本地读取也拒绝未知通道和错误摘要", () =>
        {
            var bytes = new byte[] { 1, 2, 3 };
            var dev = Describe(bytes);
            var release = Describe(bytes, development: false);
            Assert(Package.Read(Package.Pack(dev, bytes), true).Manifest.Label ==
                "1.0.0+dev." + dev.BuildId.Substring(0, 8));
            Assert(Package.Read(Package.Pack(release, bytes), false).Manifest.Label == release.Version);
            Reject(() => Package.Read(Package.Pack(dev, bytes), false));
            Reject(() => Package.Read(Package.Pack(release, bytes), true));
            Reject(() => Package.Read(Package.Pack(dev, new byte[] { 1, 2, 4 }), true));
            var invalid = Describe(bytes);
            invalid.Channel = "";
            Reject(() => PackageManifest.Parse(invalid.Json(), null));
            invalid.Channel = "unknown";
            Reject(() => PackageManifest.Parse(invalid.Json(), null));
        });

        check("开发包限制解压大小且拒绝非法版本和损坏文件", () =>
        {
            Assert(!PackageManifest.IsVersion("0.1.2-rc") && !PackageManifest.IsVersion("1.2") &&
                !PackageManifest.IsVersion("1.2.3.4") && PackageManifest.IsVersion("1.10.0"));
            using var over = new MemoryStream(new byte[11]);
            Reject(() => Package.ReadBounded(over, 10));
            Reject(() => Package.Read(new byte[] { 0 }, true));
        });

        check("空闲后跨帧切换，等待后台退出并保持窗口状态，重复部署不重载", () => InStore(store =>
        {
            var retired = new TaskCompletionSource();
            var first = new Session { Ready = false, Drain = retired.Task };
            var second = new Session();
            var sw = Controller(store, p => p.Image[0] == 1 ? first : second);
            sw.Start(0);
            Stage(store, 2);
            sw.Step(1, true);
            Assert(sw.Active == first && !first.Disposed && File.Exists(store.Pending));
            first.Ready = true;
            sw.Step(2, true);
            Assert(sw.Switching && sw.Active == null && first.Disposed && !second.Started);
            Stage(store, 3);
            sw.Step(3, false);
            Assert(!second.Started);
            retired.SetResult();
            sw.Step(4, false);
            Assert(sw.Active == second && second.SavedTab == 3 && store.Read(store.Current, true).Image[0] == 2 &&
                store.Read(store.Backup, true).Image[0] == 1 && store.Read(store.Pending, true).Image[0] == 3);
            Stage(store, 2);
            sw.Step(5, true);
            Assert(sw.Active == second && !second.Disposed && !File.Exists(store.Pending));
        }));

        check("候选初始化失败先清理再恢复原模块，当前包不变", () => InStore(store =>
        {
            var bad = new Session { Fail = true };
            var sw = Controller(store, p => p.Image[0] == 2 ? bad : new Session());
            sw.Start(0);
            var first = sw.Active;
            Stage(store, 2);
            sw.Step(1, true);
            sw.Step(2, false);
            Assert(bad.Disposed && sw.Active == null);
            sw.Step(3, false);
            Assert(sw.Active != null && sw.Active != first && store.Read(store.Current, true).Image[0] == 1);
        }));

        check("旧模块清理超时禁止接管，保留已确认版本", () => InStore(store =>
        {
            var sw = Controller(store, _ => new Session { Drain = new TaskCompletionSource().Task });
            sw.Start(0);
            Stage(store, 2);
            sw.Step(1, true);
            sw.Step(12, false);
            Assert(sw.Blocked && sw.Active == null && store.Read(store.Current, true).Image[0] == 1);
        }));

        check("停用后重新启用须等待清理完成，保留面板且不重复退出", () => InStore(store =>
        {
            var retired = new TaskCompletionSource();
            var first = new Session { Drain = retired.Task };
            var second = new Session();
            var created = 0;
            var sw = Controller(store, _ => ++created == 1 ? first : second);
            sw.Start(0);
            sw.Stop(1);
            sw.Stop(2);
            sw.Start(2);
            sw.Step(2, true);
            Assert(created == 1 && first.Disposed && sw.Active == null && sw.Stopped && sw.Switching);
            retired.SetResult();
            sw.Step(3, false);
            Assert(sw.Stopped && !sw.Switching && sw.Active == null);
            sw.Start(4);
            Assert(created == 2 && sw.Active == second && second.SavedTab == 3 && !sw.Stopped);
        }));

        check("切换中停用不再启动候选，清理完成前不能重新启用", () => InStore(store =>
        {
            var retired = new TaskCompletionSource();
            var created = 0;
            var sw = Controller(store, _ =>
            {
                created++;
                return new Session { Drain = retired.Task };
            });
            sw.Start(0);
            Stage(store, 2);
            sw.Step(1, true);
            sw.Stop(2);
            sw.Start(2);
            Assert(created == 1 && sw.Stopped && sw.Switching);
            retired.SetResult();
            sw.Step(3, true);
            Assert(created == 1 && sw.Active == null && store.Read(store.Current, true).Image[0] == 1);
            sw.Start(4);
            Assert(created == 2 && sw.Installed?.Version == "1.0.1");
        }));

        check("停用清理失败或超时后重新启用仍须重启游戏", () => InStore(store =>
        {
            foreach (var timeout in new[] { false, true })
            {
                var retired = new TaskCompletionSource();
                var created = 0;
                var sw = Controller(store, _ =>
                {
                    created++;
                    return new Session { Drain = retired.Task };
                });
                sw.Start(0);
                sw.Stop(1);
                if (!timeout) retired.SetException(new InvalidOperationException("清理失败"));
                sw.Step(12, false);
                if (timeout) retired.SetResult();
                sw.Start(13);
                Assert(created == 1 && sw.Blocked && sw.Active == null);
            }
        }));

        check("停用时同步清理异常不能通过重新启用绕过", () => InStore(store =>
        {
            var created = 0;
            var sw = Controller(store, _ =>
            {
                created++;
                return new Session { FailShutdown = true };
            });
            sw.Start(0);
            sw.Stop(1);
            sw.Stop(2);
            sw.Start(2);
            Assert(created == 1 && sw.Blocked && sw.Active == null);
        }));

        check("当前包损坏时只恢复与游戏兼容的备份", () => InStore(store =>
        {
            File.Copy(store.Current, store.Backup);
            PackageStore.Put(store.Current, [0]);
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            Assert(sw.Active is Session { Started: true } && sw.Installed?.Version == "1.0.1");
            sw.Stop(0);
            PackageStore.Put(store.Current, [0]);
            Stage(store, 3, Guid.NewGuid().ToString("D"));
            File.Move(store.Pending, store.Backup, true);
            sw = Controller(store, _ => new Session());
            sw.Start(1);
            Assert(sw.Active == null && !sw.Blocked);
        }));

        check("备份恢复成功写回当前包，后续更新仍保留有效备份", () => InStore(store =>
        {
            var backup = File.ReadAllBytes(store.Current);
            PackageStore.Put(store.Backup, backup);
            PackageStore.Put(store.Current, [0]);
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            Assert(sw.Active != null && store.Read(store.Current, true).Image[0] == 1 &&
                File.ReadAllBytes(store.Backup).SequenceEqual(backup));
            sw.Stop(1);
            sw.Step(2, false);
            sw.Start(3);
            Assert(sw.Active != null && sw.Status == "");
            Stage(store, 2);
            sw.Step(4, true);
            sw.Step(5, false);
            Assert(store.Read(store.Current, true).Image[0] == 2 && store.Read(store.Backup, true).Image[0] == 1);
        }));

        check("当前包初始化失败时恢复备份并写回，备份初始化失败不改磁盘", () => InStore(store =>
        {
            File.Copy(store.Current, store.Backup);
            Stage(store, 2);
            store.Claim();
            File.Move(store.Applying, store.Current, true);
            var sw = Controller(store, p => new Session { Fail = p.Image[0] == 2 });
            sw.Start(0);
            Assert(sw.Active == null && store.Read(store.Current, true).Image[0] == 2);
            sw.Step(1, false);
            Assert(sw.Active != null && store.Read(store.Current, true).Image[0] == 1 &&
                store.Read(store.Backup, true).Image[0] == 1);
            sw.Stop(2);
            PackageStore.Put(store.Current, [0]);
            var backup = File.ReadAllBytes(store.Backup);
            sw = Controller(store, _ => new Session { Fail = true });
            sw.Start(3);
            sw.Step(4, false);
            Assert(sw.Active == null && File.ReadAllBytes(store.Current).SequenceEqual(new byte[] { 0 }) &&
                File.ReadAllBytes(store.Backup).SequenceEqual(backup));
        }));

        check("损坏的待更新包不触发退出，下次部署仍能正常切换", () => InStore(store =>
        {
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            var active = sw.Active;
            PackageStore.Put(store.Pending, [0]);
            sw.Step(1, true);
            Assert(sw.Active == active && !sw.Switching && !File.Exists(store.Pending));
            Stage(store, 2);
            sw.Step(2, true);
            sw.Step(3, false);
            Assert(sw.Active != active && sw.Installed?.Version == "1.0.2");
            Stage(store, 3);
            sw.Step(4, true);
            sw.Step(5, false);
            Assert(sw.Installed?.Version == "1.0.3" && store.Read(store.Backup, true).Manifest.Version == "1.0.2");
        }));

        check("清理失败时即使有后续部署也不允许两代同时运行", () => InStore(store =>
        {
            var created = 0;
            var sw = Controller(store, _ =>
            {
                created++;
                return new Session { Drain = Task.FromException(new InvalidOperationException("清理失败")) };
            });
            sw.Start(0);
            Stage(store, 2);
            sw.Step(1, true);
            sw.Step(2, false);
            Stage(store, 3);
            sw.Step(3, true);
            Assert(created == 1 && sw.Blocked && sw.Active == null &&
                store.Read(store.Current, true).Manifest.Version == "1.0.1");
        }));

        check("拒绝不同游戏和过高加载器要求的业务包，不干扰当前任务", () => InStore(store =>
        {
            var active = new Session();
            var sw = Controller(store, _ => active);
            sw.Start(0);
            Stage(store, 2, Guid.NewGuid().ToString("D"));
            sw.Step(1, true);
            Assert(sw.Active == active && !active.Disposed);
            Stage(store, 3, Game, "2.0.0");
            sw.Step(2, true);
            Assert(sw.Active == active && !active.Disposed);
        }));

        check("启动无兼容业务模块时可直接加载适配包", () => InStore(store =>
        {
            Stage(store, 1, Guid.NewGuid().ToString("D"));
            store.Claim();
            File.Move(store.Applying, store.Current, true);
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            Assert(sw.Active == null);
            Stage(store, 2);
            sw.Step(1, true);
            Assert(sw.Active is Session { Started: true });
        }));

        check("同版本同一 DLL 双向切换，重启后保持所选通道", () => InStore(store =>
        {
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            var first = sw.Active;
            var original = File.ReadAllBytes(store.Current);
            var dev = store.Read(store.Current);
            dev.Manifest.Channel = "release";
            PackageStore.Put(store.Pending, Package.Pack(dev.Manifest, dev.Image));
            sw.Step(1, true);
            Assert(sw.Switching && sw.Installed?.Development == true);
            sw.Step(2, false);
            Assert(sw.Active != null && sw.Active != first && sw.Label == "1.0.1" &&
                sw.Installed?.Development == false && store.Read(store.Backup, true).Image[0] == 1);
            var formal = sw.Active;
            PackageStore.Put(store.Pending, original);
            sw.Step(3, true);
            sw.Step(4, false);
            Assert(sw.Active != null && sw.Active != formal && sw.Installed?.Development == true &&
                sw.Label.StartsWith("1.0.1+dev.") && store.Read(store.Backup, false).Manifest.Matches(dev.Manifest));
            sw.Stop(5);
            sw.Step(6, false);
            sw = Controller(store, _ => new Session());
            sw.Start(0);
            Assert(sw.Active != null && sw.Installed?.Development == true &&
                File.ReadAllBytes(store.Current).SequenceEqual(original));
        }));

        check("本地跨通道切换允许较低版本，在线检查仍按版本筛选", () => InStore(store =>
        {
            PackageStore.Put(store.Current, Formal(3, "2.0.0"));
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            Stage(store, 2);
            sw.Step(1, true);
            sw.Step(2, false);
            Assert(sw.Installed is { Development: true, Version: "1.0.2" } dev && !dev.AcceptsRelease(new(1, 0, 0)));
            PackageStore.Put(store.Pending, Formal(1, "1.0.0"));
            sw.Step(3, true);
            sw.Step(4, false);
            Assert(sw.Active != null && sw.Label == "1.0.0" && !sw.Installed!.Development);
        }));

        check("正式版等待空闲后切开发版，初始化失败恢复正式版", () => InStore(store =>
        {
            PackageStore.Put(store.Current, Formal(1, "1.0.1"));
            var sw = Controller(store, p => new Session { Fail = p.Manifest.Development, Ready = false });
            sw.Start(0);
            var first = (Session)sw.Active!;
            Stage(store, 2);
            sw.Step(1, true);
            Assert(sw.Active == first && !first.Disposed && File.Exists(store.Pending));
            first.Ready = true;
            sw.Step(2, true);
            sw.Step(3, false);
            sw.Step(4, false);
            Assert(first.Disposed && sw.Active != null && sw.Installed?.Development == false &&
                sw.Label == "1.0.1" && store.Read(store.Current, false).Image[0] == 1);
        }));

        check("正式包初始化失败时恢复开发模式，后续仍能热重载开发包", () => InStore(store =>
        {
            var sw = Controller(store, p => new Session { Fail = !p.Manifest.Development });
            sw.Start(0);
            PackageStore.Put(store.Pending, Formal(2, "1.0.1"));
            sw.Step(1, true);
            sw.Step(2, false);
            sw.Step(3, false);
            Assert(sw.Active != null && sw.Installed?.Development == true &&
                sw.Label.StartsWith("1.0.1+dev.") && store.Read(store.Current, true).Image[0] == 1);
            Stage(store, 3);
            sw.Step(4, true);
            sw.Step(5, false);
            Assert(sw.Installed?.Version == "1.0.3");
        }));

        check("正式版拒绝旧版和同版本替换，接受更高正式版", () => InStore(store =>
        {
            PackageStore.Put(store.Current, Formal(1, "2.0.0"));
            var sw = Controller(store, _ => new Session());
            sw.Start(0);
            var current = sw.Active;
            PackageStore.Put(store.Pending, Formal(2, "1.9.0"));
            sw.Step(1, true);
            PackageStore.Put(store.Pending, Formal(3, "2.0.0"));
            sw.Step(2, true);
            Assert(current != null && sw.Active == current && store.Read(store.Current, false).Image[0] == 1);
            PackageStore.Put(store.Pending, Formal(4, "2.0.1"));
            sw.Step(3, true);
            sw.Step(4, false);
            Assert(sw.Label == "2.0.1" && store.Read(store.Current, false).Image[0] == 4);
        }));

        check("在线下载完成时不覆盖已投递的本地更新", () => InStore(store =>
        {
            Stage(store, 2);
            try { PackageStore.Put(store.Pending, Formal(3, "1.0.3"), overwrite: false); }
            catch (IOException) { Assert(store.Read(store.Pending, true).Image[0] == 2); return; }
            throw new Exception("本地待更新包被覆盖");
        }));

        check("发布源按数值版本筛选游戏及加载器兼容包，下载时复核所选清单", () =>
            CheckFeed().GetAwaiter().GetResult());

        check("开发版手动检查并下载最新兼容正式包，空闲切换后不再提示同版", () => InStore(store =>
            CheckDevelopmentUpdate(store).GetAwaiter().GetResult()));
    }

    private static byte[] Formal(byte value, string version) =>
        Package.Pack(Describe([value], version, development: false), [value]);

    private static PackageManifest Describe(byte[] image, string version = "1.0.0", string game = Game,
        bool development = true) => new()
    {
        Version = version, Channel = development ? "dev" : "release", GameMvid = game, GameVersion = "1218",
        MinimumLoaderVersion = "1.0.0",
        BuildId = Guid.NewGuid().ToString("D"), Size = image.Length, Sha256 = Package.Digest(image)
    };

    private static async Task CheckFeed()
    {
        var image = new byte[] { 1, 2, 3 };
        var m = Describe(image, "1.10.0", development: false);
        var other = Describe(image, "1.11.0", Guid.NewGuid().ToString("D"), false);
        var mismatch = Describe(image, m.Version, m.GameMvid, false);
        var http = new FeedHandler
        {
            Releases = Encoding.UTF8.GetBytes("""
                [
                  {"tag_name":"v3.0.0","prerelease":true,"assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]},
                  {"tag_name":"v1.9.0","assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]},
                  {"tag_name":"v1.10.0","assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]},
                  {"tag_name":"v1.11.0","assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]}
                ]
                """),
            Manifest = m.Json(), Other = other.Json(), PackageData = Package.Pack(m, image)
        };
        using var feed = new ReleaseFeed(Game, LoaderVersion, http);
        var installed = Describe(image, "1.8.0", development: false);
        var found = await feed.Check(installed, default);
        Assert(found?.Version == m.Version);
        Assert((await feed.Download(found!, default)).SequenceEqual(http.PackageData));
        Assert(await feed.Check(m, default) == null);
        var dev = Describe(image, m.Version);
        var same = await feed.Check(dev, default);
        Assert(same?.Matches(m) == true && (await feed.Download(same!, default)).SequenceEqual(http.PackageData));
        Assert(await feed.Check(Describe(image, "1.10.1"), default) == null);
        other.GameMvid = Game;
        other.MinimumLoaderVersion = "2.0.0";
        http.Other = other.Json();
        Assert((await feed.Check(installed, default))?.Version == m.Version);
        try
        {
            await feed.Check(m, default);
            throw new Exception("没有兼容更新时应提示安装新版完整包");
        }
        catch (InvalidDataException error) { Assert(error.Message == "请安装新版完整包"); }
        http.PackageData = Package.Pack(mismatch, image);
        try { await feed.Download(found!, default); }
        catch (InvalidDataException) { return; }
        throw new Exception("下载了与清单不一致的包");
    }

    private static async Task CheckDevelopmentUpdate(PackageStore store)
    {
        var active = new Session { Ready = false };
        var sw = Controller(store, p => p.Manifest.Development ? active : new Session());
        sw.Start(0);
        var manifest = Describe([2], "1.11.0", development: false);
        var http = new FeedHandler
        {
            Releases = Encoding.UTF8.GetBytes("""
                [
                  {"tag_name":"v1.10.0","assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]},
                  {"tag_name":"v1.11.0","assets":[{"name":"manifest.json"},{"name":"Bd2Vacuum.Runtime.zip"}]}
                ]
                """),
            Other = manifest.Json(), PackageData = Package.Pack(manifest, [2])
        };
        using var feed = new ReleaseFeed(Game, LoaderVersion, http);
        var found = await feed.Check(sw.Installed, default);
        Assert(found?.Matches(manifest) == true);
        PackageStore.Put(store.Pending, await feed.Download(found!, default), overwrite: false);
        sw.Step(1, true);
        Assert(sw.Active == active && !active.Disposed && File.Exists(store.Pending));
        active.Ready = true;
        sw.Step(2, true);
        sw.Step(3, false);
        Assert(sw.Label == "1.11.0" && sw.Active != null && active.Disposed &&
            store.Read(store.Current, false).Manifest.Matches(manifest) &&
            await feed.Check(sw.Installed, default) == null);
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public byte[] Releases = [], Manifest = [], Other = [], PackageData = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var data = request.RequestUri!.AbsolutePath switch
            {
                "/repos/etnAtker/Bd2Vacuum/releases" => Releases,
                "/etnAtker/Bd2Vacuum/releases/download/v1.10.0/manifest.json" => Manifest,
                "/etnAtker/Bd2Vacuum/releases/download/v1.11.0/manifest.json" => Other,
                "/etnAtker/Bd2Vacuum/releases/download/v1.10.0/Bd2Vacuum.Runtime.zip" or
                "/etnAtker/Bd2Vacuum/releases/download/v1.11.0/Bd2Vacuum.Runtime.zip" => PackageData,
                _ => throw new Exception("意外请求 " + request.RequestUri)
            };
            return Task.FromResult(new HttpResponseMessage { RequestMessage = request, Content = new ByteArrayContent(data) });
        }
    }

    private static void InStore(Action<PackageStore> action)
    {
        var store = new PackageStore(TestFiles.CreateDirectory("updates"));
        try { Stage(store, 1); store.Claim(); store.Commit(); action(store); }
        finally { Directory.Delete(store.Root, true); }
    }

    private static void Stage(PackageStore store, byte value, string game = Game, string minimum = "1.0.0")
    {
        var image = new[] { value };
        var manifest = Describe(image, $"1.0.{value}", game);
        manifest.MinimumLoaderVersion = minimum;
        PackageStore.Put(store.Pending, Package.Pack(manifest, image));
    }

    private static RuntimeSwitcher Controller(PackageStore store, Func<Package, IRuntime> load) =>
        new(store, new Host(), Game, LoaderVersion, load);

    private sealed class Host : IHost
    {
        public bool Development { get; init; } = true;
        public string VersionLabel => "";
        public string UpdateStatus => "";
        public string? AvailableVersion => null;
        public bool CanCheck => false;
        public void Check() { }
        public void Download() { }
        public void Error(Exception error) { }
    }

    private sealed class Session : IRuntime
    {
        public bool Ready = true, Fail, FailShutdown, Disposed, Started;
        public int SavedTab;
        public Task Drain = Task.CompletedTask;
        public bool CanReload => Ready;
        public void Initialize(IHost host, PanelState state)
        {
            Started = true;
            SavedTab = state.Tab;
            if (Fail) throw new InvalidOperationException("候选启动失败");
        }
        public Task Shutdown(PanelState state)
        {
            Assert(!Disposed);
            Disposed = true;
            state.Tab = 3;
            if (FailShutdown) throw new InvalidOperationException("清理失败");
            return Drain;
        }
        public void Tick() { }
        public void Draw() { }
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new Exception("业务包或模块生命周期不符合预期");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("无效业务包未被拒绝");
    }
}
