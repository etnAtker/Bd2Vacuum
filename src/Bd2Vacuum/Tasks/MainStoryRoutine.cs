namespace Bd2Vacuum;

public sealed class MainStoryRoutine(MainStorySettings settings) : IRoutine
{
    public string Name => "自动主线探索";
    internal bool UseBattleSolver => settings.UseBattleSolver;
    internal Func<BattleSolverRoutine>? CreateSolver { get; init; }
    public string? CheckStart(GameFrame observation) => observation.Quest == null ? "请进入主线章节" : null;

    public IRoutineSession CreateSession(GameFrame initial, ExecutionSettings execution)
    {
        if (CheckStart(initial) is { } error) throw new InvalidOperationException(error);
        var scope = (initial.Quest!.PackId, initial.Quest.Difficulty);
        SolverSession? session = null;
        var story = new RoutineMachine(CreateDefinition(() => session?.Submitted == true), execution, state =>
        {
            if (state.Battle?.LoseVisible == true) return "战斗失败，请手动处理";
            return state.Quest != null && (state.Quest.PackId, state.Quest.Difficulty) != scope
                ? "章节或难度已变化，任务已停止" : null;
        });
        if (!UseBattleSolver) return story;
        session = new SolverSession(story, CreateSolver ?? throw new InvalidOperationException("主线缺少战斗求解器"),
            execution with { });
        return session;
    }

    // 主线始终检查任务范围、阶段超时和结算。每场战斗独立求解，战斗结束后交回主线。
    private sealed class SolverSession(RoutineMachine story, Func<BattleSolverRoutine> create, ExecutionSettings execution)
        : IRoutineSession
    {
        private IRoutineSession? battle;
        private IRoutineSession? sender;
        private bool submitting;
        internal bool Submitted { get; private set; }
        public RoutineStatus Status => !story.Finished && battle != null && story.Status.Phase == "running"
            ? new("battle", "running", battle.Status.Message) : story.Status;
        public bool Finished => story.Finished;

        public GameAction? Advance(long now, GameFrame frame)
        {
            if (Finished || sender != null) return null;
            var action = story.Advance(now, frame);
            if (story.Status.State != "battle")
            {
                battle?.Stop();
                battle = null;
                Submitted = false;
            }
            if (action != null)
            {
                if (action.Target == "battle.auto") action.Tactics = frame.Tactics;
                sender = story;
                return action;
            }
            if (story.Status is not { State: "battle", Phase: "running" } || battle?.Finished == true ||
                frame.Battle?.WinVisible == true || !Submitted && HasStory(frame)) return null;
            if (battle == null)
            {
                if (frame.Loading || frame.Blocked || frame.Tactics is not { Ready: true }) return null;
                var solver = create();
                solver.Mode = SolverMode.Execute;
                if (solver.CheckStart(frame) is { } error) { Fail(error); return null; }
                battle = solver.CreateSession(frame, execution);
            }
            action = battle.Advance(now, frame);
            submitting = action?.Target == "tactics.start";
            if (battle.Finished && battle.Status.Phase != "completed") story.Fail(battle.Status.Message);
            if (action != null) sender = battle;
            return action;
        }

        public void ActionCompleted(long afterSequence, bool interrupted)
        {
            sender?.ActionCompleted(afterSequence, interrupted);
            if (submitting && !interrupted) Submitted = true;
            submitting = false;
            sender = null;
            if (battle?.Finished == true && battle.Status.Phase != "completed") story.Fail(battle.Status.Message);
        }

        public void ResetObservations() { story.ResetObservations(); battle?.ResetObservations(); }
        public void Fail(string message) { battle?.Fail(message); story.Fail(message); }
        public void Stop() { battle?.Stop(); story.Stop(); }
    }

    public RoutineDefinition CreateDefinition() => CreateDefinition(() => false);

