using System.Runtime.Serialization;
using BepInEx;
using UnityEngine;

namespace Bd2Vacuum.Loader;

[BepInPlugin("io.github.bd2vacuum", "棕色吸尘器", LoaderInfo.Version)]
public sealed class Loader : BaseUnityPlugin, IHost
{
    private readonly PackageStore store = new(Path.Combine(Paths.BepInExRootPath, "Bd2Vacuum"));
    private RuntimeSwitcher? modules;
    private ReleaseFeed? feed;
    private Task<PackageManifest?>? checking;
    private Task<byte[]>? downloading;
    private CancellationTokenSource? timeout;
    private PackageManifest? available;
    private float nextPoll;
    private bool visible = true, disabled;
    private string notice = "", lastStatus = "";
    private IRuntime? lastActive;
    private Font? font;

    public bool Development => modules?.Installed?.Development == true;
    public string VersionLabel => modules?.Label ?? "";
    public string UpdateStatus => notice.Length > 0 ? notice : "版本 " + VersionLabel;
    public bool CanCheck => !disabled && feed != null && checking == null && downloading == null &&
        modules is { Blocked: false, Switching: false, Stopped: false } && !pending;
    private bool pending, autoChecked;
    public string? AvailableVersion => available?.Version;
    public void Error(Exception error) => Logger.LogError(error);

    [DataContract]
    private sealed class Preferences
    {
        [DataMember(Name = "autoCheckUpdates")] public bool? AutoCheck = null;
    }

    private bool Automatic()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Bd2Vacuum", "settings.json");
        try { return !File.Exists(file) || PackageManifest.ReadJson<Preferences>(File.ReadAllBytes(file)).AutoCheck != false; }
        catch (Exception ex) { Error(ex); return false; }
    }

    private void StartLoader(float now)
    {
        // 只接受本次进程实际加载的程序集。游戏类型不参与稳定壳的绑定。
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Assembly-CSharp");
        if (assembly == null) return;
        var game = assembly.ManifestModule.ModuleVersionId.ToString("D");
        var loader = new Version(LoaderInfo.Version);
        Logger.LogInfo($"加载器 {loader} · 游戏 {game}");
        modules ??= new RuntimeSwitcher(store, this, game, loader, ModuleImage.Load);
        modules.Start(now);
        feed = new ReleaseFeed(game, loader);
        autoChecked = false;
    }

    private CancellationToken BeginRequest(string status)
    {
        notice = status;
        timeout?.Dispose();
        timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        return timeout.Token;
    }

    public void Check()
    {
        if (!CanCheck) return;
        available = null;
        var installed = modules!.Installed;
        var source = feed!;
        var token = BeginRequest("正在检查更新");
        checking = Task.Run(() => source.Check(installed, token), token);
    }

    public void Download()
    {
        if (!CanCheck || available == null) return;
        var source = feed!;
        var manifest = available;
        available = null;
        var token = BeginRequest("正在下载 " + manifest.Version);
        downloading = Task.Run(() => source.Download(manifest, token), token);
    }

    private void Receive()
    {
        try
        {
            if (checking is { IsCompleted: true } check)
            {
                checking = null;
                available = check.GetAwaiter().GetResult();
                notice = available != null ? "可更新至正式版 " + available.Version :
                    modules!.Active == null ? "暂无适配版本" : Development ? "暂无可切换的正式版" : "已是最新兼容版本";
            }
            if (downloading is { IsCompleted: true } download)
            {
                downloading = null;
                PackageStore.Put(store.Pending, download.GetAwaiter().GetResult(), overwrite: false);
                pending = true;
                notice = "更新已就绪";
                nextPoll = 0;
            }
        }
        catch (Exception ex)
        {
            notice = ex is OperationCanceledException ? "更新超时" : "更新失败 · " + ex.GetBaseException().Message;
            Error(ex);
        }
    }

    private void OnEnable()
    {
        disabled = pending = false;
        lastStatus = notice = "";
        nextPoll = 0;
    }

    private void Update()
    {
        if (disabled)
        {
            if (Application.isFocused && Input.GetKeyDown(KeyCode.F8)) visible = !visible;
            return;
        }
        try
        {
            var now = Time.realtimeSinceStartup;
            var poll = now >= nextPoll;
            if (poll) nextPoll = now + 1;
            if (poll && (modules == null || modules is { Stopped: true, Switching: false, Blocked: false }))
                StartLoader(now);
            if (modules == null) return;
            if (poll || modules.Switching)
            {
                modules.Step(now, poll);
                pending = File.Exists(store.Pending);
                if (pending || modules.Switching || lastActive != modules.Active) CancelUpdate();
            }
            Receive();
            if (lastStatus != modules.Status)
            {
                lastStatus = notice = modules.Status;
                Logger.LogInfo(notice);
            }
            if (lastActive != modules.Active)
            {
                lastActive = modules.Active;
                if (lastActive != null && Development) autoChecked = false;
                if (lastActive != null) Logger.LogInfo("业务模块 " + VersionLabel);
            }
            if (!autoChecked && !Development && CanCheck)
            {
                autoChecked = true;
                if (Automatic()) Check();
            }
            if (modules.Active != null) modules.Active.Tick();
            else if (Application.isFocused && Input.GetKeyDown(KeyCode.F8)) visible = !visible;
        }
        catch (Exception ex)
        {
            disabled = true;
            visible = true;
            notice = "请重启游戏 · " + ex.GetBaseException().Message;
            Error(ex);
            try { modules?.Stop(Time.realtimeSinceStartup); } catch (Exception cleanup) { Error(cleanup); }
        }
    }

    private void OnGUI()
    {
        if (!disabled && modules?.Active != null) { modules.Active.Draw(); return; }
        if (!visible || modules == null || modules.Switching) return;
        if (font == null) font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 16);
        var style = new GUIStyle(GUI.skin.label) { font = font, fontSize = 16, wordWrap = true };
        var button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 15 };
        var x = Mathf.Max(0, (Screen.width - 440) / 2f);
        var y = Mathf.Max(0, (Screen.height - 170) / 2f);
        GUI.Box(new Rect(x, y, 440, 170), "");
        GUI.Label(new Rect(x + 16, y + 10, 350, 28), "棕色吸尘器", style);
        if (GUI.Button(new Rect(x + 360, y + 10, 64, 28), "收起", button)) visible = false;
        GUI.Label(new Rect(x + 16, y + 45, 408, 72), modules.Status +
            (notice.Length > 0 && notice != modules.Status ? "\n" + notice : ""), style);
        if (!disabled && CanCheck)
        {
            if (available != null)
            {
                if (GUI.Button(new Rect(x + 272, y + 123, 152, 32), "更新至 " + available.Version, button)) Download();
            }
            else if (GUI.Button(new Rect(x + 272, y + 123, 152, 32), "检查更新", button)) Check();
        }
    }

    private void CancelUpdate()
    {
        timeout?.Cancel();
        timeout?.Dispose();
        timeout = null;
        checking = null;
        downloading = null;
        available = null;
    }

    private void OnDisable()
    {
        disabled = true;
        CancelUpdate();
        feed?.Dispose();
        feed = null;
        lastActive = null;
        try { modules?.Stop(Time.realtimeSinceStartup); } catch (Exception ex) { Error(ex); }
        if (font != null) Destroy(font);
        font = null;
    }
}
