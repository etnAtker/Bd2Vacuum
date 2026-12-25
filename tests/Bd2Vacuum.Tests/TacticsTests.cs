using Bd2Vacuum;

internal static class TacticsTests
{
    public static void Run(Action<string, Action> check)
    {
        var guide = TacticsGuide.All.Single(g => g.Group == 11);
        check("教材 1217 攻略含出处、9 关和 27 个我方回合", () =>
        {
            Assert(guide.Date == "1217" && guide.Source.Title == "GameKee BD2 Wiki" &&
                guide.Source.Url == "https://www.gamekee.com/zsca2/697611.html");
            var turns = guide.Stages.SelectMany(s => s).ToArray();
            Assert(guide.Stages.Length == 9 && turns.Length == 27 && turns.Sum(t => t.Length) == 85);
            foreach (var moves in turns)
            {
                Assert(moves.Select(m => m.Cell).Distinct().Count() == moves.Length);
                Assert(moves.All(m => m.Cell is >= 0 and < 12 && m.Burst is >= 0 and <= 3));
                var units = moves.Where(m => m.Action != "dead").Select((m, i) => new TacticsUnit(i + 1,
                    m.Name, m.Cell, m.Action switch { "damage" => 0, "repel" => -1, "skills" => i + 1,
                        _ => throw new Exception("未知动作") }, m.Costume, m.Burst, m.Pet)).ToArray();
                Assert(TacticsPlanner.Plan(new() { Units = units }, moves).Target == "start");
            }
            Assert(turns.SelectMany(m => m).Count(m => m.Burst > 0) == 8);
        });
        check("教材 1217 第 7 关第 1、5 回合使用固定阵容中杰尼斯的神秘面纱兔女郎", () =>
        {
            foreach (int turn in new[] { 1, 5 })
            {
                var moves = guide.Stages[6][turn / 2];
                var state = new TacticsState { Selected = 36149, Units = [
                    new(36149, "杰尼斯", turn == 1 ? 3 : 11, 0, null, 0, false),
                    new(30412, "提尔", 0, 0, null, 0, false),
                    new(36692, "克蕾西亚", turn == 1 ? 5 : 9, 0, null, 0, false)] };
                var step = TacticsPlanner.Plan(state, moves);
                Assert(step.Target == "skills:36149:神秘面纱兔女郎" && !step.Confirm(state));
                state.Units[0] = state.Units[0] with { Action = 361490, Costume = "神秘面纱兔女郎" };
                Assert(step.Confirm(state));
            }
        });
        check("教材第 2 关第 3 回合分别确认两人的爆发等级", () =>
        {
            var moves = guide.Stages[1][1];
            Assert(moves[0] is { Name: "威廉明娜", Burst: 1 } && moves[1] is { Name: "达丽安", Burst: 2 });
            var state = new TacticsState { Selected = 1, Units = [
                new(1, "威廉明娜", 7, 10, "银雪凝光女王", 0, false),
                new(2, "达丽安", 6, 20, "半糖余韵兔女郎", 0, false)] };
            var step = TacticsPlanner.Plan(state, moves);
            Assert(step.Target == "plus:1" && !step.Confirm(state));
            state.Units[0] = state.Units[0] with { Burst = 1 };
            Assert(step.Confirm(state) && TacticsPlanner.Plan(state, moves).Target == "cell:6");
            state.Selected = 2;
            for (int i = 1; i <= 2; i++)
            {
                step = TacticsPlanner.Plan(state, moves);
                Assert(step.Target == "plus:2");
                state.Units[1] = state.Units[1] with { Burst = i };
                Assert(step.Confirm(state));
            }
            Assert(TacticsPlanner.Plan(state, moves).Target == "start");
        });
        check("教材从九宫格跳过已通过的关卡，期数变化时停止", () =>
        {
            var routine = new TacticsRoutine();
            var f = new GameFrame { Tactics = new() { Board = true, Group = 11, Cleared = [1] } };
            Assert(routine.CheckStart(f) == null);
            var session = routine.CreateSession(f, new() { StableFrames = 1 });
            f.Ui["tactics.stage:2"] = new() { Clickable = true };
            Assert(session.Advance(1, f)?.Target == "tactics.stage:2");
            session.ActionCompleted(f.Sequence, false);
            f.Sequence++;
            f.Tactics.Group++;
            Assert(session.Advance(2, f) == null && session.Status.Phase == "faulted");
            Assert(routine.CheckStart(f) != null);
        });
        check("教材按自动战斗、技能、爆发的顺序切换并逐一确认", () =>
        {
            var state = new TacticsState { Ready = true, Group = 11, Stage = 1, Turn = 1,
                Auto = true, AutoSkill = true, AutoBurst = true };
            var f = new GameFrame { Tactics = state };
            var session = new TacticsRoutine().CreateSession(f, new() { StableFrames = 1 });
            foreach (var id in new[] { "auto", "skill", "burst" })
            {
                f.Ui["tactics." + id] = new() { Clickable = true };
                f.Sequence++;
                Assert(session.Advance(f.Sequence, f)?.Target == "tactics." + id);
                session.ActionCompleted(f.Sequence, false);
                f.Sequence++;
                Assert(session.Advance(f.Sequence, f) == null);
                if (id == "auto") state.Auto = false;
                if (id == "skill") state.AutoSkill = false;
            }
            f.Sequence++;
            Assert(session.Advance(20000, f) == null && session.Status.Phase == "faulted");
        });
        check("教材换位和调序后区分普攻与击退", () =>
        {
            var moves = guide.Stages[0][0];
            var state = new TacticsState { Selected = 1, Units = [
                new(2, "艾尼尔", 1, -1, null, 0, false), new(1, "莱维亚", 0, 0, null, 0, false),
                new(3, "卢班希亚", 2, -1, null, 0, false)] };
            var step = TacticsPlanner.Plan(state, moves);
            Assert(step is { Target: "cell:0", Destination: "cell:3" } && !step.Confirm(state));
            state.Units[1] = state.Units[1] with { Cell = 3 };
            Assert(step.Confirm(state) && TacticsPlanner.Plan(state, moves).Target == "order");
            state.Sorting = true;
            step = TacticsPlanner.Plan(state, moves);
            Assert(step is { Target: "slot:1", Destination: "slot:2" });
            (state.Units[0], state.Units[1]) = (state.Units[1], state.Units[0]);
            Assert(step.Confirm(state) && TacticsPlanner.Plan(state, moves).Target == "order");
            state.Sorting = false;
            step = TacticsPlanner.Plan(state, moves);
            Assert(step.Target == "repel:1:" && !step.Confirm(state));
            state.Units[0] = state.Units[0] with { Action = -1 };
            Assert(step.Confirm(state) && TacticsPlanner.Plan(state, moves).Target == "start");
        });
        check("教材提交中断后等待下一我方回合，结算须确认通关记录", () =>
        {
            var f = new GameFrame { Tactics = new() { Group = 11, Stage = 1, Turn = 1, Ready = true,
                Units = guide.Stages[0][0].Select((m, i) => new TacticsUnit(i + 1, m.Name, m.Cell, -1, null, 0, false)).ToArray() } };
            var session = new TacticsRoutine().CreateSession(f, new() { StableFrames = 1 });
            f.Ui["tactics.start"] = f.Ui["tactics.exit"] = new() { Clickable = true };
            GameAction? Advance(long now) { f.Sequence++; return session.Advance(now, f); }
            Assert(Advance(1)?.Target == "tactics.start");
            session.ActionCompleted(f.Sequence, true);
            Assert(Advance(2) == null);
            f.Tactics = new() { Group = 11, Stage = 1, Turn = 2 };
            Assert(Advance(20000) == null && !session.Finished);
            f.Tactics = new() { Group = 11, Stage = 1, Turn = 3, Ready = true,
                Units = guide.Stages[0][1].Select((m, i) => new TacticsUnit(i + 1, m.Name, m.Cell, i + 1, m.Costume, 0, false)).ToArray() };
            Assert(Advance(30000)?.Target == "tactics.start");
            session.ActionCompleted(f.Sequence, false);
            f.Battle = new() { WinVisible = true };
            f.Tactics = new() { Group = 11, Stage = 1 };
            Assert(Advance(40000)?.Target == "tactics.exit");
            session.ActionCompleted(f.Sequence, false);
            f.Battle = null;
            f.Tactics = new() { Group = 11, Board = true };
            Assert(Advance(50000) == null && !session.Finished);
            f.Tactics.Cleared = [1];
            f.Ui["tactics.stage:2"] = new() { Clickable = true };
            Assert(Advance(51000)?.Target == "tactics.stage:2" && !session.Finished);
        });
        check("教材战败或阵容不符时停止", () =>
        {
            foreach (bool lost in new[] { false, true })
            {
                var f = new GameFrame { Battle = new() { LoseVisible = lost },
                    Tactics = new() { Group = 11, Stage = 1, Turn = 1, Ready = true } };
                var session = new TacticsRoutine().CreateSession(f, new());
                Assert(session.Advance(1, f) == null && session.Status.Phase == "faulted");
                Assert(session.Status.Message.Contains(lost ? "战败" : "阵容"));
            }
        });
        check("战场虚拟指针只在按下后中断时补一次抬起", () =>
        {
            var grid = new GridPointer();
            var action = new GameAction();
            grid.Sample(action, true, false);
            grid.Sample(action, false, false);
            Assert(!grid.Cancelled);
            grid.Sample(null, false, false);
            Assert(grid.Cancelled);
            grid.Sample(null, false, false);
            Assert(!grid.Cancelled);
            grid.Sample(action, true, false);
            grid.Sample(action, false, true);
            grid.Sample(null, true, false);
            Assert(!grid.Cancelled);
        });
        check("教材只在服装唯一且名称不符时按实际服装号确认，保留爆发", () =>
        {
            var moves = guide.Stages[1][1];
            var only = TacticsCostume.Only([10, 10], _ => "实战服装");
            var state = new TacticsState { Selected = 1, Units = [
                new(1, "威廉明娜", 7, 0, null, 0, false, only),
                new(2, "达丽安", 6, 20, "半糖余韵兔女郎", 2, false)] };
            Assert(TacticsPlanner.Plan(state, moves, false).Target == "skills:1:银雪凝光女王");
            var step = TacticsPlanner.Plan(state, moves);
            Assert(step.Target == "skillId:1:10" && step.Message.Contains("银雪凝光女王 → 实战服装"));
            state.Units[0] = state.Units[0] with { Action = 11, Costume = "实战服装" };
            Assert(!step.Confirm(state));
            state.Units[0] = state.Units[0] with { Action = 10 };
            Assert(step.Confirm(state) && TacticsPlanner.Plan(state, moves).Target == "plus:1");
            state.Units[0] = state.Units[0] with { Burst = 1 };
            state.Selected = 2;
            Assert(TacticsPlanner.Plan(state, moves).Target == "start");
            Assert(moves[0].Costume == "银雪凝光女王");
        });
        check("教材无技能、多套服装或名称一致时保留攻略目标", () =>
        {
            var moves = guide.Stages[6][0];
            var state = new TacticsState { Selected = 36149, Units = [
                new(36149, "杰尼斯", 3, 0, null, 0, false),
                new(30412, "提尔", 0, 0, null, 0, false),
                new(36692, "克蕾西亚", 5, 0, null, 0, false)] };
            foreach (int[] ids in new int[][] { [], [0], [11, 12], [361490] })
            {
                var only = TacticsCostume.Only(ids, _ => "神秘面纱兔女郎");
                Assert((only != null) == ids.Contains(361490));
                state.Units[0] = state.Units[0] with { OnlyCostume = only };
                Assert(TacticsPlanner.Plan(state, moves).Target == "skills:36149:神秘面纱兔女郎");
            }
        });
        check("教材按本期关数选关，通关后结束，越界关卡不接续", () =>
        {
            var extended = guide with { Stages = [.. guide.Stages, guide.Stages[0]] };
            Assert(extended.StageNumbers.SequenceEqual(Enumerable.Range(1, 10)));
            var routine = new TacticsRoutine();
            var frame = new GameFrame { Tactics = new() { Board = true, Group = guide.Group,
                Cleared = guide.StageNumbers.ToArray() } };
            Assert(routine.CheckStart(frame) == "本期关卡均已通关");
            frame.Tactics = new() { Group = guide.Group, Stage = 10, Ready = true, Turn = 1 };
            Assert(routine.CheckStart(frame) == "没有第 10 关的攻略");
            frame.Tactics = new() { Group = guide.Group, Stage = 9 };
            frame.Battle = new() { WinVisible = true };
            frame.Ui["tactics.exit"] = new() { Clickable = true };
            var session = routine.CreateSession(frame, new() { StableFrames = 1 });
            Assert(session.Advance(1, frame)?.Target == "tactics.exit");
            session.ActionCompleted(frame.Sequence, false);
            frame.Sequence++;
            frame.Battle = null;
            frame.Tactics = new() { Board = true, Group = guide.Group, Cleared = guide.StageNumbers.ToArray() };
            Assert(session.Advance(2, frame) == null && session.Status.Phase == "completed");
        });
        check("教材单关采样可重打指定关，退出后不接续未通关关卡", () =>
        {
            var sample = new TacticsRoutine(singleStage: 2);
            var board = new TacticsState { Board = true, Group = guide.Group, Cleared = [2] };
            var frame = new GameFrame { Tactics = board };
            Assert(sample.CheckStart(frame) == null && new TacticsRoutine(singleStage: 10).CheckStart(frame) != null);
            frame.Ui["tactics.stage:2"] = frame.Ui["tactics.enter"] = frame.Ui["tactics.exit"] = new() { Clickable = true };
            var session = sample.CreateSession(frame, new() { StableFrames = 1 });
            void Step(string id)
            {
                Assert(session.Advance(frame.Sequence + 1, frame)?.Target == "tactics." + id);
                session.ActionCompleted(frame.Sequence++, false);
            }
            Step("stage:2");
            frame.Tactics = new() { Group = guide.Group, Stage = 2, Popup = true };
            Step("enter");
            frame.Tactics = new() { Group = guide.Group, Stage = 2, Turn = 1 };
            frame.Battle = new() { WinVisible = true };
            Step("exit");
            frame.Tactics = board;
            frame.Battle = null;
            Assert(session.Advance(5, frame) == null && session.Status.Phase == "completed");
        });
        check("四任务配置将教材插入第三位，默认开启唯一服装兼容", () =>
        {
            var settings = AppSettings.Parse("""{"taskOrder":["MainStory","Fishing","EquipmentCollection","MapResource"]}""");
            settings.Validate();
            Assert(settings.TaskOrder.SequenceEqual(
                [TaskKind.MainStory, TaskKind.Fishing, TaskKind.Tactics, TaskKind.BattleSolver, TaskKind.EquipmentCollection, TaskKind.MapResource]));
            Assert(settings.TacticsUseOnlyCostume && new AppSettings().TacticsUseOnlyCostume);
        });
        check("教材配置保留任务顺序和兼容开关，不保存选关列表", () =>
        {
            var settings = AppSettings.Parse("""
                {"taskOrder":["Fishing","MainStory","EquipmentCollection","MapResource","Tactics"],"tacticsStages":[1,2]}
                """);
            settings.Validate();
            Assert(settings.TaskOrder.SequenceEqual(
                [TaskKind.Fishing, TaskKind.MainStory, TaskKind.EquipmentCollection, TaskKind.MapResource, TaskKind.Tactics, TaskKind.BattleSolver]));
            Assert(settings.TacticsUseOnlyCostume && !settings.Serialize().Contains("tacticsStages"));
            settings.TacticsUseOnlyCostume = false;
            Assert(!AppSettings.Parse(settings.Serialize()).TacticsUseOnlyCostume);
            Assert(!AppSettings.Parse("""{"tacticsStages":[]}""").Serialize().Contains("tacticsStages"));
        });
    }

    private static void Assert(bool ok)
    {
        if (!ok) throw new Exception("战术教材校验失败");
    }
}