    private RoutineDefinition CreateDefinition(Func<bool> submitted)
    {
        settings.Validate();
        bool solve = UseBattleSolver;
        StateDefinition[] states =
        [
            new("locate", "定位当前阶段", false, settings.LocateTimeoutSeconds * 1000L,
            [
                new("reward", HasReward),
                new("settlement", state => state.Battle?.WinVisible == true),
                new("battle-entry", state => state.Battle?.Playing == true),
                new("completed", state => state.Quest?.Complete == true && state.Battle?.Playing == false &&
                    RoutineMachine.Absent("reward.close", state) && RoutineMachine.Absent("battle.winExit", state)),
                new("exploration", HasExploration),
                new("exploration", state => RoutineMachine.CanClick("field.quicklyQuest", state),
                    "field.quicklyQuest", HasExploration)
            ]),
            new("exploration", "快速探索", false, settings.ExplorationTimeoutSeconds * 1000L,
            [
                new("reward", HasReward),
                new("completed", state => state.Quest?.Complete == true && state.Battle?.Playing == false &&
                    RoutineMachine.Absent("reward.close", state)),
                new("story", state => state.QuicklyQuest?.Busy == true),
                new("story", state => MatchesQuest(state) && RoutineMachine.CanClick("quicklyQuest.auto", state),
                    "quicklyQuest.auto", state => state.QuicklyQuest?.Busy == true || HasReward(state) || state.Has("quicklyQuest.battle")),
                new("battle-entry", state => MatchesQuest(state) && RoutineMachine.CanClick("quicklyQuest.battle", state),
                    "quicklyQuest.battle", state => state.Battle?.Playing == true || HasStory(state))
            ]),
            new("story", "剧情推进", false, settings.StoryTimeoutSeconds * 1000L,
            [
                new("reward", HasReward),
                new("exploration", state => state.QuicklyQuest?.Busy == false && state.QuicklyQuest.SelectedQuestId != null &&
                    state.QuicklyQuest.SelectedQuestId == state.Quest?.Id &&
                    (RoutineMachine.CanClick("quicklyQuest.auto", state) || RoutineMachine.CanClick("quicklyQuest.battle", state)))
            ]),
            new("battle-entry", "战斗准备", false, settings.BattleEntryTimeoutSeconds * 1000L,
            [
                new("settlement", state => state.Battle?.WinVisible == true),
                new("battle-entry", state => RoutineMachine.CanClick("story.skipConfirm", state),
                    "story.skipConfirm", state => RoutineMachine.Absent("story.skipConfirm", state)),
                new("battle-entry", state => !HasSkipPopup(state) && RoutineMachine.CanClick("story.skip", state),
                    "story.skip", state => state.Has("story.skipConfirm") || RoutineMachine.Absent("story.skip", state)),
                new("battle", state => !HasStory(state) && (solve
                    ? state.Battle is { Playing: true, Auto: false } && state.Tactics?.Ready == true
                    : state.Battle?.Started == true)),
                SetAuto("battle-entry", !solve)
            ]),
            new("battle", solve ? "战斗求解" : "自动战斗", false, settings.BattleTimeoutSeconds * 1000L,
            [
                new("settlement", state => state.Battle?.WinVisible == true),
                // 战斗盘面可能先于对话就绪。首回合提交前遇到迟到的剧情，退回准备阶段并重新读取盘面。
                new("battle-entry", state => solve && !submitted() && HasStory(state)),
                .. solve ? Array.Empty<Transition>() : [SetAuto("battle", true)]
            ]),
            new("settlement", "战斗胜利结算", false, settings.SettlementTimeoutSeconds * 1000L,
            [
                new("returning", state => RoutineMachine.CanClick("battle.winExit", state),
                    "battle.winExit", state => state.Battle?.Playing == false)
            ]),
            new("returning", "返回探索", false, settings.ReturnTimeoutSeconds * 1000L,
            [
                new("reward", HasReward),
                new("exploration", state => RoutineMachine.CanClick("quicklyQuest.auto", state) || RoutineMachine.CanClick("quicklyQuest.battle", state)),
                new("locate", state => RoutineMachine.CanClick("field.quicklyQuest", state))
            ]),
            new("reward", "领取奖励", false, settings.RewardTimeoutSeconds * 1000L,
            [
                new("exploration", state => RoutineMachine.CanClick("reward.close", state),
                    "reward.close", state => RoutineMachine.Absent("reward.close", state))
            ]),
            new("completed", "当前章节难度已完成", true, 1, [])
        ];
        return new("locate", states.ToDictionary(state => state.Id));
    }

    private static bool HasReward(GameFrame state) => state.Has("reward.close");
    private static bool HasExploration(GameFrame state) => state.Has("quicklyQuest.auto") || state.Has("quicklyQuest.battle");
    private static bool MatchesQuest(GameFrame state) => state.QuicklyQuest?.Busy == false && state.Quest != null &&
        state.QuicklyQuest.SelectedQuestId != null && state.QuicklyQuest.SelectedQuestId == state.Quest.Id &&
        state.QuicklyQuest.Difficulty == state.Quest.Difficulty;
    private static bool HasSkipPopup(GameFrame state) =>
        state.VisibleUi.Contains("StorySkipPopupUI") || state.Has("story.skipConfirm");
    internal static bool HasStory(GameFrame state) =>
        state.VisibleUi.Contains("SimpleBalloonUI") || HasSkipPopup(state) || state.Has("story.skip");
    private static Transition SetAuto(string next, bool enabled) => new(next,
        state => state.Battle is { Playing: true, Ended: false } battle && battle.Auto != enabled &&
            (next != "battle-entry" || !HasStory(state)) && RoutineMachine.CanClick("battle.auto", state),
        "battle.auto", state => state.Battle?.Auto == enabled || state.Battle?.WinVisible == true ||
            next == "battle-entry" && HasStory(state));
}
