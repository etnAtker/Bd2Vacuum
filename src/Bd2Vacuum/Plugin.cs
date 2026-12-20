using BepInEx;
using UnityInput = Bd2Vacuum.Game.UnityInput;
using Bd2Vacuum.Game;
using UnityEngine;

namespace Bd2Vacuum;

[BepInPlugin(PluginId, "棕色吸尘器", PluginInfo.Version)]
public sealed partial class Plugin : BaseUnityPlugin
{
    public const string PluginId = "io.github.bd2vacuum";
    private readonly GameReader reader = new();
    private readonly TaskRunner runner = new();
    private readonly BackgroundWork<MapLeg[]> search = new();
    private readonly BackgroundWork<EquipmentCostEstimate> estimate = new();
    private readonly Queue<string> history = new();
    private AppSettings settings = new(), draft = new(), applied = new();
    private IRoutine routine = null!;
    private GameFrame? latest;
    private UnityInput? input;
    private string lastStatus = "";
    private bool pausing, testing, failed;
    private float nextRead, lastTick, sentAt;
    private Action? request;
    private string? logFile;
    private TaskKind selected;

    private void Awake()
    {
        try
        {
            var actual = typeof(PackManager).Assembly.ManifestModule.ModuleVersionId.ToString("D");
            if (actual != PluginInfo.GameMvid)
                throw new InvalidOperationException($"游戏程序集不匹配，插件已停用。需要 {PluginInfo.GameMvid}，实际 {actual}");
            settings = AppSettings.Load();
            shortcuts = ReadShortcuts(settings);
            draft = AppSettings.Parse(settings.Serialize());
            SelectTask(settings.TaskOrder[0]);
            Logger.LogInfo($"棕色吸尘器 {PluginInfo.Version} · 游戏 {actual} · {settings.ToggleKey} 控制台");
        }
        catch (Exception error) { failed = true; Logger.LogError(error); }
    }

    private void OnEnable()
    {
        if (failed || input != null) return;
        try { input = new UnityInput(reader, Complete, Log, OverPanel); }
        catch (Exception error) { failed = true; Logger.LogError(error); }
    }

    private void SelectTask(TaskKind task)
    {
        selected = task;
        confirmTest = null;
        runner.Clear();
        latest = null;
        scroll = Vector2.zero;
        nextRead = 0;
        lastStatus = "";
        RefreshSettings();
        startHint = "";
        feedbackUntil = 0;
    }

    private void RefreshSettings()
    {
        applied = settings;
        routine = selected switch
        {
            TaskKind.MainStory => new MainStoryRoutine(applied.MainStory),
            TaskKind.EquipmentCollection => new EquipmentCollectionRoutine(applied.EquipmentCollection),
            TaskKind.MapResource => new MapResourceRoutine(applied.MapResource) { Search = search },
            TaskKind.Fishing => new FishingRoutine(applied.Fishing),
            _ => throw new InvalidOperationException("未知任务")
        };
        estimate.Dispose();
        costs = null;
        plan = null;
    }

    private void MoveTask(int from, int to)
    {
        try
        {
            settings.MoveTask(from, to);
            draft.TaskOrder = settings.TaskOrder;
            Notify("任务顺序已保存");
        }
        catch (Exception error) { Notify("保存失败 · " + error.Message); }
    }

    private void Save()
    {
        try
        {
            var keys = ReadShortcuts(draft);
            draft.Save();
            shortcuts = keys;
            settings = AppSettings.Parse(draft.Serialize());
            if (!runner.Running) RefreshSettings();
            if (!settings.WriteLog) logFile = null;
            Notify("配置已保存");
            nextRead = 0;
        }
        catch (Exception error) { Notify("保存失败 · " + error.Message); }
    }

