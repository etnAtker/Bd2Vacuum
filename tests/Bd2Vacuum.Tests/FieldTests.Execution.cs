using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void ExecutionTests(Action<string, Action> check)
    {
        check("求解并执行和只布阵先确认自动技能与爆发都关闭，预览不改开关", () =>
        {
            var data = Load();
            using var work = new BackgroundWork<FieldPlan>();
            foreach (var mode in new[] { SolverMode.Execute, SolverMode.Arrange })
            {
                int captures = 0;
                var state = ReadyField(data);
                state.AutoSkill = state.AutoBurst = true;
                state.Capture = () => { captures++; return data; };
                var frame = new GameFrame { Tactics = state };
                frame.Ui["tactics.skill"] = frame.Ui["tactics.burst"] = new() { Clickable = true };
                var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new());
                Assert(routine.CheckStart(frame) == "仅求解需关闭自动技能和自动爆发" && routine.CheckStart(frame, mode) == null);
                state.AutoSkill = false;
                Assert(routine.CheckStart(frame) == "仅求解需关闭自动爆发");
                state.AutoBurst = false;
                state.AutoSkill = true;
                Assert(routine.CheckStart(frame) == "仅求解需关闭自动技能");
                state.AutoBurst = true;
                routine.Mode = mode;
                var session = routine.CreateSession(frame, new() { StableFrames = 2 });
                GameAction? Tick() => session.Advance(++frame.Sequence, frame);
                Assert(Tick() == null && Tick()?.Target == "tactics.skill");
                session.ActionCompleted(frame.Sequence, false);
                Assert(Tick() == null && captures == 0);
                state.AutoSkill = false;
                Assert(Tick() == null && Tick()?.Target == "tactics.burst");
                session.ActionCompleted(frame.Sequence, false);
                Assert(Tick() == null && captures == 0);
                state.AutoBurst = false;
                Assert(Tick() == null && captures == 1 && session.Status.State == "solver");
            }
        });
        check("执行等待自动开关确认时超时或换回合均停止，不读旧盘面", () =>
        {
            using var work = new BackgroundWork<FieldPlan>();
            foreach (bool changeTurn in new[] { false, true })
            {
                var state = ReadyField(Load());
                state.AutoBurst = true;
                state.Capture = () => throw new Exception("提前读取盘面");
                var frame = new GameFrame { Tactics = state };
                frame.Ui["tactics.burst"] = new() { Clickable = true };
                var solver = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new())
                    { Mode = SolverMode.Execute };
                var session = solver.CreateSession(frame, new() { StableFrames = 1, ConfirmationTimeoutMs = 100 });
                Assert(session.Advance(1, frame)?.Target == "tactics.burst");
                session.ActionCompleted(frame.Sequence++, false);
                if (changeTurn) state.Turn += 2;
                Assert(session.Advance(changeTurn ? 2 : 101, frame) == null && session.Status.Phase == "faulted");
                Assert(session.Status.Message.Contains(changeTurn ? "回合" : "超时"));
            }
        });
        check("野外五对六按准备盘面求解，保留重复敌人，应用不提交，自动执行确认胜利", () =>
        {
            var data = Load();
            var state = ReadyField(data);
            var frame = new GameFrame { Tactics = state, Battle = new BattleState { Playing = true } };
            using var work = new BackgroundWork<FieldPlan>();
            var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new());
            var settings = new ExecutionSettings { StableFrames = 1 };
            Assert(routine.CheckStart(frame) == null);
            var session = routine.CreateSession(frame, settings);
            Assert(SpinWait.SpinUntil(() =>
            {
                Assert(session.Advance(1, frame) == null);
                return session.Finished;
            }, TimeSpan.FromSeconds(30)));
            Assert(session.Status.Phase == "completed" && routine.Current(state));
            var plan = routine.Plan!;
            Assert(plan.Notices.All(n => !n.Contains("禁用") && !n.Contains("仅搜索本回合")));
            var turn = plan.Turns.Single();
            Assert(turn.Fighters.Count(u => u.Character == 70461) == 3 && turn.Moves.Length == 5);
            Assert(turn.Moves.Select(m => m.Costume).SequenceEqual([3801, 0, 67801, -1, 3501]));
            // 续算时局部编号可以变化。重新绑定后返回新快照对应的指令与验算次数。
            var changed = (JObject)data.DeepClone();
            var allies = changed["board"]!["blue"]!;
            foreach (var unit in allies["units"]!) unit["id"] = 100 + (int)unit["id"]!;
            allies["order"] = new JArray(allies["order"]!.Values<int>().Select(id => 100 + id));
            var rebound = FieldPlan.Solve(changed, default, new(), 3, remaining: [turn.Moves]);
            Assert(rebound.Turns.Single().Moves.SequenceEqual(turn.Moves) && rebound.Notices.Contains("模拟获胜 512/512 次"));
            state.Units = turn.Moves.Select(m => new TacticsUnit(m.Character, m.Character.ToString(), m.Cell,
                m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray();
            state.Sp--;
            Assert(!routine.Current(state));
            state.Sp++;
            routine.Mode = SolverMode.Arrange;
            session = routine.CreateSession(frame, settings);
            Assert(session.Advance(2, frame) == null && session.Status.Phase == "completed");
            routine.Mode = SolverMode.Execute;
            session = routine.CreateSession(frame, settings);
            frame.Ui["tactics.start"] = new UiTarget { Clickable = true };
            Assert(session.Advance(3, frame)?.Target == "tactics.start");
            session.ActionCompleted(1, false);
            frame.Sequence = 2;
            frame.Battle.Result = "BRT_BLUE_WIN";
            frame.Tactics = null;
            Assert(session.Advance(4, frame) == null && session.Status.Phase == "completed");

            // 同一方案未按预测结束时，只可先重算，不能直接提交过期队列。
            frame.Tactics = state;
            frame.Battle.Result = "BRT_NONE";
            routine.Mode = SolverMode.Execute;
            session = routine.CreateSession(frame, settings);
            Assert(session.Advance(5, frame)?.Target == "tactics.start");
            session.ActionCompleted(frame.Sequence++, false);
            frame.Tactics = state = new TacticsState
            {
                Ready = true, Turn = 3, FieldId = state.FieldId, Sp = state.Sp, RedSp = state.RedSp,
                Capture = state.Capture, Fighters = state.Fighters, Units = state.Units
            };
            Assert(session.Advance(6, frame) == null && routine.Plan == null && routine.FirstTurn == 3);
            Assert(SpinWait.SpinUntil(() =>
            {
                frame.Sequence++;
                var action = session.Advance(7, frame);
                if (session.Finished) throw new Exception(session.Status.Message);
                return action?.Target == "tactics.start";
            }, TimeSpan.FromSeconds(30)));
            Assert(routine.Current(state));
        });
        check("教材第 5 关第 9 回合等盘面稳定，续算期间变化只接受最新胜局", () =>
        {
            // 由第 5 关配置还原实机第 9 回合的阵亡格、预约和冷却。前一轮用残血目标触发预览用尽。
            static TacticsState Ready(int turn, int hp)
            {
                var input = Load("11.5");
                var data = (JObject)input["rules"]!;
                var blue = input["blue"]!;
                var red = input["red"]!;
                blue["order"] = new JArray(6, 8, 7, 5);
                red["order"] = new JArray(1, 2, 3, 4);
                blue["sp"] = 15;
                red["sp"] = 8;
                foreach (var u in blue["units"]!)
                {
                    int id = (int)u["id"]!;
                    u["cell"] = id switch { 5 => 1, 6 => 6, 7 => 0, _ => 3 };
                    if (id is 5 or 7) u["hp"] = 0;
                    if (turn == 9) u["skillTurns"]![u["costume"]!.ToString()] = id switch { 5 => 1, 6 => 7, _ => 5 };
                }
                var boss = red["units"]![0]!;
                boss["hp"] = hp;
                boss["cell"] = 7;
                if (turn == 9) boss["skillTurns"] = new JObject { ["918230"] = 6, ["918231"] = 8 };
                foreach (var u in red["units"]!.Skip(1)) { u["hp"] = 0; u["action"] = 0; }
                data["deathTime"] = JObject.FromObject(new { startTurn = 11, Id = 100, BuffValue = 1.0, MagicValue = 0.5 });
                data["board"] = new JObject { ["blue"] = blue, ["red"] = red };
                var state = ReadyField(data, turn);
                state.Group = 11;
                state.Stage = 5;
                state.RedSp = 8;
                state.Fighters = state.Fighters.Where(f => f.Hp > 0).ToArray();
                state.Units = [new(30342, "30342", 6, 0, null, 0, false), new(36753, "36753", 3, 0, null, 0, false)];
                return state;
            }
            using var work = new BackgroundWork<FieldPlan>();
            var frame = new GameFrame { Tactics = Ready(7, 1) };
            var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new())
                { Mode = SolverMode.Execute };
            var session = routine.CreateSession(frame, new() { StableFrames = 2 });
            GameAction? Tick()
            {
                frame.Sequence++;
                var action = session.Advance(1, frame);
                if (session.Finished) throw new Exception(session.Status.Message);
                return action;
            }
            void AwaitPlan() => Assert(SpinWait.SpinUntil(() => Tick() == null && routine.Plan != null, TimeSpan.FromSeconds(5)));
            AwaitPlan();
            frame.Tactics.Units = routine.Plan!.Turns.Single().Moves.Select(m => new TacticsUnit(m.Character,
                m.Character.ToString(), m.Cell, m.Costume, m.Costume.ToString(), m.Burst, m.Pet)).ToArray();
            frame.Ui["tactics.start"] = new() { Clickable = true };
            Assert(Tick() == null && Tick()?.Target == "tactics.start");
            session.ActionCompleted(frame.Sequence, false);
            frame.Tactics = Ready(9, 3204);
            Assert(Tick() == null && routine.FirstTurn == 7);
            frame.Tactics = Ready(9, 3203);
            Assert(Tick() == null && routine.FirstTurn == 7);
            Assert(Tick() == null && routine.FirstTurn == 9 && routine.Plan == null);
            frame.Tactics = Ready(9, 3202);
            AwaitPlan();
            Assert(routine.Current(frame.Tactics) && routine.Plan!.Turns.Length == 2);
            Assert(routine.Plan!.Turns[0].Moves.Any(m => m.Character == 36753 && m.Burst == 3));
        });
        check("野外首轮仅整场执行可换概率预约，必须读到新预约再重算", () =>
        {
            foreach (var (mode, allRandom) in new[] { (SolverMode.Search, false), (SolverMode.Arrange, false),
                (SolverMode.Execute, false), (SolverMode.Execute, true) })
            {
                var data = UnwinnableField();
                var enemies = data["board"]!["red"]!["units"]!;
                foreach (var enemy in enemies.Take(allRandom ? enemies.Count() : 1))
                    enemy["rules"]!["reservations"]![0]!["SkillUseRate"] = 0.5;
                var frame = new GameFrame { Tactics = ReadyField(data) };
                using var work = new BackgroundWork<FieldPlan>();
                var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new() { RetryLimit = 1 })
                    { Mode = mode };
                var session = routine.CreateSession(frame, new() { StableFrames = 1 });
                foreach (string target in new[] { "pause", "retry", "previous", "restart" })
                    frame.Ui["tactics." + target] = new UiTarget { Clickable = true };
                GameAction? Tick()
                {
                    frame.Sequence++;
                    return session.Advance(1, frame);
                }
                GameAction? action = null;
                Assert(SpinWait.SpinUntil(() => (action = Tick()) != null || session.Finished, TimeSpan.FromSeconds(5)));
                if (mode != SolverMode.Execute)
                {
                    Assert(action == null && session.Status.Message == "搜索范围内未找到胜局");
                    continue;
                }
                Assert(action?.Target == "tactics.pause");
                session.ActionCompleted(frame.Sequence, false);
                Assert(Tick()?.Target == "tactics.retry");
                session.ActionCompleted(frame.Sequence, false);
                Assert(Tick()?.Target == "tactics.restart");
                session.ActionCompleted(frame.Sequence, false);
                Assert(Tick() == null && routine.Plan is { VariableOpening: not null } && !session.Finished);
                var transient = (JObject)data.DeepClone();
                foreach (var enemy in transient["board"]!["red"]!["units"]!) enemy["action"] = 0;
                frame.Tactics = ReadyField(transient);
                if (!allRandom) Assert(Tick() == null && routine.Plan != null && !session.Finished);
                Assert(Tick() == null && routine.Plan != null && !session.Finished);
                enemies[0]!["action"] = 0;
                enemies[5]!["action"] = (int)enemies[5]!["costume"]!;
                frame.Tactics = ReadyField(data);
                Assert(Tick() == null && routine.Plan != null && !session.Finished);
                Assert(Tick() == null && routine.Plan == null && !session.Finished);
                Assert(SpinWait.SpinUntil(() => Tick() != null || session.Finished, TimeSpan.FromSeconds(5)));
                Assert(session.Status.Message == "未找到胜局，已达到重新挑战上限 1 次");
            }
        });
        check("直接执行先求解，后续无解优先回退，回退后重算并共享整局上限", () =>
        {
            foreach (var (limit, previous) in new[] { (0, true), (1, true), (1, false) })
            {
                var data = Load();
                var impossible = UnwinnableField();
                var frame = new GameFrame { Tactics = ReadyField(data, 3) };
                using var work = new BackgroundWork<FieldPlan>();
                var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new() { RetryLimit = limit })
                    { Mode = SolverMode.Execute };
                Assert(routine.CheckStart(frame) == null && routine.Plan == null);
                var session = routine.CreateSession(frame, new() { StableFrames = 1 });
                foreach (string key in new[] { "pause", "retry", "previous", "restart" })
                    frame.Ui["tactics." + key] = new UiTarget { Clickable = key != "previous" || previous };
                GameAction? Tick()
                {
                    frame.Sequence++;
                    return session.Advance(1, frame);
                }
                void Expect(string? target)
                {
                    GameAction? action = null;
                    Assert(SpinWait.SpinUntil(() => (action = Tick()) != null || session.Finished, TimeSpan.FromSeconds(5)));
                    if (action?.Target != target) throw new Exception($"等待 {target}，实际 {action?.Target}，{session.Status.Message}");
                    if (target != null) session.ActionCompleted(frame.Sequence, false);
                }
                FieldMove[]? lastMoves = null;
                void Submit()
                {
                    Assert(SpinWait.SpinUntil(() => Tick() == null && routine.Plan != null || session.Finished, TimeSpan.FromSeconds(5)));
                    if (session.Finished) throw new Exception(session.Status.Message);
                    var moves = routine.Plan!.Turns.Single().Moves;
                    if (previous && lastMoves != null) Assert(!moves.SequenceEqual(lastMoves));
                    lastMoves = moves;
                    frame.Tactics!.Units = moves.Select(m => new TacticsUnit(m.Character,
                        m.Character.ToString(), m.Cell, m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray();
                    frame.Ui["tactics.start"] = new UiTarget { Clickable = true };
                    Expect("tactics.start");
                    frame.Tactics = ReadyField(impossible, frame.Tactics.Turn + 2);
                }
                Submit();
                if (limit > 0)
                {
                    Expect("tactics.pause");
                    frame.Tactics!.Ready = false;
                    Expect("tactics.retry");
                    Expect(previous ? "tactics.previous" : "tactics.restart");
                    Assert(Tick() == null && Tick() == null && !session.Finished);
                    frame.Tactics = ReadyField(data, previous ? 3 : 1);
                    Assert(Tick() == null && routine.Plan == null);
                    Submit();
                }
                Expect(null);
                Assert(session.Status.Phase == "faulted");
                Assert(session.Status.Message == (limit == 0 ? "搜索范围内未找到胜局" : $"未找到胜局，已达到重新挑战上限 {limit} 次"));
            }
        });
        check("主线求解优先跳过战前对话，按钮和确认框可晚于盘面出现", () =>
        {
            using var work = new BackgroundWork<FieldPlan>();
            int created = 0;
            var story = new MainStoryRoutine(new() { UseBattleSolver = true })
            {
                CreateSolver = () => { created++; return new(work, i => i.ToString(), i => i.ToString(), i => i, new()); }
            };
            var frame = new GameFrame
            {
                Quest = new() { PackId = 4 }, Battle = new() { Playing = true }, Tactics = ReadyField(Load()),
                VisibleUi = ["SimpleBalloonUI"]
            };
            frame.Tactics.AutoSkill = true;
            frame.Ui["tactics.skill"] = new() { Clickable = true };
            var session = story.CreateSession(frame, new() { StableFrames = 2 });
            GameAction? Tick() => session.Advance(++frame.Sequence * 50, frame);
            void Wait(int count)
            {
                for (int i = 0; i < count; i++) Assert(Tick() == null && !session.Finished);
            }
            void Expect(string control)
            {
                GameAction? action = null;
                for (int i = 0; i < 12 && action == null; i++) action = Tick();
                Assert(action?.Target == control);
                session.ActionCompleted(frame.Sequence, false);
            }
            Wait(8);
            Assert(created == 0 && session.Status.State == "battle-entry");
            frame.Ui["story.skip"] = new();
            Wait(4);
            frame.Ui["story.skip"].Clickable = true;
            Expect("story.skip");
            frame.VisibleUi = ["SimpleBalloonUI", "StorySkipPopupUI"];
            frame.Ui["story.skipConfirm"] = new();
            Wait(6);
            frame.Ui["story.skipConfirm"].Clickable = true;
            Expect("story.skipConfirm");
            frame.Ui.Remove("story.skipConfirm");
            frame.Ui.Remove("story.skip");
            frame.VisibleUi = ["SimpleBalloonUI"];
            Wait(6);
            Assert(created == 0);
            frame.VisibleUi = ["BattleUI_FieldBattle"];
            Expect("tactics.skill");
            Assert(created == 1);

            // 求解子任务已启动时出现另一段对话。跳过后重新核对自动设置，丢弃之前的待确认动作。
            frame.VisibleUi = ["SimpleBalloonUI"];
            frame.Ui["story.skip"] = new() { Clickable = true };
            Expect("story.skip");
            frame.Ui.Remove("story.skip");
            frame.VisibleUi = ["BattleUI_FieldBattle"];
            Expect("tactics.skill");
            Assert(created == 2);
        });
        check("主线求解接管自动战斗，胜利后结算领奖，下一场独立求解且无解不切回自动", () =>
        {
            using var work = new BackgroundWork<FieldPlan>();
            BattleSolverRoutine? active = null;
            var story = new MainStoryRoutine(new() { UseBattleSolver = true })
            {
                CreateSolver = () => active = new(work, i => i.ToString(), i => i.ToString(), i => i, new())
            };
            var data = Load();
            var frame = new GameFrame
            {
                Quest = new() { PackId = 4, Difficulty = 1, Id = 1 },
                QuicklyQuest = new() { Difficulty = 1, SelectedQuestId = 1 },
                Battle = new() { Playing = true, Auto = true, Started = true }, Tactics = ReadyField(data)
            };
            frame.Tactics.Auto = frame.Tactics.AutoSkill = true;
            var session = story.CreateSession(frame, new() { StableFrames = 1 });
            void Show(params string[] ids)
            {
                frame.Ui.Clear();
                foreach (string id in ids) frame.Ui[id] = new() { Clickable = true };
            }
            GameAction? Tick()
            {
                frame.Sequence++;
                return session.Advance(90000, frame);
            }
            void Expect(string target)
            {
                GameAction? action = null;
                for (int i = 0; i < 12 && action == null && !session.Finished; i++) action = Tick();
                if (action?.Target != target) throw new Exception($"等待 {target}，实际 {action?.Target}，{session.Status.Message}");
                session.ActionCompleted(frame.Sequence, false);
            }
            Show("battle.auto", "tactics.skill");
            Expect("battle.auto");
            frame.Battle.Auto = frame.Tactics.Auto = false;
            Expect("tactics.skill");
            frame.Tactics.AutoSkill = false;
            Assert(SpinWait.SpinUntil(() => Tick() != null || active?.Plan != null || session.Finished, TimeSpan.FromSeconds(10)));
            Assert(active?.Plan != null && !session.Finished && session.Status.State == "battle");
            var first = active!;
            frame.Tactics.Units = first.Plan!.Turns.Single().Moves.Select(m => new TacticsUnit(m.Character,
                m.Character.ToString(), m.Cell, m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray();
            Show("tactics.start", "battle.auto");
            Expect("tactics.start");
            frame.Tactics = null;
            frame.VisibleUi = ["SimpleBalloonUI"];
            Show("story.skip");
            Assert(Tick() == null && Tick() == null && session.Status.State == "battle");
            frame.VisibleUi = [];
            frame.Battle.Result = "BRT_BLUE_WIN";
            Assert(Tick() == null && Tick() == null && !session.Finished);
            frame.Battle.WinVisible = true;
            Show("battle.winExit");
            Expect("battle.winExit");
            frame.Battle = new();
            Show("reward.close");
            Expect("reward.close");
            Show("quicklyQuest.battle");
            Expect("quicklyQuest.battle");
            frame.Tactics = ReadyField(UnwinnableField(), field: 4);
            frame.Battle = new() { Playing = true };
            Show("battle.auto", "tactics.start");
            Assert(SpinWait.SpinUntil(() => Tick() != null || session.Finished, TimeSpan.FromSeconds(10)));
            Assert(active != first && session.Status.Phase == "faulted" && session.Status.Message.Contains("未找到胜局"));
        });
        check("主线求解期间保留战败、跨章和整场超时检查", () =>
        {
            using var work = new BackgroundWork<FieldPlan>();
            foreach (string reason in new[] { "战斗失败", "章节", "超时" })
            {
                var story = new MainStoryRoutine(new() { UseBattleSolver = true, BattleTimeoutSeconds = 1 })
                {
                    CreateSolver = () => new(work, i => i.ToString(), i => i.ToString(), i => i, new())
                };
                var frame = new GameFrame { Quest = new() { PackId = 4 }, Battle = new() { Playing = true }, Tactics = ReadyField(Load()) };
                frame.Tactics.AutoBurst = true;
                var session = story.CreateSession(frame, new() { StableFrames = 1 });
                for (int i = 0; i < 6; i++) Assert(session.Advance(++frame.Sequence, frame) == null);
                Assert(session.Status.State == "battle" && session.Status.Message.Contains("关闭自动爆发"));
                if (reason == "章节") frame.Quest.PackId++;
                if (reason == "战斗失败") frame.Battle.LoseVisible = true;
                frame.Sequence++;
                Assert(session.Advance(reason == "超时" ? 1010 : 10, frame) == null && session.Status.Phase == "faulted");
                Assert(session.Status.Message.Contains(reason));
            }
        });
    }
}
