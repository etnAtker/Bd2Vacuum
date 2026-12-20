using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using Bd2Vacuum.Protocol;

namespace Bd2Vacuum.Gui;

public sealed record RoutineItem(string Name, Func<IRoutine> Create, RoutinePanelModel Panel, object? Settings = null);
public sealed record SettingsTab(string Name, object Content);
public abstract class RoutinePanelModel : ObservableObject
{
    public abstract void UpdateStatus(RoutineStatus? status);
    public virtual void UpdateObservation(Observation? observation) { }
}
public sealed record TargetItem(string Id, string State, string Point, bool Clickable);
public sealed class MainViewModel : ObservableObject
{
    private AppSettings settings;
    private readonly TrafficHistory traffic = new();
    private readonly DispatcherTimer timer;
    private readonly object journalGate = new();
    private readonly string sessionDirectory, settingsFile;
    private StreamWriter? journal;
    private ProbeClient? client;
    private RoutineRunner? runner;
    private CancellationTokenSource? execution;
    private Task? running;
    private string connectionText = "未连接探针", phase = "待命", message = "";
    private string probeDetails = "已连接探针";
    private string stateText = "等待游戏观测", rawState = "", logPath = "", packetText = "";
    private bool connected, isRunning, monitorPaused, writeTrafficLogDraft;
    private long lastSequence = -1, historyRevision = -1;
    private GameProcess? selectedGame;
    private RoutineItem? selectedRoutine;
    private TargetItem? selectedTarget;
    private TrafficItem? selectedPacket;
    private string packageVersion = "—", installedVersion = "—", loadedVersion = "未连接";
    public ObservableCollection<GameProcess> Games { get; } = [];
    public ObservableCollection<RoutineItem> Routines { get; } = [];
    public ObservableCollection<TargetItem> Targets { get; } = [];
    public ObservableCollection<TrafficItem> Packets { get; } = [];
    public string GameDirectory { get => settings.GameDirectory; set { settings.GameDirectory = value; Notify(); RefreshProbeVersions(); } }
    public string ProgramVersion { get; } = typeof(MainViewModel).Assembly.GetName().Version!.ToString(3);
    public string VersionText => $"主程序 {ProgramVersion} | 插件 {PackageVersion}";
    public string PackageVersion { get => packageVersion; private set { Set(ref packageVersion, value); Notify(nameof(ProbeVersionText)); Notify(nameof(VersionText)); } }
    public string InstalledVersion { get => installedVersion; private set { Set(ref installedVersion, value); Notify(nameof(ProbeVersionText)); } }
    public string ProbeVersionText => ProbeUpToDate ? $"无需更新：{PackageVersion}" : $"待安装版本：{PackageVersion}\n游戏内版本：{InstalledVersion}";
    private bool ProbeUpToDate => Version.TryParse(PackageVersion, out var package) && Version.TryParse(InstalledVersion, out var installed) && package == installed;
    public string LoadedVersion { get => loadedVersion; private set => Set(ref loadedVersion, value); }
    public string ConnectionStatus => Connected ? "已连接" : "未连接";
    public RoutinePanelModel? CurrentPanel => SelectedRoutine?.Panel;
    public ObservableCollection<SettingsTab> SettingsTabs { get; } = [];
    public ExecutionSettings ExecutionDraft { get; }
    public MainStorySettings MainStoryDraft { get; }
    public EquipmentCollectionSettings EquipmentCollectionDraft { get; }
    public MapResourceDraft MapDraft { get; }
    public FishingSettings FishingDraft { get; }
    public bool WriteTrafficLogDraft { get => writeTrafficLogDraft; set => Set(ref writeTrafficLogDraft, value); }
    private string settingsFeedback = "";
    public string SettingsFeedback { get => settingsFeedback; private set => Set(ref settingsFeedback, value); }
    public string ConnectionText { get => connectionText; private set => Set(ref connectionText, value); }
    public string Phase { get => phase; private set => Set(ref phase, value); }
    public string Message { get => message; private set => Set(ref message, value); }
    public string StateText { get => stateText; private set => Set(ref stateText, value); }
    public string RawState { get => rawState; private set => Set(ref rawState, value); }
    public string PacketText { get => packetText; private set => Set(ref packetText, value); }
    public string LogPath { get => logPath; private set => Set(ref logPath, value); }
    public string LogStatus => !settings.WriteTrafficLog ? "日志落盘已关闭" :
        journal == null ? "日志落盘已开启" : LogPath;
    public bool CanOpenLogs => Directory.Exists(sessionDirectory);
    public bool Connected { get => connected; private set { Set(ref connected, value); if (!value) LoadedVersion = "未连接"; Notify(nameof(ConnectionStatus)); Notify(nameof(CanConnect)); Notify(nameof(CanStart)); Notify(nameof(CanTest)); } }
    public bool CanConnect => !Connected && !IsRunning;
    public bool CanStart => Connected && !IsRunning && SelectedRoutine != null && client?.Latest is { } observation &&
        client.StateAgeMs < 1500 && SelectedRoutine.Create().CheckStart(observation) == null;
    public bool CanTest => Connected && !IsRunning && client?.Latest != null && client.StateAgeMs < 1500;
    public bool IsIdle => !IsRunning;
    public bool IsRunning { get => isRunning; private set { Set(ref isRunning, value); Notify(nameof(IsIdle)); Notify(nameof(CanStart)); Notify(nameof(CanTest)); Notify(nameof(CanConnect)); } }
    public string PauseLabel => runner?.Paused == true ? "继续" : "暂停";
    public bool MonitorPaused { get => monitorPaused; set => Set(ref monitorPaused, value); }
    public GameProcess? SelectedGame { get => selectedGame; set { Set(ref selectedGame, value); if (string.IsNullOrWhiteSpace(GameDirectory) && value?.Directory is { Length: > 0 } directory) GameDirectory = directory; } }
    public RoutineItem? SelectedRoutine
    {
        get => selectedRoutine;
        set
        {
            if (!Set(ref selectedRoutine, value)) return;
            value?.Panel.UpdateStatus(null);
            value?.Panel.UpdateObservation(null);
            Notify(nameof(CurrentPanel)); Notify(nameof(CanStart));
            _ = ObserveSelectedRoutineAsync();
        }
    }
    public TargetItem? SelectedTarget { get => selectedTarget; set => Set(ref selectedTarget, value); }
    public TrafficItem? SelectedPacket { get => selectedPacket; set { Set(ref selectedPacket, value); PacketText = value == null ? "" : Pretty(value.Json); } }
    public UiCommand RefreshCommand { get; }
    public UiCommand ConnectCommand { get; }
    public UiCommand DisconnectCommand { get; }
    public UiCommand InstallCommand { get; }
    public UiCommand InstallBepInExCommand { get; }
    public UiCommand StartCommand { get; }
    public UiCommand PauseCommand { get; }
    public UiCommand StopCommand { get; }
    public UiCommand SaveSettingsCommand { get; }
    public UiCommand TestClickCommand { get; }
    public UiCommand TestKeyCommand { get; }
    public UiCommand ReleaseCommand { get; }
    public UiCommand ClearPacketsCommand { get; }
    public UiCommand OpenLogsCommand { get; }

