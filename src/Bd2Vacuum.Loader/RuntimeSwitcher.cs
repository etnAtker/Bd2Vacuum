namespace Bd2Vacuum.Loader;

// 所有入口均由 Unity 主线程调用。跨帧等待期间不再分发旧模块的 Tick 和 Draw。
internal sealed class RuntimeSwitcher
{
    private readonly PackageStore store;
    private readonly IHost host;
    private readonly string game;
    private readonly Version loader;
    private readonly Func<Package, IRuntime> load;
    private readonly PanelState panel = new();
    private Package? current, next;
    private Task? drain;
    private float deadline;
    private bool committing, blocked, restoring, stopped;
    public IRuntime? Active { get; private set; }
    public bool Switching => drain != null;
    public bool Blocked => blocked;
    public bool Stopped => stopped;
    public PackageManifest? Installed { get; private set; }
    public string Status { get; private set; } = "";
    public string Label => Installed?.Label ?? "";

    public RuntimeSwitcher(PackageStore store, IHost host, string game, Version loader,
        Func<Package, IRuntime> load)
    {
        this.store = store;
        this.host = host;
        this.game = game;
        this.loader = loader;
        this.load = load;
    }

    private Package Compatible(Package package)
    {
        var m = package.Manifest;
        if (m.GameMvid != game) throw new InvalidDataException("当前游戏版本尚未适配");
        if (new Version(m.MinimumLoaderVersion) > loader) throw new InvalidDataException("请安装新版完整包");
        return package;
    }

    public void Start(float now)
    {
        if (blocked || drain != null || Active != null) return;
        stopped = restoring = committing = false;
        current = next = null;
        Installed = null;
        Status = "";
        try
        {
            var package = store.Read(store.Current);
            // 即使游戏版本尚未适配，加载器也按已安装包的通道检查更新。
            Installed = package.Manifest;
            next = Compatible(package);
        }
        catch (Exception ex)
        {
            Report(ex);
            next = Backup();
        }
        if (next != null) Activate(now);
    }

    private Package? Backup()
    {
        if (restoring || !File.Exists(store.Backup)) return null;
        restoring = true;
        try { return Compatible(store.Read(store.Backup)); }
        catch (Exception error) { host.Error(error); return null; }
    }

    public void Step(float now, bool poll)
    {
        if (blocked) return;
        if (drain != null)
        {
            if (!drain.IsCompleted)
            {
                if (now >= deadline) Block(new TimeoutException("旧模块未能按时退出"));
                return;
            }
            try { drain.GetAwaiter().GetResult(); }
            catch (Exception ex) { Block(ex); return; }
            drain = null;
            if (next != null) Activate(now);
            return;
        }
        if (stopped || !poll || !File.Exists(store.Pending)) return;
        if (Active is { CanReload: false }) { Status = "等待任务或输入结束"; return; }
        try
        {
            store.Claim();
            var package = Compatible(store.Read(store.Applying));
            var m = package.Manifest;
            if (Installed?.ReloadRejection(m) is { } reason)
            {
                File.Delete(store.Applying);
                Status = reason;
                return;
            }
            next = package;
            committing = true;
            Status = "正在加载 " + m.Label;
        }
        catch (Exception ex) { Report(ex); return; }
        if (Active == null) Activate(now);
        else Retire(Active, panel, now);
    }

    private void Retire(IRuntime instance, PanelState state, float now)
    {
        Active = null;
        try
        {
            drain = instance.Shutdown(state);
            _ = drain.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            deadline = now + 10;
        }
        catch (Exception ex) { Block(ex); }
    }

    private void Activate(float now)
    {
        var package = next!;
        var previous = Installed;
        var install = committing;
        committing = false;
        next = null;
        IRuntime? instance = null;
        try
        {
            Installed = package.Manifest;
            instance = load(package);
            instance.Initialize(host, panel);
            if (install) store.Commit();
            else if (restoring) store.Restore(package);
            restoring = false;
            current = package;
            Active = instance;
            if (install) Status = "已更新至 " + Label;
            else if (Status.Length > 0) Status = "已恢复 " + Label + " · " + Status;
        }
        catch (Exception ex)
        {
            Installed = previous;
            Report(ex);
            // 失败实例也可能已经绑定输入。清理完成前禁止重新初始化旧版。
            next = install ? current : Backup();
            current = null;
            if (instance != null) Retire(instance, new PanelState(), now);
            else drain = Task.CompletedTask;
        }
    }

    private void Report(Exception error)
    {
        Status = error.GetBaseException().Message;
        host.Error(error);
    }

    private void Block(Exception error)
    {
        blocked = true;
        drain = null;
        Report(error);
        Status = "请重启游戏 · " + Status;
    }

    public void Stop(float now)
    {
        stopped = true;
        next = null;
        committing = false;
        if (Active != null) Retire(Active, panel, now);
    }
}
