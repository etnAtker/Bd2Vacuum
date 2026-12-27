#if BATTLE_PROBE
using Bd2Vacuum.Game;
using Newtonsoft.Json;
using System.Diagnostics;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private float nextProbe;
    private IEnumerator<int>? tableExport;
    private bool sampling;
    private TaskKind previousTask;
    private string? sampleMessage;

    // 每帧只累计计时。查询时结算上一个完整帧，排除诊断响应本身的开销。
    private long frameStart, updateTicks, drawTicks, readTicks;
    private int frames, focusedFrames, runningFrames, panelFrames, collections = GC.CollectionCount(0);
    private Timing intervals, updates, draws, reads, pluginTime;

    private struct Timing
    {
        private long sum, peak;
        private int count, over25, over50;

        internal void Add(long ticks)
        {
            sum += ticks;
            peak = Math.Max(peak, ticks);
            count++;
            if (ticks > Stopwatch.Frequency / 40) over25++;
            if (ticks > Stopwatch.Frequency / 20) over50++;
        }

        internal object Report()
        {
            double ms = 1000d / Stopwatch.Frequency;
            return new { count, meanMs = sum * ms / Math.Max(count, 1), maxMs = peak * ms, over25, over50 };
        }
    }

    private long BeginFrame()
    {
        long now = Stopwatch.GetTimestamp();
        if (frameStart != 0)
        {
            intervals.Add(now - frameStart);
            updates.Add(updateTicks);
            draws.Add(drawTicks);
            pluginTime.Add(updateTicks + drawTicks);
            if (readTicks > 0) reads.Add(readTicks);
            frames++;
            if (UnityEngine.Application.isFocused) focusedFrames++;
            if (runner.Running) runningFrames++;
            if (expanded) panelFrames++;
        }
        updateTicks = drawTicks = readTicks = 0;
        return frameStart = now;
    }

    private object Performance()
    {
        int gc = GC.CollectionCount(0);
        var report = new
        {
            task = selected.ToString(), frames, focusedFrames, runningFrames, panelFrames,
            target = UnityEngine.Application.targetFrameRate, vsync = UnityEngine.QualitySettings.vSyncCount,
            gc = gc - collections, frame = intervals.Report(), plugin = pluginTime.Report(),
            update = updates.Report(), draw = draws.Report(), read = reads.Report()
        };
        collections = gc;
        frameStart = frames = focusedFrames = runningFrames = panelFrames = 0;
        intervals = updates = draws = reads = pluginTime = default;
        return report;
    }

    private sealed record PlanMove(int Character, int Cell, int Costume, int Burst = 0, bool Pet = false);
    private sealed record ProbePlan(int Group, int Stage, PlanMove[][] Turns);

    private static TacticsMove[][] ReadMoves(ProbePlan plan)
    {
        if (plan.Turns.Length == 0) throw new InvalidDataException("方案没有行动");
        return plan.Turns.Select(turn =>
        {
            if (turn.Length == 0 || turn.Any(m => m.Cell is < 0 or >= 12 || m.Costume < -1 ||
                    m.Burst is < 0 or > 3 || m.Costume <= 0 && m.Burst != 0) ||
                turn.Select(m => m.Cell).Distinct().Count() != turn.Length ||
                turn.Select(m => m.Character).Distinct().Count() != turn.Length)
                throw new InvalidDataException("方案的角色、格号或行动无效");
            return turn.Select(m => new TacticsMove(GameReader.CharacterName(m.Character), GameReader.GuideCell(m.Cell),
                m.Costume switch { -1 => "repel", 0 => "damage", _ => "skills" },
                m.Costume <= 0 || m.Pet ? null : GameReader.CostumeName(m.Costume), m.Pet, m.Burst, m.Pet ? m.Character : 0)).ToArray();
        }).ToArray();
    }

    private void PollBattleProbe(float now)
    {
        if (BattleProbe.Active && BattleProbe.Error is { } failure)
        {
            if (sampling) Stop("采样失败 · " + failure);
            if (!sampling) BattleProbe.Stop();
        }
        if (sampling && !runner.Running)
        {
            BattleProbe.Stop();
            sampling = false;
            sampleMessage = runner.Status?.Message;
            if (selected == TaskKind.Tactics) SelectTask(previousTask);
        }
        string command;
        if (tableExport != null) command = "export-all-tables";
        else
        {
            if (now < nextProbe) return;
            nextProbe = now + 0.25f;
            var path = Path.Combine(ProbePaths.Directory, "request.txt");
            if (!File.Exists(path)) return;
            command = File.ReadAllText(path).Trim();
            File.Delete(path);
        }
        string? error = null;
        GameFrame? frame = null;
        object? story = null;
        try
        {
            if (command == "stop" && (sampling || routine is BattleSolverRoutine)) Stop();
            else if (command == "off" && !sampling) BattleProbe.Stop();
            else if (command is not ("status" or "perf"))
            {
                if (BattleProbe.Active) error = "请先结束当前采样";
                else if (!CanReload) error = "请等待任务及输入结束";
                else if (command == "arm") BattleProbe.Start();
                else if (command == "export-immunity") GameReader.ExportCostumeImmunity();
                else if (command == "export-tables") GameReader.ExportBattleTables();
                else if (command == "export-all-tables")
                {
                    tableExport ??= GameReader.ExportAllBattleTables();
                    if (tableExport.MoveNext()) return;
                }
                else if (command is "snapshot-field" or "arm-field")
                {
                    frame = reader.Read(new BattleSolverRoutine(solving, GameReader.CharacterName,
                        GameReader.CostumeName, GameReader.GuideCell, applied.Solver), false);
                    if (frame.Tactics is not { Ready: true, Capture: { } capture } || frame.Loading || frame.Blocked)
                        error = BattleSolverRoutine.PreparationHint;
                    else if (command == "arm-field")
                    {
                        if (frame.Tactics.Turn != 1) error = "请停在首个我方准备回合";
                        else BattleProbe.Start(fieldBattle: frame.Tactics.Group == 0);
                    }
                    else File.WriteAllText(Path.Combine(ProbePaths.Directory, "field.json"), capture().ToString(Formatting.None));
                }
                else if (command is "solve-field" or "arrange-field" or "play-field")
                {
                    if (selected != TaskKind.BattleSolver) SelectTask(TaskKind.BattleSolver);
                    var solver = (BattleSolverRoutine)routine;
                    solver.Mode = command == "solve-field" ? SolverMode.Search :
                        command == "arrange-field" ? SolverMode.Arrange : SolverMode.Execute;
                    frame = reader.Read(solver, false);
                    error = solver.CheckStart(frame);
                    if (error == null && command != "solve-field" && !solver.Current(frame.Tactics!))
                        error = "请先对当前战斗求解";
                    if (error == null)
                    {
                        if (command == "play-field")
                        {
                            BattleProbe.Start(fieldBattle: frame.Tactics!.Group == 0);
                            sampling = true;
                        }
                        StartTask();
                    }
                    solver.Mode = SolverMode.Search;
                }
                else if (int.TryParse(command, out int stage) || command is "play" or "resume")
                {
                    ProbePlan? plan = null;
                    if (command is "play" or "resume")
                    {
                        plan = JsonConvert.DeserializeObject<ProbePlan>(File.ReadAllText(Path.Combine(ProbePaths.Directory, "plan.json")))
                            ?? throw new InvalidDataException("缺少方案");
                        stage = plan.Stage;
                    }
                    var sample = new TacticsRoutine(plan == null && settings.TacticsUseOnlyCostume, stage)
                        { ProbeMoves = plan == null ? null : ReadMoves(plan) };
                    frame = reader.Read(sample, false);
                    error = sample.CheckStart(frame);
                    if (command == "play" && (frame.Tactics?.Group != plan!.Group || !frame.Tactics.Board))
                        error = "请在对应组的教材列表启动方案";
                    if (command == "resume" && (frame.Tactics is not { Ready: true } state ||
                        state.Group != plan!.Group || state.Stage != stage || state.Turn / 2 >= plan.Turns.Length))
                        error = "需要对应关卡的我方准备回合和包含当前回合的完整方案";
                    if (error == null)
                    {
                        BattleProbe.Start();
                        previousTask = selected;
                        sampling = true;
                        SelectTask(TaskKind.Tactics);
                        routine = sample;
                        StartTask();
                    }
                }
                else error = "未知采样指令";
            }
            if (command is not ("perf" or "export-tables" or "export-all-tables"))
                frame ??= reader.Read(routine is BattleSolverRoutine ? routine : new TacticsRoutine(), false);
            if (command == "status" && frame?.Battle?.Playing == true && MainStoryRoutine.HasStory(frame))
                story = new
                {
                    skip = RoutineMachine.CanClick("story.skip", frame),
                    confirm = RoutineMachine.CanClick("story.skipConfirm", frame)
                };
        }
        catch (Exception e)
        {
            error = e.ToString();
            if (sampling) Stop(e.Message);
        }
        tableExport?.Dispose();
        tableExport = null;
        var t = frame?.Tactics;
        var response = new
        {
            command, error, captureError = BattleProbe.Error, active = BattleProbe.Active,
            performance = command == "perf" ? Performance() : null,
            running = runner.Running, message = runner.Status?.Message ?? sampleMessage,
            ui = frame?.VisibleUi, frame?.Loading, frame?.Blocked, frame?.Battle, story,
            solver = (routine as BattleSolverRoutine)?.Plan,
            tactics = t == null ? null : new { t.Group, t.Stage, t.Board, t.Popup, t.Ready, t.Turn, t.Sp, t.Cleared, t.Units,
                t.Auto, t.AutoSkill, t.AutoBurst, t.FieldId }
        };
        File.WriteAllText(Path.Combine(ProbePaths.Directory, "response.json"), JsonConvert.SerializeObject(response));
    }
}
#endif