    public MainViewModel(string? sessionDirectory = null, string? settingsFile = null)
    {
        this.sessionDirectory = sessionDirectory ?? Path.Combine(AppSettings.DirectoryPath, "sessions");
        this.settingsFile = settingsFile ?? Path.Combine(AppSettings.DirectoryPath, "settings.json");
        settings = AppSettings.Load(this.settingsFile);
        ExecutionDraft = settings.Execution with { };
        MainStoryDraft = settings.MainStory with { };
        EquipmentCollectionDraft = settings.EquipmentCollection with { };
        MapDraft = new(settings.MapResource);
        FishingDraft = settings.Fishing with { };
        WriteTrafficLogDraft = settings.WriteTrafficLog;
        RefreshCommand = Command(() => { RefreshGames(); return Task.CompletedTask; });
        ConnectCommand = Command(ConnectAsync); DisconnectCommand = Command(DisconnectAsync);
        InstallCommand = Command(async () =>
        {
            settings.Save(this.settingsFile);
            Message = await Task.Run(() => ProbeInstallation.InstallProbe(GameDirectory, Path.Combine(AppContext.BaseDirectory, "probe")));
            RefreshProbeVersions();
        });
        InstallBepInExCommand = Command(async () =>
        {
            settings.Save(this.settingsFile);
            Message = await Task.Run(() => ProbeInstallation.InstallBepInEx(GameDirectory, Path.Combine(AppContext.BaseDirectory, "probe")));
        });
        StartCommand = Command(StartAsync);
        PauseCommand = Command(async () =>
        {
            if (runner == null) return;
            if (runner.Paused) await runner.ResumeAsync(); else await runner.PauseAsync();
            Phase = runner.Paused ? "已暂停" : "执行中"; Notify(nameof(PauseLabel));
        });
        StopCommand = Command(StopAsync);
        SaveSettingsCommand = new(SaveSettingsAsync, error => SettingsFeedback = error.Message);
        TestClickCommand = Command(() => TestInputAsync(new() { Kind = "click", Target = SelectedTarget?.Id ?? throw new InvalidOperationException("请先选择可点击目标") }));
        TestKeyCommand = Command(() => TestInputAsync(new() { Kind = "key", Key = "Escape" }));
        ReleaseCommand = Command(async () => { await StopAsync(); if (client?.Connected == true) await client.CommandAsync(new() { Kind = "release" }); Message = "输入已释放"; });
        ClearPacketsCommand = Command(() => { traffic.Clear(); Packets.Clear(); SelectedPacket = null; return Task.CompletedTask; });
        OpenLogsCommand = Command(() =>
        {
            Process.Start(new ProcessStartInfo(this.sessionDirectory) { UseShellExecute = true });
            return Task.CompletedTask;
        });
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => RefreshObservation());
    }
    private UiCommand Command(Func<Task> action) => new(action, Report);
    public void Initialize()
    {
        SettingsTabs.Add(new("通用配置", this));
        RegisterRoutine(new("自动主线探索", () => new MainStoryRoutine(settings.MainStory with { }), new MainStoryPanelModel(), MainStoryDraft));
        RegisterRoutine(new("珍藏集装备补缺", () => new EquipmentCollectionRoutine(settings.EquipmentCollection),
            new EquipmentCollectionPanelModel(settings.EquipmentCollection), EquipmentCollectionDraft));
        RegisterRoutine(new("收取地图资源", () => new MapResourceRoutine(settings.MapResource),
            new MapResourcePanelModel(settings.MapResource, MapDraft), MapDraft));
        RegisterRoutine(new("自动钓鱼", () => new FishingRoutine(settings.Fishing),
            new FishingPanelModel(settings.Fishing), FishingDraft));
        SelectedRoutine = Routines.FirstOrDefault();
        RefreshGames(); RefreshProbeVersions(); timer.Start();
    }
    internal void RegisterRoutine(RoutineItem routine)
    {
        Routines.Add(routine);
        if (routine.Settings != null) SettingsTabs.Add(new(routine.Name, routine.Settings));
    }
    private void RefreshProbeVersions()
    {
        PackageVersion = ProbeInstallation.ReadVersion(Path.Combine(AppContext.BaseDirectory, "probe/files/BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll")) ?? "无安装包";
        InstalledVersion = string.IsNullOrWhiteSpace(GameDirectory) ? "未选择目录" :
            ProbeInstallation.ReadVersion(Path.Combine(GameDirectory, "BepInEx/plugins/Bd2Vacuum/Bd2Vacuum.GameProbe.dll")) ?? "未安装";
    }
    public void RefreshGames()
    {
        Games.Clear(); foreach (var game in ProbeInstallation.FindGames()) Games.Add(game);
        SelectedGame = Games.FirstOrDefault();
    }
    private async Task ObserveSelectedRoutineAsync()
    {
        try
        {
            if (client?.Connected == true && SelectedRoutine != null)
                await client.WatchAsync(SelectedRoutine.Create().Watch);
        }
        catch (Exception error) { Report(error); }
    }
    public Task SaveSettingsAsync()
    {
        ExecutionDraft.Validate(); MainStoryDraft.Validate(); EquipmentCollectionDraft.Validate(); FishingDraft.Validate();
        var updated = new AppSettings
        {
            GameDirectory = GameDirectory,
            WriteTrafficLog = WriteTrafficLogDraft,
            MapResource = MapDraft.Build(),
            Fishing = FishingDraft with { },
            Execution = ExecutionDraft with { }, MainStory = MainStoryDraft with { }, EquipmentCollection = EquipmentCollectionDraft with { }
        };
        updated.Save(settingsFile); settings = updated;
        UpdateTrafficLog(client?.Connected == true);
        if (!IsRunning) UpdatePanelSettings();
        Notify(nameof(CanStart));
        SettingsFeedback = "配置已保存";
        return Task.CompletedTask;
    }
    private void UpdatePanelSettings()
    {
        foreach (var panel in Routines.Select(item => item.Panel).OfType<MapResourcePanelModel>())
            panel.Apply(settings.MapResource);
        foreach (var panel in Routines.Select(item => item.Panel).OfType<EquipmentCollectionPanelModel>())
            panel.UpdateSettings(settings.EquipmentCollection);
        foreach (var panel in Routines.Select(item => item.Panel).OfType<FishingPanelModel>())
            panel.Apply(settings.Fishing);
    }
    public async Task ConnectAsync()
    {
        if (client != null) await DisconnectAsync();
        var game = SelectedGame ?? throw new InvalidOperationException("未发现游戏进程");
        settings.Save(this.settingsFile);
        client = new ProbeClient();
        client.Traffic += OnTraffic;
        client.Received += packet =>
        {
            if (packet.Type == "error") Dispatcher.UIThread.Post(() => { Report(new InvalidOperationException(packet.Error)); execution?.Cancel(); });
            if (packet.Hello != null) Dispatcher.UIThread.Post(() =>
            {
                LoadedVersion = packet.Hello.PluginVersion;
                probeDetails = $"探针 {packet.Hello.PluginVersion} · PID {packet.Hello.ProcessId} · Input System {packet.Hello.InputSystemVersion}";
                ConnectionText = probeDetails;
            });
        };
        client.Disconnected += error => Dispatcher.UIThread.Post(() => { Connected = false; UpdateTrafficLog(false); Report(error); execution?.Cancel(); });
        try
        {
            UpdateTrafficLog(true);
            await client.ConnectAsync(game.Id);
            Connected = true; await client.WatchAsync(SelectedRoutine!.Create().Watch); Message = "已连接";
        }
        catch { await DisconnectAsync(); throw; }
    }
    private void UpdateTrafficLog(bool connected)
    {
        lock (journalGate)
        {
            if (!connected || !settings.WriteTrafficLog) { journal?.Dispose(); journal = null; }
            else if (journal == null)
            {
                var session = Path.Combine(sessionDirectory, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(session);
                var path = Path.Combine(session, "traffic.jsonl");
                journal = new(path, false, new UTF8Encoding(false)) { AutoFlush = true };
                LogPath = path;
            }
        }
        Notify(nameof(LogStatus)); Notify(nameof(CanOpenLogs));
    }
    private void OnTraffic(bool outgoing, string line)
    {
        lock (journalGate) journal?.WriteLine("{\"utc\":\"" + DateTime.UtcNow.ToString("O") + "\",\"direction\":\"" + (outgoing ? "out" : "in") + "\",\"packet\":" + line + "}");
        using var packet = JsonDocument.Parse(line);
        traffic.Add(new(DateTime.Now.ToString("HH:mm:ss.fff"), outgoing ? "发送 →" : "接收 ←", packet.RootElement.GetProperty("type").GetString()!, line));
    }
    private void RefreshObservation()
    {
        if (!MonitorPaused && traffic.TryRead(ref historyRevision, out var window))
        {
            while (Packets.Count > 0 && (window.Length == 0 || !ReferenceEquals(Packets[0], window[0]))) Packets.RemoveAt(0);
            foreach (var item in window.Skip(Packets.Count)) Packets.Add(item);
            if (SelectedPacket != null && !Packets.Contains(SelectedPacket)) SelectedPacket = null;
        }
        if (client?.Latest is not { } state || state.Sequence == lastSequence)
        {
            if (Connected && client?.StateAgeMs > 1500)
            { ConnectionText = client.Latest == null ? "等待游戏观测" : "观测已超时"; Notify(nameof(CanStart)); Notify(nameof(CanTest)); }
            return;
        }
        Notify(nameof(CanStart)); Notify(nameof(CanTest));
        ConnectionText = probeDetails;
        lastSequence = state.Sequence;
        CurrentPanel?.UpdateObservation(state);
        var progress = state.Fishing is { } fish
            ? $"钓场 {fish.AreaId}  /  {fish.Phase}  /  鱼篓 {fish.Count} / {fish.Capacity}\n指针 {fish.Needle:0.0}   判定区 {fish.Zone}"
            : state.MapResource is { } map
            ? $"章节 {map.PackId}  /  地图 {map.MapId}  /  预览 {map.TravelPageId}\n天赋或结算中 {map.Busy}   寻路中 {map.Navigating}"
            : $"章节 {state.Quest?.PackId.ToString() ?? "—"}  /  难度 {state.Quest?.Difficulty.ToString() ?? "—"}  /  任务 {state.Quest?.Id?.ToString() ?? "—"}\n" +
              (state.QuicklyQuest?.Objective ?? state.Quest?.Kind ?? "暂无任务页面");
        StateText = progress + "\n" +
            $"加载：{state.Loading}   等待遮罩：{state.Blocked}   前台：{state.Focused}   剧情推进：{state.QuicklyQuest?.Busy.ToString() ?? "—"}\n" +
            $"战斗开始：{state.Battle?.Started}   自动战斗：{state.Battle?.Auto}   战斗结束：{state.Battle?.Ended}\n" +
            $"输入接管：{state.InputActive}   虚拟鼠标绑定：{state.VirtualMouseBound}\n" +
            $"{state.Width} × {state.Height}   帧 {state.Frame}   观测 #{state.Sequence}\n{state.InputModule}";
        RawState = Pretty(JsonSerializer.Serialize(state, WireJson.Default.Observation));
        var selection = SelectedTarget?.Id;
        Targets.Clear();
        foreach (var (id, ui) in state.Ui)
        {
            var scroll = UiTarget.IsScrollArea(id);
            var label = scroll ? (ui.CanDrag() ? "可拖动" : "不可拖动") : ui.Clickable ? "可点击" : "被遮挡或禁用";
            Targets.Add(new(id, label, $"{ui.X:0}, {ui.Y:0}", !scroll && ui.Clickable));
        }
        SelectedTarget = Targets.FirstOrDefault(target => target.Id == selection);
    }
    public async Task StartAsync()
    {
        if (!CanStart) throw new InvalidOperationException("请先连接探针并满足当前任务的启动条件");
        var routine = SelectedRoutine!.Create();
        settings.Execution.Validate();
        IsRunning = true; Phase = "执行中"; execution = new();
        var activeRunner = new RoutineRunner(client!); runner = activeRunner;
        activeRunner.Updated += status => Dispatcher.UIThread.Post(() => ShowRoutineStatus(status, activeRunner.Paused));
        SelectedRoutine.Panel.UpdateStatus(null);
        try { running = runner.RunAsync(routine, settings.Execution, execution.Token); await running; }
        finally { IsRunning = false; SelectedRoutine.Panel.UpdateStatus(null); UpdatePanelSettings(); execution.Dispose(); execution = null; runner = null; running = null; Notify(nameof(PauseLabel)); }
    }
    internal void ShowRoutineStatus(RoutineStatus status, bool paused = false)
    {
        SelectedRoutine?.Panel.UpdateStatus(IsRunning || status is FishingStatus ? status : null);
        Phase = status.Phase switch { "completed" => "已完成", "faulted" => "异常停止", "stopped" => "已停止", _ => paused ? "已暂停" : "执行中" };
        Message = status.Message;
    }
    public async Task StopAsync()
    {
        execution?.Cancel();
        if (running != null) await running;
        else if (IsRunning && client?.Connected == true) await client.CommandAsync(new() { Kind = "release" });
    }
    private async Task TestInputAsync(InputCommand command)
    {
        if (!CanTest || client?.Latest is not { } state) throw new InvalidOperationException("连接探针并停止任务后才能测试输入");
        if (client.StateAgeMs > 1500) throw new InvalidOperationException("观测已超时");
        if (command.Kind == "click" && command.Target != null && UiTarget.IsScrollArea(command.Target))
            throw new InvalidOperationException("该区域仅用于拖动，请选择具体的列表项进行点击测试");
        IsRunning = true;
        try
        {
            command.Width = state.Width; command.Height = state.Height;
            await client.CommandAsync(new() { Kind = "begin" });
            var receipt = await client.CommandAsync(command);
            Message = receipt.Interrupted ? "点击已被打断" : "输入已完成";
        }
        finally { try { if (client.Connected) await client.CommandAsync(new() { Kind = "release" }); } finally { IsRunning = false; } }
    }
    public async Task DisconnectAsync()
    {
        await StopAsync();
        if (client != null) { await client.DisposeAsync(); client = null; }
        UpdateTrafficLog(false);
        Connected = false; LoadedVersion = "未连接"; ConnectionText = "未连接探针"; lastSequence = -1;
        Targets.Clear(); StateText = "等待游戏观测"; RawState = "";
        CurrentPanel?.UpdateObservation(null);
    }
    public async Task ShutdownAsync() { timer.Stop(); await DisconnectAsync(); settings.Save(this.settingsFile); }
    public void Report(Exception error) { Message = error.Message; Phase = "需要处理"; }
    private static string Pretty(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true })) document.RootElement.WriteTo(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
