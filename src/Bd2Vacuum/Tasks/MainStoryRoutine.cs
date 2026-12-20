namespace Bd2Vacuum;

public sealed class MainStoryRoutine(MainStorySettings settings) : IRoutine
{
    public string Name => "自动主线探索";
    public string? CheckStart(GameFrame observation) => observation.Quest == null ? "请进入主线章节" : null;

    public IRoutineSession CreateSession(GameFrame initial, ExecutionSettings execution)
    {
        if (CheckStart(initial) is { } error) throw new InvalidOperationException(error);
        var scope = (initial.Quest!.PackId, initial.Quest.Difficulty);
        return new RoutineMachine(CreateDefinition(), execution, state =>
        {
            if (state.Battle?.LoseVisible == true) return "战斗失败，请手动处理";
            return state.Quest != null && (state.Quest.PackId, state.Quest.Difficulty) != scope
                ? "章节或难度已变化，任务已停止" : null;
        });
    }

    public RoutineDefinition CreateDefinition()
    {
        settings.Validate();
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
                    "quicklyQuest.battle", state => state.Battle?.Playing == true)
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
                new("battle", state => state.Battle?.Started == true),
                new("battle-entry", state => RoutineMachine.CanClick("story.skipConfirm", state),
                    "story.skipConfirm", state => RoutineMachine.Absent("story.skipConfirm", state)),
                new("battle-entry", state => RoutineMachine.CanClick("story.skip", state),
                    "story.skip", state => state.Has("story.skipConfirm") || RoutineMachine.Absent("story.skip", state)),
                EnableAuto("battle-entry")
            ]),
            new("battle", "自动战斗", false, settings.BattleTimeoutSeconds * 1000L,
            [
                new("settlement", state => state.Battle?.WinVisible == true),
                EnableAuto("battle")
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
    private static Transition EnableAuto(string next) => new(next,
        state => state.Battle is { Playing: true, Auto: false, Ended: false } && RoutineMachine.CanClick("battle.auto", state),
        "battle.auto", state => state.Battle?.Auto == true);
}
