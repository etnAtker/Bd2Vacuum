using Bd2Vacuum;

if (args is ["--battle-trace", var file])
{
    try { BattleTrace.Check(file); }
    catch (Exception e)
    {
        Console.Error.WriteLine("采样核对失败 · " + e.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var routine = new MainStoryRoutine(new());
var definition = routine.CreateDefinition();
var passed = 0;
Check("任务配置具备独立业务阶段", () =>
{
    Assert(definition.Start == "locate" && definition.States.ContainsKey("exploration") &&
        definition.States.ContainsKey("story") && definition.States.ContainsKey("battle-entry") &&
        definition.States.ContainsKey("battle") && definition.States.ContainsKey("settlement") &&
        definition.States.ContainsKey("returning") && definition.States.ContainsKey("reward"), "业务阶段缺失");
    var confirm = definition.States["exploration"].Transitions.Single(t => t.Click == "quicklyQuest.battle").Confirm!;
    Assert(!confirm(State()) && confirm(new() { Battle = new() { Playing = true } }), "进入战斗确认未使用战斗事实");
});
Check("同一观测不能算作多帧", () =>
{
    var state = State(); state.Sequence = 1; state.Ui["quicklyQuest.auto"] = new() { Clickable = true };
    var machine = new RoutineMachine(definition, new());
    machine.Advance(100, state); machine.Advance(200, state); machine.Advance(300, state);
    Assert(machine.Status.State == "locate" && machine.Status.Phase == "running", "重复观测推进了阶段");
});
Check("启动时能打开探索入口", () =>
{
    var s = New(); s.State.QuicklyQuest = null; s.Show("field.quicklyQuest");
    s.ExpectAction("field.quicklyQuest"); s.Complete();
    s.State.QuicklyQuest = new() { SelectedQuestId = 1 }; s.Show("quicklyQuest.auto");
    s.WaitState("exploration");
});
Check("困难和超难首个任务可直接启动并继续推进", () =>
{
    foreach (var difficulty in new[] { 1, 2 })
    {
        var s = New();
        s.State.Quest = new() { PackId = 4, Difficulty = difficulty, Id = 1, Complete = false };
        s.State.QuicklyQuest = new() { Difficulty = difficulty, SelectedQuestId = 1 };
        s.Show("quicklyQuest.auto"); s.ExpectAction("quicklyQuest.auto"); s.Complete();
        s.State.QuicklyQuest.Busy = true; s.WaitState("story");
        s.State.Quest.Id = 2; s.State.QuicklyQuest.SelectedQuestId = 2;
        s.State.QuicklyQuest.Busy = false; s.Show("quicklyQuest.battle");
        s.WaitState("exploration"); s.ExpectAction("quicklyQuest.battle");
        Assert(!s.Machine.Finished, "首个任务后错误结束推进");
    }
});
Check("探索页选中旧任务时等待", () =>
{
    var s = New(); s.State.QuicklyQuest!.SelectedQuestId = 4; s.Show("quicklyQuest.battle"); s.Pump(15);
    Assert(s.Actions.Count == 0 && s.Machine.Status.State == "exploration", "旧选中任务被点击");
});
Check("页面难度不一致时等待", () =>
{
    var s = New(); s.State.Quest!.Difficulty = 2;
    s.State.QuicklyQuest!.Difficulty = 1; s.Show("quicklyQuest.auto"); s.Pump(15);
    Assert(s.Actions.Count == 0, "难度未对齐仍点击");
    s.State.QuicklyQuest.Difficulty = 2; s.ExpectAction("quicklyQuest.auto");
});
Check("剧情推进中不重复点击自动按钮", () =>
{
    var s = New(); s.State.QuicklyQuest!.Busy = true; s.Show("quicklyQuest.auto"); s.Pump(15);
    Assert(s.Actions.Count == 0 && s.Machine.Status.State == "story", "剧情推进中重复点击");
});
Check("全局遮罩阻止看起来可用的按钮", () =>
{
    var s = BattleButton(); s.State.Blocked = true; s.Pump(15);
    Assert(s.Actions.Count == 0, "遮挡时发送了点击");
    s.State.Blocked = false; s.ExpectAction("quicklyQuest.battle");
});
Check("奖励遮挡先处理奖励", () =>
{
    var s = New(); s.Show("reward.close", "quicklyQuest.auto");
    s.ExpectAction("reward.close");
    Assert(s.Machine.Status.State == "reward", "奖励没有进入独立阶段");
});
Check("奖励关闭点未就绪时不提前结束", () =>
{
    var s = New(); s.State.Quest!.Complete = true; s.State.QuicklyQuest = null;
    s.Show("reward.close"); s.State.Ui["reward.close"].Clickable = false; s.Pump(15);
    Assert(!s.Machine.Finished && s.Machine.Status.State == "reward", "奖励尚未就绪就结束任务");
    s.State.Ui["reward.close"].Clickable = true; s.ExpectAction("reward.close");
});
Check("战斗可以没有战前剧情", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete();
    s.Show(); s.State.Battle = new() { Playing = true, Started = true, Auto = true };
    s.WaitState("battle"); s.Pump(5);
    Assert(s.Actions.SequenceEqual(["quicklyQuest.battle"]), "直接开战时仍等待或点击剧情");
});
Check("无剧情的开战等待不依赖跳过控件", () =>
{
    var s = New(); s.State.QuicklyQuest = null; s.State.Battle = new() { Playing = true };
    s.WaitState("battle-entry"); s.Pump(10);
    s.State.Battle.Started = true; s.State.Battle.Auto = true; s.WaitState("battle");
    Assert(s.Actions.Count == 0, "等待开战时发出了无关输入");
});
Check("可选战前剧情正常跳过和确认", () =>
{
    var s = New(); s.State.QuicklyQuest = null; s.State.Battle = new() { Playing = true };
    s.Show("story.skip"); s.ExpectAction("story.skip"); s.Complete();
    s.Show("story.skipConfirm"); s.ExpectAction("story.skipConfirm"); s.Complete();
    s.Show(); s.State.Battle.Started = true; s.State.Battle.Auto = true; s.WaitState("battle");
});
Check("快速探索点战斗后对话先于战斗标记出现，先跳过再切自动战斗", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete();
    s.Show("story.skip"); s.ExpectAction("story.skip"); s.Complete();
    s.State.Battle!.Playing = true;
    s.Show("story.skipConfirm", "battle.auto"); s.ExpectAction("story.skipConfirm"); s.Complete();
    s.Show("battle.auto"); s.ExpectAction("battle.auto");
});
Check("直接开战前也能先开启游戏自动战斗", () =>
{
    var s = New(); s.State.QuicklyQuest = null; s.State.Battle = new() { Playing = true };
    s.Show("battle.auto"); s.ExpectAction("battle.auto"); s.Complete();
    s.State.Battle.Auto = true; s.State.Battle.Started = true; s.WaitState("battle");
    Assert(s.Actions.Count == 1, "无剧情的准备阶段未能开启自动战斗");
});
Check("从已开始的战斗恢复并开启自动战斗", () =>
{
    var s = New(); s.State.QuicklyQuest = null; s.State.Battle = new() { Playing = true, Started = true };
    s.Show("battle.auto"); s.ExpectAction("battle.auto"); s.Complete();
    s.State.Battle.Auto = true; s.WaitState("battle"); s.Pump(5);
    Assert(s.Actions.Count == 1, "自动战斗被重复切换");
});
Check("胜利标志早于结算按钮时等待", () =>
{
    var s = New(); s.State.QuicklyQuest = null;
    s.State.Battle = new() { Playing = true, Started = true, Auto = true, Ended = true, Result = "BRT_BLUE_WIN" };
    s.WaitState("battle"); s.Pump(5);
    s.State.Battle.WinVisible = true; s.Show("battle.winExit"); s.ExpectAction("battle.winExit");
});
Check("战斗后返回及奖励可以延迟出现", () =>
{
    var s = Winning(); s.ExpectAction("battle.winExit"); s.Complete();
    s.Show(); s.State.QuicklyQuest = null; s.State.Battle = new(); s.WaitState("returning"); s.Pump(15);
    s.Show("reward.close"); s.ExpectAction("reward.close");
});
Check("等待遮挡时不能以控件消失确认关闭", () =>
{
    var s = New(); s.Show("reward.close"); s.ExpectAction("reward.close"); s.Complete();
    s.Show(); s.State.Blocked = true; s.Pump(5);
    Assert(s.Machine.Status.Phase == "confirming", "遮挡期间错误确认奖励关闭");
    s.State.Blocked = false; s.WaitState("exploration");
});
Check("任务为空不判定完成", () =>
{
    var s = New(); s.State.Quest!.Id = null; s.State.QuicklyQuest!.SelectedQuestId = null;
    s.Show("quicklyQuest.auto"); s.State.Ui["quicklyQuest.auto"].Clickable = false; s.Pump(15);
    Assert(!s.Machine.Finished, "空任务误判完成");
});
Check("明确难度完成才结束", () =>
{
    foreach (var difficulty in new[] { 1, 2 })
    {
        var s = New(); s.State.Quest!.Difficulty = difficulty; s.State.Quest.Complete = true;
        s.State.QuicklyQuest!.Difficulty = difficulty; s.Show("quicklyQuest.auto"); s.WaitState("completed");
        Assert(s.Machine.Status.Phase == "completed" && s.Actions.Count == 0, "明确完成后仍推进任务");
    }
});
Check("回执之前的观测不能确认动作，暂停也不回退序号", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete(afterSequence: 100);
    s.State.Battle!.Playing = true; s.State.Sequence = 50; s.Machine.ResetObservations(); s.Pump(3);
    Assert(s.Machine.Status.Phase == "confirming", "旧观测确认了动作");
    s.State.Sequence = 100; s.WaitState("battle-entry");
});
Check("按住时遮罩出现，消失后只用新观测重试", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete(interrupted: true);
    s.State.Blocked = true; s.State.Ui["quicklyQuest.battle"].Clickable = false; s.Pump(5);
    Assert(s.Actions.Count == 1, "遮罩仍在时重试");
    s.State.Blocked = false; s.State.Ui["quicklyQuest.battle"].Clickable = true;
    Assert(s.Tick() == null, "缺少连续可用观测就重试");
    s.ExpectAction("quicklyQuest.battle");
    Assert(s.Actions.Count == 2, "重试次数不正确");
    s.Complete(); s.State.Battle!.Playing = true; s.WaitState("battle-entry");
});
Check("收到中断回执但业务已推进时不重复点击", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete(interrupted: true);
    s.State.Battle!.Playing = true; s.State.Battle.Started = true; s.State.Battle.Auto = true;
    s.WaitState("battle"); s.Pump(5);
    Assert(s.Actions.Count == 1, "业务已进入战斗后仍重复点击");
});
Check("中断点击最多尝试三次", () =>
{
    var s = BattleButton();
    for (var attempt = 0; attempt < 3; attempt++) { s.ExpectAction("quicklyQuest.battle"); s.Complete(interrupted: true); }
    s.Pump(5);
    Assert(s.Machine.Status.Phase == "faulted" && s.Actions.Count == 3, "中断重试没有正确限次");
});
Check("没有明确中断的确认超时不会盲目重试", () =>
{
    var s = BattleButton(); s.ExpectAction("quicklyQuest.battle"); s.Complete(); s.Pump(110);
    Assert(s.Machine.Status.Phase == "faulted" && s.Actions.Count == 1, "普通确认超时被重复执行");
});
Check("停止后不再产生输入", () =>
{
    var s = BattleButton(); s.Machine.Stop(); s.Pump(15);
    Assert(s.Actions.Count == 0 && s.Machine.Status.Phase == "stopped", "停止后仍产生动作");
});
Check("分阶段完成剧情、可选战前剧情、战斗、奖励、再次剧情", () =>
{
    var s = New(); s.Show("quicklyQuest.auto"); s.ExpectAction("quicklyQuest.auto"); s.Complete();
    s.State.QuicklyQuest!.Busy = true; s.WaitState("story");
    s.State.QuicklyQuest.Busy = false; s.State.Quest!.Id = 5; s.State.QuicklyQuest.SelectedQuestId = 5;
    s.Show("reward.close"); s.ExpectAction("reward.close"); s.Complete();
    s.Show("quicklyQuest.battle"); s.WaitState("exploration"); s.ExpectAction("quicklyQuest.battle"); s.Complete();
    s.State.Battle!.Playing = true; s.Show("story.skip"); s.ExpectAction("story.skip"); s.Complete();
    s.Show("story.skipConfirm"); s.ExpectAction("story.skipConfirm"); s.Complete();
    s.State.Battle.Started = true; s.State.Battle.Auto = true; s.Show(); s.WaitState("battle");
    s.State.Battle.Ended = true; s.Pump(4);
    s.State.Battle.WinVisible = true; s.Show("battle.winExit"); s.ExpectAction("battle.winExit"); s.Complete();
    s.State.Battle = new(); s.State.QuicklyQuest = null; s.Show(); s.WaitState("returning"); s.Pump(5);
    s.State.Quest.Id = 6; s.Show("reward.close"); s.ExpectAction("reward.close"); s.Complete();
    s.State.QuicklyQuest = new() { SelectedQuestId = 5 }; s.Show("quicklyQuest.auto"); s.WaitState("exploration"); s.Pump(4);
    s.State.QuicklyQuest.SelectedQuestId = 6; s.ExpectAction("quicklyQuest.auto");
});
UpdateTests.Run(Check);
RunnerTests.Run(Check);
MigrationTests.Run(Check);
EquipmentCollectionTests.Run(Check);
EquipmentRoutineTests.Run(Check);
MapResourceTests.Run(Check);
FishingTests.Run(Check);
TacticsTests.Run(Check);
FieldTests.Run(Check);
BattleCatalogTests.Run(Check);
BattleTests.Run(Check);
if (args is ["--measure"]) Performance.Measure();
Console.WriteLine($"通过 {passed} 项测试。未连接或操作真实游戏。");

void Check(string name, Action test) { test(); passed++; Console.WriteLine("通过：" + name); }
static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
static GameFrame State() => new()
{
    Width = 1920, Height = 1080, Quest = new() { PackId = 1, Difficulty = 0, Id = 1 },
    QuicklyQuest = new() { SelectedQuestId = 1 }, Battle = new()
};
Scenario New() => new(definition, State());
Scenario BattleButton() { var s = New(); s.Show("quicklyQuest.battle"); return s; }
Scenario Winning()
{
    var s = New(); s.State.QuicklyQuest = null;
    s.State.Battle = new() { Playing = true, Started = true, Auto = true, Ended = true, WinVisible = true };
    s.Show("battle.winExit"); return s;
}
