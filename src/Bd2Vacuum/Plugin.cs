using Bd2Vacuum.Loader;
using UnityInput = Bd2Vacuum.Game.UnityInput;
using Bd2Vacuum.Game;
using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin : IRuntime
{
    private IHost host = null!;
    private readonly GameReader reader = new();
    private readonly FocusAudio audio = new();
    private CollectibleHighlight collectibles = null!;
    private readonly TaskRunner runner = new();
    private readonly BackgroundWork<MapLeg[]> search = new();
    private readonly BackgroundWork<FieldPlan> solving = new();
    private readonly BackgroundWork<EquipmentCostEstimate> estimate = new();
    private readonly Queue<string> history = new();
    private AppSettings settings = new(), draft = new(), applied = new();
    private IRoutine routine = null!;
    private GameFrame? latest;
    private UnityInput? input;
    private string lastStatus = "";
    private bool pausing, testing, settingsChanged;
    private float nextRead, lastTick, sentAt;
    private Action? request;
    private string? logFile;
    private TaskKind selected;

    public void Initialize(IHost owner, PanelState state)
    {
        host = owner;
        if (typeof(PackManager).Assembly.ManifestModule.ModuleVersionId.ToString("D") != PluginInfo.GameMvid)
            throw new InvalidOperationException("游戏程序集与业务模块不匹配");
        settings = AppSettings.Load();
        shortcuts = ReadShortcuts(settings);
        draft = AppSettings.Parse(settings.Serialize());
        SelectTask(Enum.TryParse<TaskKind>(state.TaskName, out var task) && settings.TaskOrder.Contains(task)
            ? task : settings.TaskOrder[0]);
        expanded = state.Expanded;
        hidden = state.Hidden;
        // 热重载时接续游戏内布局，首次启动使用磁盘配置。
        if (state.TaskName != null)
        {
            if (state.Positioned) draft.PanelPosition = new(state.Left, state.Top);
            draft.BarPosition = new(state.BarLeft, state.BarTop);
            draft.WindowZoom = Mathf.RoundToInt(state.Zoom * 100);
            settingsChanged = true;
        }
        tab = Math.Clamp(state.Tab, 0, Tabs.Length - 1);
        collectibles = new(reader, host.Error);
        input = new UnityInput(reader, Complete, Log, OverPanel, () => number != null);
        input.Bind(OverlayVisible);
        CounselingHint.Bind(settings.CounselingHint, host.Error);
#if BATTLE_PROBE
        BattleProbe.Bind(host.Error);
#endif
        if (state.TaskName != null) Log("已加载 " + host.VersionLabel);
        Application.focusChanged += FocusChanged;
        UpdateAudio(Application.isFocused);
    }

    private void FocusChanged(bool focused)
    {
        if (!focused)
        {
            FinishWindowDrag();
            FinishNumber();
            SaveChanges();
        }
        UpdateAudio(focused);
    }

    private void UpdateAudio(bool focused)
    {
        try { audio.SetMuted(settings.MuteOnFocusLoss && !focused); }
        catch (Exception error)
        {
            Log("失焦静音设置失败 · " + error.Message);
            host.Error(error);
        }
    }

    public bool CanReload => !runner.Running && !testing && !pausing && request == null &&
        !dragging && packDrag == 0 && taskDrag < 0 && recording == Shortcut.None && number == null && !settingsChanged &&
        !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0) && input is { CanReload: true };

    private void SelectTask(TaskKind task)
    {
        FinishNumber();
        SaveChanges();
        selected = task;
        int row = Array.IndexOf(settings.TaskOrder, task) * TaskStep;
        taskScroll.y = Math.Clamp(taskScroll.y, row + TaskStep - TaskView, row);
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

    private BattleSolverRoutine CreateSolver() => new(solving, GameReader.CharacterName, GameReader.CostumeName,
        GameReader.GuideCell, applied.Solver);

    private void RefreshSettings()
    {
        applied = settings;
        routine = selected switch
        {
            TaskKind.Tactics => new TacticsRoutine(applied.TacticsUseOnlyCostume),
            TaskKind.BattleSolver => CreateSolver(),
            TaskKind.MainStory => new MainStoryRoutine(applied.MainStory) { CreateSolver = CreateSolver },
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
        }
        catch (Exception error) { Notify("保存失败 · " + error.Message); }
    }

    private void SaveChanges()
    {
        if (!settingsChanged) return;
        settingsChanged = false;
        try
        {
            var keys = ReadShortcuts(draft);
            var next = draft.SaveChanges(settings);
            if (next == settings) return;
            shortcuts = keys;
            var audioChanged = settings.MuteOnFocusLoss != next.MuteOnFocusLoss;
            settings = next;
            CounselingHint.SetEnabled(settings.CounselingHint);
            if (audioChanged) UpdateAudio(Application.isFocused);
            if (!runner.Running && !testing) RefreshSettings();
            if (!settings.WriteLog) logFile = null;
            nextRead = 0;
        }
        catch (Exception error)
        {
            draft = AppSettings.Parse(settings.Serialize());
            Notify("保存失败 · " + error.Message);
        }
    }

    public void Tick()
    {
        if (input == null) return;
#if BATTLE_PROBE
        long tickStart = BeginFrame();
#endif
        try
        {
            float now = Time.realtimeSinceStartup;
            if (audio.WaitingForBus) UpdateAudio(Application.isFocused);
            bool listen = Application.isFocused && recording == Shortcut.None && number == null;
            if (!Application.isFocused) recording = Shortcut.None;
            else if (recording != Shortcut.None) RecordShortcut();
            SaveChanges();
            collectibles.Update(now, settings.CollectibleHighlight);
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
            if (listen && request == null && shortcuts.Solve != KeyCode.None && Input.GetKeyDown(shortcuts.Solve))
                request = SolveAndExecute;
            if (listen && settings.RightClickBack && packDrag == 0) input.RightClickBack();
            var action = request;
            request = null;
            action?.Invoke();
            input.Update();
            if (pausing && !input.Pending) Pause();
#if BATTLE_PROBE
            PollBattleProbe(now);
#endif
            if (testing || input.Pending || now < nextRead) return;
            bool active = runner.Running && !runner.Paused;
            if (!active && !expanded) return;
            nextRead = now + (active ? routine is FishingRoutine ? 0.04f : 0.1f : 0.35f);
#if BATTLE_PROBE
            long readStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            latest = reader.Read(routine, active && selected == TaskKind.MapResource && input.DirectionKeys);
#if BATTLE_PROBE
            readTicks = System.Diagnostics.Stopwatch.GetTimestamp() - readStart;
#endif
            if (runner.Running && latest.MapResource is { Skills.Length: > 0 } map)
                mapBarText = map.StatusBarText();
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
            host.Error(error);
            nextRead = Time.realtimeSinceStartup + 2;
        }
#if BATTLE_PROBE
        finally { updateTicks = System.Diagnostics.Stopwatch.GetTimestamp() - tickStart; }
#endif
    }

    private void SolveAndExecute()
    {
        if (runner.Running || testing || input == null || input.Pending) return;
        if (selected != TaskKind.BattleSolver)
        {
            SelectTask(TaskKind.BattleSolver);
            tab = 0;
        }
        var solver = (BattleSolverRoutine)routine;
        solver.Mode = arrangeOnly ? SolverMode.Arrange : SolverMode.Execute;
        StartTask();
    }

    private void StartTask()
    {
        if (runner.Running || testing || input == null) return;
        latest = reader.Read(routine, false);
        if (routine.CheckStart(latest) is { } error)
        {
            if (routine is BattleSolverRoutine solver) solver.Mode = SolverMode.Search;
            Notify(error);
            return;
        }
        mapBarText = latest.MapResource?.StatusBarText() ?? "";
        runner.Start(routine, latest, applied.Execution);
        input.Begin();
        if (routine is TacticsRoutine && latest.Tactics?.Ready == true) input.ManualBattle();
        if (routine is MainStoryRoutine { UseBattleSolver: true })
        {
            if (latest.Battle?.Playing == true) input.RememberAutoSettings();
            else input.ManualBattle();
        }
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
            solving.Dispose();
            Notify("已暂停");
        }
        else
        {
            input.Begin();
            if (routine is TacticsRoutine or MainStoryRoutine { UseBattleSolver: true } or BattleSolverRoutine { Executing: true })
                input.ManualBattle();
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
        solving.Dispose();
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
            settings.WriteLog = draft.WriteLog = false;
            ShowFeedback("日志写入失败 · " + error.Message);
            host.Error(error);
        }
    }

    public Task Shutdown(PanelState state)
    {
        Application.focusChanged -= FocusChanged;
        FinishWindowDrag();
        FinishNumber();
        SaveChanges();
        UpdateAudio(true);
        request = null;
        runner.Stop();
        var jobs = Task.WhenAll(search.Drain(), estimate.Drain(), solving.Drain());
        if (font != null) UnityEngine.Object.Destroy(font);
        font = null;
        if (input != null)
        {
#if BATTLE_PROBE
            try { BattleProbe.Unbind(); }
            catch (Exception error) { host.Error(error); }
#endif
            collectibles.Update(0, false);
            try { CounselingHint.Unbind(); }
            finally { input.Dispose(); }
            input = null;
            state.Expanded = expanded;
            state.Hidden = hidden;
            state.TaskName = selected.ToString();
            state.Tab = tab;
            state.Positioned = draft.PanelPosition != null;
            state.Left = draft.PanelPosition?.X ?? 0;
            state.Top = draft.PanelPosition?.Y ?? 0;
            state.BarLeft = draft.BarPosition.X;
            state.BarTop = draft.BarPosition.Y;
            state.Zoom = draft.WindowZoom / 100f;
            state.Draft = null;
        }
        return jobs;
    }
}