    private void Update()
    {
        if (input == null) return;
        try
        {
            float now = Time.realtimeSinceStartup;
            bool listen = Application.isFocused && recording == Shortcut.None;
            if (!Application.isFocused) recording = Shortcut.None;
            else if (!listen) RecordShortcut();
            if (listen && Input.GetKeyDown(shortcuts.Stop))
            {
                request = null;
                Stop();
                return;
            }
            if (input.Active && (now - lastTick > 2 || input.Pending && now - sentAt > 5))
                throw new TimeoutException("执行中断或输入超时，已释放输入");
            lastTick = now;
            if (listen && Input.GetKeyDown(shortcuts.Toggle)) TogglePanel();
            input.Bind(OverlayVisible);
            if (listen && Input.GetKeyDown(shortcuts.Pause)) Pause();
            var action = request;
            request = null;
            action?.Invoke();
            input.Update();
            if (pausing && !input.Pending) Pause();
            if (testing || input.Pending || now < nextRead) return;
            bool active = runner.Running && !runner.Paused;
            if (!active && !expanded) return;
            nextRead = now + (active ? routine is FishingRoutine ? 0.04f : 0.1f : 0.35f);
            latest = reader.Read(routine, active && selected == TaskKind.MapResource && input.DirectionKeys);
            if (expanded) RefreshPanel(latest);
            if (!active || input.CancelPointer || input.HoldingMouse) return;
            var command = runner.Tick(latest);
            ReportStatus();
            if (!runner.Running) { Release(); return; }
            if (command != null) Send(command);
        }
        catch (Exception error)
        {
            Stop(error.Message);
            Logger.LogError(error);
            nextRead = Time.realtimeSinceStartup + 2;
        }
    }

    private void StartTask()
    {
        if (runner.Running || testing || input == null) return;
        latest = reader.Read(routine, false);
        if (routine.CheckStart(latest) is { } error) { Notify(error); return; }
        runner.Start(routine, latest, applied.Execution);
        input.Begin();
        nextRead = 0;
        lastStatus = "";
        feedbackUntil = 0;
        Log("开始 · " + routine.Name);
    }

    private void Send(GameAction command)
    {
        sentAt = Time.realtimeSinceStartup;
        Log($"{command.Kind} · {command.Target ?? command.Key}");
        input!.Execute(command);
    }

    private void Test(GameAction command)
    {
        if (runner.Running || testing || input == null) return;
        testing = true;
        command.Width = Screen.width;
        command.Height = Screen.height;
        command.HoldMs = applied.Execution.HoldMs;
        input.Begin();
        Send(command);
    }

    private void Complete(bool success, string? error, bool interrupted)
    {
        if (!success && !interrupted) { Stop(error ?? "输入未完成"); return; }
        if (testing) { Release(); Notify(error ?? "测试完成"); return; }
        runner.Complete(Time.frameCount, interrupted);
        if (error != null) Notify(error);
        ReportStatus();
        if (!runner.Running) Release();
        nextRead = 0;
    }

    private void Pause()
    {
        if (!runner.Running || input == null) return;
        if (input.Pending) { pausing = true; Log("正在暂停"); return; }
        pausing = false;
        if (!runner.Paused)
        {
            runner.Pause(true);
            input.Release();
            search.Dispose();
            Notify("已暂停");
        }
        else
        {
            input.Begin();
            runner.Pause(false);
            nextRead = 0;
            feedbackUntil = 0;
            Log("继续执行");
        }
    }

    private void Release()
    {
        pausing = testing = false;
        search.Dispose();
        input?.Release();
        if (!ReferenceEquals(settings, applied)) RefreshSettings();
    }
    private void Stop(string? error = null)
    {
        runner.Stop(error);
        Release();
        Notify(error ?? runner.Status?.Message ?? "已停止");
    }

    private void ReportStatus()
    {
        if (runner.Status is not { } status || status.Message == lastStatus) return;
        lastStatus = status.Message;
        if (runner.Running) Log(lastStatus);
        else Notify(lastStatus);
    }

    private void Notify(string text)
    {
        ShowFeedback(text);
        Log(text);
    }

    private void Log(string text)
    {
        string entry = $"{DateTime.Now:HH:mm:ss}  {text}";
        if (history.Count >= 300) history.Dequeue();
        history.Enqueue(entry);
        if (!settings.WriteLog) return;
        try
        {
            if (logFile == null)
            {
                string path = Path.Combine(AppSettings.DirectoryPath, "logs");
                Directory.CreateDirectory(path);
                logFile = Path.Combine(path, $"session-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            }
            File.AppendAllText(logFile, entry + Environment.NewLine);
        }
        catch (Exception error)
        {
            settings.WriteLog = false;
            ShowFeedback("日志写入失败 · " + error.Message);
            Logger.LogError(error);
        }
    }

    private void OnDisable()
    {
        request = null;
        recording = Shortcut.None;
        dragging = false;
        taskDrag = -1;
        runner.Stop();
        search.Dispose();
        estimate.Dispose();
        input?.Dispose();
        input = null;
        if (font != null) Destroy(font);
        font = null;
    }
    private void OnApplicationQuit() => OnDisable();
}
