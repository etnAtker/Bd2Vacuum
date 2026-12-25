using Bd2Vacuum;
using Bd2Vacuum.Battle;
using BattleScenario = Bd2Vacuum.Replay.Scenario;

using Newtonsoft.Json.Linq;

internal static class FieldTests
{
    private static TacticsState ReadyField(JObject data, int turn = 1, int field = 3)
    {
        var state = new TacticsState { Ready = true, Turn = turn, FieldId = field, Sp = 15, RedSp = 15, Capture = () => data };
        state.Fighters = new[] { "blue", "red" }.SelectMany(side => data["board"]![side]!["units"]!.Select(u =>
            new FieldUnit(side == "blue", (int)u["character"]!, (int)u["costume"]!,
                side == "blue" ? -1 : (int)u["cell"]!, (long)u["hp"]!, Reservation: (int?)u["action"] ?? 0))).ToArray();
        state.Units = state.Fighters.Where(f => f.Ally)
            .Select((f, i) => new TacticsUnit(f.Character, f.Character.ToString(), i, 0, null, 0, false)).ToArray();
        return state;
    }

    // 重试流程只需确定无解的准备盘面。保留敌方预约和全套技能，让单个残血队员面对完整敌队。
    private static JObject UnwinnableField()
    {
        var data = Load();
        var blue = data["board"]!["blue"]!;
        var unit = blue["units"]!.First!;
        unit["hp"] = 1;
        blue["units"] = new JArray(unit);
        blue["order"] = new JArray((int)unit["id"]!);
        foreach (var enemy in data["board"]!["red"]!["units"]!) enemy["hp"] = enemy["maxHp"] = 1000000;
        return data;
    }

    internal static void Run(Action<string, Action> check)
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
                void Submit()
                {
                    Assert(SpinWait.SpinUntil(() => Tick() == null && routine.Plan != null || session.Finished, TimeSpan.FromSeconds(5)));
                    if (session.Finished) throw new Exception(session.Status.Message);
                    frame.Tactics!.Units = routine.Plan!.Turns.Single().Moves.Select(m => new TacticsUnit(m.Character,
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
        check("战斗求解尊重固定站位与顺序、禁用爆发和后续回合冷却", () =>
        {
            var data = Load();
            var options = new SolverSettings { Reposition = false, Reorder = false, Burst = false };
            foreach (var u in data["board"]!["red"]!["units"]!) u["hp"] = 1;
            var ally = data["board"]!["blue"]!["units"]![0]!;
            ally["skillTurns"]!["3203"] = 1;
            var plan = FieldPlan.Solve(data, default, options, 3);
            Assert(plan.Notices.Any(n => n.Contains("冷却")));
            var moves = plan.Turns.Single().Moves;
            Assert(moves.Select(m => m.Character).SequenceEqual([354, 324, 384, 6784, 6754]));
            Assert(moves.Select(m => m.Cell).SequenceEqual([1, 0, 2, 3, 4]));
            Assert(moves.All(m => m.Burst == 0 && m.Costume != 3203));
        });
        check("野外六名敌人和一个可破坏物按六人出手顺序求解，破坏时伤及相邻敌人", () =>
        {
            var data = Load("Destructible");
            var plan = FieldPlan.Solve(data, default, new(), 1);
            var turn = plan.Turns.Single();
            Assert(turn.Fighters.Count(f => !f.Ally && !f.Destructible) == 6);
            Assert(turn.Fighters.Single(f => f.Destructible).Cell == 7);
            Assert(plan.Notices.All(n => !n.Contains("Transformation") && !n.Contains("EnhancedDamage") &&
                !n.Contains("可破坏物") && !n.Contains("仅搜索本回合")));
            var battle = BattleScenario.Extract(new JObject(), data, data).OpeningOnly(new());
            Placement[] order = [new(5, 1, true), new(1, 0, true), new(4, 3, true),
                new(2, 2, Normal: true), new(3, 4, Normal: true)];
            var result = BattleSequence.Open(battle, order);
            Assert(result.Won && result.Steps[0].Board.Units.All(u => u.Id != 9));
            Assert(result.Steps[0].Board.Units.Single(u => u.Id == 12).Hp == 5175);
            var hits = result.Hits.Where(h => h.Actor == 9).ToArray();
            Assert(hits.Select(h => h.Target).Order().SequenceEqual([10, 12]) && hits.All(h => h.Value == 7425));
        });
        check("角色章节四对六保留可破坏物跨轮求解，物件不预约，我方闪避与嘲讽可同时生效", () =>
        {
            var data = Load("Dodge");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            var tank = battle.Friendly.Single(s => s.Actor == 1);
            Assert(tank.Self.Select(m => m.Kind).SequenceEqual([ModifierKind.Dodge, ModifierKind.Taunt]));
            Assert(battle.Opposing.Length == 6 && battle.Enemies.Single(e => e.OnDestroyed != null).Id == 10);
            var first = BattleSequence.Open(battle, [new(1, 0, true), new(2, 3, Normal: true),
                new(3, 6, Normal: true), new(4, 9, Normal: true)]);
            Assert(!first.RedActions.ContainsKey(10) && first.Final.Buffs.Count(b => b.Target == 1) == 2);
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(plan.Turns.Length > 1 && plan.Notices.Any(n => n.Contains("/128")) &&
                plan.Notices.All(n => !n.Contains("禁用") && !n.Contains("仅搜索本回合")));
        });
        check("闪避成功按段降概率或消耗次数，不产生额外连锁，续算保留已成功次数", () =>
        {
            var battle = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(201, "Dodge", 0, 0.65, 4, 2, magic: 0.05));
            });
            var first = BattleSequence.Open(battle, [new(3, 0, true)]);
            var reply = BattleSequence.Advance(battle, first.Final, 2, null, new Roll(63));
            Assert(reply.Hits.Length == 3 && reply.Hits[0].Value == 100 && reply.Hits[0].Repeat == 1);
            var dodge = reply.Final.Buffs.Single();
            Assert(dodge.Dodges == 1 && dodge.Elapsed == 2);
            var restored = BattleSequence.Resume(battle, [dodge]);
            Assert(BattleSequence.Initial(restored).Buffs.Single().Dodges == 1);
            var counted = Duel((guard, _) =>
            {
                guard.Clear();
                var b = Status(202, "Dodge", 0, 1, 2, 2, 1);
                b["BuffCountType"] = 4;
                guard.Add(b);
            });
            var next = Respond(counted);
            Assert(next.Hits.Length == 2 && next.Hits[0].Repeat == 2 && next.Final.Buffs.Length == 0);
        });
        check("伤害取目标最大与当前生命，护盾续算按剩余量抵扣，纯粹伤害绕过护盾", () =>
        {
            Encounter Case(int stat, int sub) => Duel((guard, enemy) =>
            {
                guard.Clear();
                guard.Add(Status(203, "EnergyGuard", 1, 0.25, 4, 2));
                var hit = Status(204, "DotDamage", stat, 0.1, 0, 0, sub);
                hit["OwnerType"] = 1;
                enemy[0] = hit;
            });
            var battle = Case(1, 0);
            var first = BattleSequence.Open(battle, [new(3, 0, true)]);
            Assert(first.Final.Buffs.Single().Shield == 500);
            var remaining = first.Final.Buffs.Single() with { Shield = 120 };
            var resumed = BattleSequence.Resume(battle, [remaining]);
            var open = BattleSequence.Open(resumed, [new(3, 0, Normal: true)]);
            var reply = BattleSequence.EnemyTurn(resumed, open.Final);
            Assert(reply.Hits[0] is { Value: 200, After: 1920 } && reply.Final.Buffs.Length == 0);
            var pure = Respond(Case(2, 2));
            Assert(pure.Hits[0].After == 1800 && pure.Hits[1].Value == 198 && pure.Final.Buffs.Single().Shield == 500);
        });
        check("条件削攻按目标服装选择物攻或魔攻，双防分别取两项倍率", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var stat = Status(240, "StatBuff", 3, -0.5, 4, 0);
                stat["ConditionAddBuffId"] = 241;
                stat["condition"] = JObject.FromObject(new { LogicalType = 0, AttackType = new[] { 1 } });
                stat["alternate"] = Status(241, "StatBuff", 4, -0.5, 4, 0);
                enemy.Add(stat);
                enemy.Add(Status(242, "StatBuff", 14, 0.3, 4, 2, magic: 0.6));
            });
            b = b with
            {
                Allies = [b.Allies[0] with { BaseMagic = 100, BasePhysical = 200, Physical = 200 }],
                Enemies = [b.Enemies[0] with { Defense = 0, MagicDefense = 0 }]
            };
            Board Case(bool magic) => CastEnemy(b with { Friendly = [b.Friendly[0] with { Magic = magic }] }).Final;
            var board = Case(true);
            Assert(board.Units.Single(u => u.Id == 3) is { Physical: 200, Magic: 50 });
            Assert(board.Units.Single(u => u.Id == 5) is { Defense: 0.3, MagicDefense: 0.6 });
            Assert(Case(false).Units.Single(u => u.Id == 3) is { Physical: 100, Magic: 100 });
            Assert(BattleSequence.Initial(BattleSequence.Resume(b, board.Buffs)).Units.Single(u => u.Id == 3).Magic == 50);
        });
        check("减伤区分物理与魔法，按受击次数到期，全队与自身范围独立", () =>
        {
            Turn Block(int sub)
            {
                var b = Duel((guard, _) =>
                {
                    var barrier = Status(243, "Barrier", 0, 0.5, 1, 2, sub);
                    barrier["BuffCountType"] = 1;
                    guard.Clear();
                    guard.Add(barrier);
                });
                return Respond(b);
            }
            Assert(Block(1).Hits[0].Value == 100 && Block(2).Hits[0].Value == 50 && Block(2).Hits[1].Value == 110);
            var around = Duel((_, enemy) => enemy[0] = Status(244, "Barrier", 0, 0.5, 4, 3), 12);
            var units = new[] { around.Enemies[0], around.Enemies[0] with { Id = 6, Cell = 4 },
                around.Enemies[0] with { Id = 7, Cell = 9 } };
            var turn = CastEnemy(around with { Enemies = units, Opposing = [around.Opposing[0] with { Range = 12 }] });
            Assert(turn.Final.Buffs.Select(m => m.Target).SequenceEqual([5, 6]));
            var all = Duel((_, enemy) => enemy[0] = Status(245, "Barrier", 0, 0.5, 4, 1), 6);
            Assert(CastEnemy(all with { Enemies = units }).Final.Buffs.Length == 3);
        });
        check("自身增伤在首段前生效，按每段命中前目标生命比例判定", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Insert(0, Status(246, "EnhancedDamage", 0, 1, 4, 2, 11, 0.95));
                enemy.Add(Status(247, "EnhancedDamage", 0, 0.5, 4, 2));
            });
            var reply = CastEnemy(b);
            Assert(reply.Hits[0].Value == 250 && reply.Hits[1].Value == 165);
            var next = BattleSequence.Advance(b, reply.Final with { RedActions = new Dictionary<int, int> { [5] = 0 } }, 4, null);
            Assert(next.Hits[0].Value == 150);
        });
        check("易伤和增伤相加，真实伤害只取攻击方增伤，纯粹伤害穿过减伤", () =>
        {
            long Damage(int sub)
            {
                var b = Duel((_, enemy) =>
                {
                    enemy[0] = Status(250, "DotDamage", 4, 1, 0, 0, sub);
                    enemy.Insert(0, Status(251, "Vulnerable", 0, 0.5, 4, 0));
                    enemy.Insert(0, Status(252, "EnhancedDamage", 0, 0.5, 4, 2));
                });
                return Respond(b).Hits[0].Value;
            }
            Assert(Damage(0) == 60 && Damage(1) == 150 && Damage(2) == 200);
        });
        check("敌方召唤按空格和编队倍率入场，队尾预约，SP 不足改普攻", () =>
        {
            var b = EnemySummoner();
            var first = CastEnemy(b);
            var adds = first.Final.Spawns;
            Assert(first.Steps.Length == 1 && adds.Length == 2 && adds[0].Unit.Cell == 1 && adds[1].Unit.Cell == 2);
            Assert(adds[0].Unit is { Hp: 600, MaxHp: 600, Magic: 150, Physical: 75 } &&
                adds.All(p => p.Unit.Id == p.Skill.Actor && p.Skill.Basic!.Actor == p.Unit.Id));
            var attack = BattleSequence.Finish(b, first.Final with { RedSp = 1 }, [new(3, 0, Normal: true)]);
            Assert(attack.RedReservations![adds[0].Unit.Id] == 3000 && attack.RedReservations[adds[1].Unit.Id] == 0);
            var next = BattleSequence.Advance(b, attack.Final, 4, null);
            Assert(next.Steps.Select(s => s.Actor).SequenceEqual([5, adds[0].Unit.Id, adds[1].Unit.Id]));
            Assert(next.Final.SkillTurns.ContainsKey((adds[0].Unit.Id, 3000)) &&
                !next.Final.SkillTurns.ContainsKey((adds[1].Unit.Id, 3000)));
        });
        check("敌方召唤不覆盖阵亡格，自爆退出队列，空位可复用且编号不重复", () =>
        {
            var b = EnemySummoner(selfDestruct: true);
            b = b with { Rules = b.Rules with { Cells = 3 }, Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 7, Cell = 1, Hp = 0 }] };
            var first = CastEnemy(b);
            var add = first.Final.Spawns.Single();
            Assert(add.Unit.Cell == 2);
            var attack = BattleSequence.Finish(b, first.Final with { RedSp = 1 }, [new(3, 0, Normal: true)]);
            var next = BattleSequence.Advance(b, attack.Final, 4, null);
            Assert(next.Final.Spawns.Length == 0 && next.Final.Units.All(u => u.Id != add.Unit.Id));
            var repeat = BattleSequence.Advance(b, next.Final with
                { RedActions = new Dictionary<int, int> { [5] = b.Opposing[0].Costume } }, 6, null);
            Assert(repeat.Final.Spawns.Single().Unit.Cell == 2 && repeat.Final.Spawns.Single().Unit.Id > add.Unit.Id);
        });
        check("敌方召唤物仍在场时消灭全部普通敌人即胜利，击杀召唤物只移除该单位", () =>
        {
            var b = EnemySummoner();
            var board = CastEnemy(b).Final;
            var pet = board.Spawns[0].Unit;
            Turn Hit(int cell) => BattleSequence.Finish(b, board with
            {
                Units = board.Units.Select(u => u.Cell == cell && u.Id != 3 ? u with { Hp = 1 } : u).ToArray()
            }, [new(3, cell, Normal: true)]);
            var killPet = Hit(pet.Cell);
            Assert(!killPet.Won && killPet.Final.Spawns.Length == 1 && killPet.Final.Units.All(u => u.Id != pet.Id));
            var killOwner = Hit(0);
            Assert(killOwner.Won && killOwner.Final.Spawns.Length == 2 && killOwner.Final.Units.Single(u => u.Id == 5).Hp == 0);
        });
        check("敌方召唤快照缺少面板或编队倍率时明确拒绝推演", () =>
        {
            foreach (bool missingStats in new[] { false, true })
            {
                try { EnemySummoner(missingStats: missingStats, missingRates: !missingStats); }
                catch (NotSupportedException e) when (e.Message.Contains("重新采样")) { continue; }
                throw new Exception("未拒绝不完整召唤配置");
            }
        });
        check("敌方自身回复只加一次 SP，子类零忽略 MagicValue，吸取按段扣除", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(220, "SkillPointBuff", 0, 2, 0, 2, 1));
                enemy.Add(Status(221, "SkillPointBuff", 0, 0, 0, 0, magic: 5));
            });
            var turn = CastEnemy(b);
            Assert(turn.Hits.Length == 4 && turn.Final is { BlueSp: 5, RedSp: 7 });
            var drain = Duel((_, enemy) => enemy.Add(Status(222, "SkillPointBuff", 0, 1, 0, 0, 1, 2)));
            Assert(CastEnemy(drain).Final is { BlueSp: 0, RedSp: 9 });
        });
        check("即死前结算目标 SP 吸取，敌方自身回复与自身易伤同回合生效", () =>
        {
            var death = Duel((_, enemy) =>
            {
                enemy[0] = Status(223, "SkillPointBuff", 0, 5, 0, 0, 1, 5);
                enemy.Add(Status(224, "InstantDeath", 0, 0, 0, 0, 1));
            });
            var killed = CastEnemy(death);
            Assert(killed.Final is { BlueSp: 0, RedSp: 10 } && killed.Final.Units.Single(u => u.Id == 3).Hp == 0);
            var b = Duel((_, enemy) =>
            {
                enemy[0] = Status(225, "SkillPointBuff", 0, 15, 0, 2);
                enemy.Add(Status(226, "Vulnerable", 0, 0.5, 4, 2));
            }, enemyRange: 0);
            var result = CastEnemy(b);
            Assert(result.Final.RedSp == Math.Min(20, b.Rules.MaxSp) && result.Final.Buffs.Single().Target == 5);
            Turn Attack(Board board) => BattleSequence.Advance(b, board, 3, [new(3, 0, Normal: true)]);
            var baseDamage = Attack(result.Final with { Buffs = [] }).Hits[0].Value;
            Assert(Attack(result.Final).Hits[0].Value >= baseDamage * 1.5 - 1);
        });
        check("连锁数与连锁倍率区分来源，目标标记按技能顺序从本段或下段生效", () =>
        {
            Turn Case(bool before)
            {
                var b = Duel((_, enemy) =>
                {
                    enemy.Add(Status(227, "ChainBuff", 0, 1, 4, 2));
                    enemy.Insert(before ? 0 : 1, Status(228, "ChainBuff", 0, 2, 4, 0, 1));
                    enemy.Add(Status(229, "ChainBonusBuff", 0, 0.1, 4, 2));
                    enemy.Add(Status(230, "ChainBonusBuff", 0, 0.05, 4, 0, 1));
                });
                return CastEnemy(b with { Rules = b.Rules with { ChainRate = 0.1 } });
            }
            var early = Case(true);
            var late = Case(false);
            Assert(early.Hits[1].Value == 200 && late.Hits[1].Value == 150);
            Assert(early.Final.Units.Single(u => u.Id == 3).Chain == 16 &&
                late.Final.Units.Single(u => u.Id == 3).Chain == 14);
        });
        check("避开主目标仍受范围伤害，唯一存活目标可以被直接选中", () =>
        {
            var b = Duel((_, enemy) => enemy.Add(Status(231, "BuffParent", 0, 0, 4, 2, 6)));
            var board = CastEnemy(b).Final;
            var order = new Placement(3, 0, Normal: true);
            Assert(BattleSequence.Advance(b, board, 3, [order]).Hits[0].Target == 5);
            var other = b.Enemies[0] with { Id = 6, Cell = 1 };
            var attack = b.Friendly[0] with { Basic = b.Friendly[0].Basic! with { Range = 2, Radius = 1 } };
            b = b with { Enemies = [b.Enemies[0], other], Friendly = [attack] };
            var both = board with { Units = [.. board.Units, other] };
            var result = BattleSequence.Advance(b, both, 3, [order]);
            Assert(result.Hits.Select(h => h.Target).SequenceEqual([6, 5]));
        });
        check("无伤害的集火与沉默只施加给选中目标，不增加连锁", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0] = Status(232, "BuffParent", 0, 0, 4, 0, 3);
                enemy.Add(Status(233, "BuffParent", 0, 0, 4, 0, 4));
            });
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }] };
            var result = CastEnemy(b);
            Assert(result.Hits.Length == 0 && result.Final.Units.All(u => u.Chain == 0));
            Assert(result.Final.Buffs.Length == 2 && result.Final.Buffs.All(x => x.Target == 3) &&
                result.Final.Buffs.Single(x => x.Effect.Id == 233).Silence);
        });
        check("条件状态检查本次目标已有分组，主目标替换沉默，副目标保留易伤", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var marker = Status(234, "BuffParent", 0, 0, 0, 2, 5);
                marker["ConditionAddBuffId"] = 235;
                marker["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = new[] { 100 } });
                marker["alternate"] = Status(235, "Vulnerable", 0, 0.5, 4, 2);
                enemy.Add(marker);
                var mark = Status(236, "Vulnerable", 0, 0.5, 4, 0);
                mark["ConditionAddBuffId"] = 237;
                mark["condition"] = JObject.FromObject(new { LogicalType = 0, MainTarget = 1 });
                mark["alternate"] = Status(237, "BuffParent", 0, 0, 4, 0, 4);
                enemy.Add(mark);
            });
            var s = b.Opposing[0] with { Range = 2, Radius = 1, Repeats = 1 };
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }], Opposing = [s] };
            var buffs = CastEnemy(b).Final.Buffs;
            Assert(buffs.Length == 2 && buffs.Single(x => x.Target == 3).Silence &&
                buffs.Single(x => x.Target == 4).Effect.Id == 236);
            var active = new Buff(s.Hostile[0].Effect, 5, 5, 0);
            var resumed = BattleSequence.Resume(b, [active]);
            Assert(CastEnemy(resumed).Final.Buffs.Any(x => x.Effect.Id == 235 && x.Target == 5));
        });
        check("条件伤害用目标攻魔类型或计入本击增量后的连锁数切换", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0]["ConditionAddBuffId"] = 238;
                enemy[0]["alternate"] = Status(238, "DotDamage", 4, 2, 0, 0);
                enemy[0]["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    AttackType = new[] { 1 }, ChainMore = 4, ChainMultiple = 0 });
                enemy.Add(Status(239, "ChainBuff", 0, 1, 4, 2));
            });
            Turn Case(bool magic) => CastEnemy(b with { Friendly = [b.Friendly[0] with { Magic = magic }] });
            var physical = Case(false);
            Assert(physical.Hits[0].Value == 100 && physical.Hits[1].Effect == 238 && Case(true).Hits[0].Value == 200);
        });
        check("敌方先强化全队再由下一个角色攻击，最大生命治疗立即生效并保留后续治疗", () =>
        {
            var data = Load("Dodge");
            var red = data["board"]!["red"]!["units"]!;
            var caster = red.Single(u => (int)u["id"]! == 5);
            caster["skill"]!["AttackRange"] = 6;
            var heal = Status(205, "Heal", 1, 0.2, 0, 1);
            heal["OwnerType"] = 1;
            var regen = Status(206, "Heal", 1, 0.1, 4, 1);
            regen["OwnerType"] = 1;
            caster["rules"]!["effects"] = new JArray(Status(207, "StatBuff", 3, 0.5, 4, 1), heal, regen);
            var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
            b = b with
            {
                Enemies = b.Enemies.Where(u => u.Id is 5 or 6).Select(u => u with
                    { Hp = 500, MaxHp = 1000, Physical = 100, BasePhysical = 100, Element = 0 }).ToArray(),
                Opposing = b.Opposing.Where(s => s.Actor is 5 or 6).ToArray(),
                Allies = [b.Allies[0] with { Hp = 2000, MaxHp = 2000, Cell = 0, Defense = 0, Element = 0 }]
            };
            var board = BattleSequence.Initial(b) with { RedActions = b.Opposing.ToDictionary(s => s.Actor, s => s.Costume) };
            var reply = BattleSequence.EnemyTurn(b, board);
            Assert(reply.Steps[0].Board.Units.Single(u => u.Id == 6) is { Physical: 150, Hp: 700 });
            Assert(reply.Hits[0].Value == 37 && reply.Final.Units.Single(u => u.Id == 6).Hp == 800);
        });
        check("敌方复活按最大生命恢复，追加持续治疗，复活后不重复触发", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var revival = Status(208, "Revival", 0, 0.5, 4, 2);
                revival["AddBuffId"] = 209;
                revival["revival"] = Status(209, "Heal", 1, 0.1, 4, 2);
                enemy.Add(revival);
            });
            b = b with { Enemies = [b.Enemies.Single() with { Hp = 1, Defense = 0 }] };
            var response = Respond(b);
            var attack = BattleSequence.Advance(b, response.Final, 3, [new(3, 0, Normal: true)]);
            Assert(attack.Hits[0].After == 0 && attack.Steps[0].Board.Units.Single(u => u.Id == 5).Hp == 1000);
            Assert(attack.Final.Units.Single(u => u.Id == 5).Hp == 1200);
            Assert(attack.Final.Buffs.All(x => x.Effect.Id != 208));
        });
        check("斜线、纵列与横排带斜角按主目标和边界保留命中顺序", () =>
        {
            var rules = new Rules(3, 12, 20, 1, 0.1, 50000);
            var actor = new Fighter(13, 1, 1000, 1000, 0, 0, 10, 10, 0, 0, 0, 0);
            var enemies = Enumerable.Range(0, 12).Select(i => actor with { Id = i + 1, Cell = i }).ToArray();
            int[] Cells(int range) => Simulator.Resolve(new Opening(rules, [actor], enemies, 0, 0,
                [new Move(13, true, false, new Effect(1, 3, 1), Range: range, Radius: 2)]))
                .Steps.Single().Targets.Select(id => id - 1).ToArray();
            Assert(Cells(9).SequenceEqual([4, 6]));
            Assert(Cells(10).SequenceEqual([4, 8]));
            Assert(Cells(11).SequenceEqual([4, 1]));
            Assert(Cells(17).SequenceEqual([4, 7, 3]));
            Assert(Cells(18).SequenceEqual([4, 7, 5]));
            Assert(Cells(22).SequenceEqual([4, 3, 5, 6, 7, 8, 9, 10, 11, 0, 1, 2]));
            Assert(Cells(23).SequenceEqual([4, 8, 0]));
            Assert(Cells(24).SequenceEqual([4, 6, 2]));
            Assert(Cells(26).SequenceEqual([4, 3, 5, 0, 2]));
            Assert(Cells(27).SequenceEqual([4, 7, 10, 3, 6, 9, 5, 8, 11]));
            Assert(Cells(31).SequenceEqual([4, 6, 8, 10]));
            Assert(Cells(33).SequenceEqual([4, 6, 7, 8, 9, 10, 11]));
            Assert(Cells(34).SequenceEqual([4, 5, 3, 6, 8, 0, 2]));
        });
        check("击退先命中再移到障碍前，碰撞按被推者最大生命计算，致死不移动", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var push = Status(210, "KnockBack", 3, 0, 3, 0, 4, 0.25);
                enemy[0] = push;
            });
            var target = b.Allies.Single();
            b = b with
            {
                Allies = [target, target with { Id = 4, Cell = 6, MaxHp = 4000 }],
                Opposing = [b.Opposing.Single() with { Repeats = 1, Skip = false }]
            };
            Turn Push(long hp) => BattleSequence.EnemyTurn(b, BattleSequence.Initial(b) with
            {
                Units = [target with { Hp = hp }, b.Allies[1], b.Enemies.Single()],
                RedActions = new Dictionary<int, int> { [5] = b.Opposing.Single().Costume }
            });
            var reply = Push(2000);
            Assert(reply.Hits.Length == 2 && reply.Hits[1] is { Collision: true, Target: 4, Value: 500 });
            Assert(reply.Final.Units.Single(u => u.Id == 3).Cell == 3);
            var fatal = Push(1);
            Assert(fatal.Hits.Length == 1 && fatal.Final.Units.Single(u => u.Id == 3).Cell == 0);
        });
        check("物件退场时按周围目标生命治疗，沉默取消邻近敌人的预约并退回 SP", () =>
        {
            Turn Break(JObject effect)
            {
                var data = Load("Dodge");
                var item = data["board"]!["red"]!["units"]!.Single(u => (int)u["id"]! == 10);
                item["rules"]!["effects"] = new JArray(effect);
                item["skill"]!["AttackRange"] = 12;
                var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
                var enemy = b.Enemies.Single(u => u.Id == 5) with { Cell = 4, Hp = 100, MaxHp = 500 };
                b = b with
                {
                    Allies = [b.Allies.Single(u => u.Id == 1)],
                    Enemies = [enemy, b.Enemies.Single(u => u.Id == 10) with { Cell = 1, Hp = 1 }],
                    Opposing = [b.Opposing.Single(s => s.Actor == 5)]
                };
                return BattleSequence.Open(b, [new(1, 1, Normal: true)]);
            }
            var heal = Status(211, "Heal", 1, 0.5, 0, 1);
            heal["OwnerType"] = 1;
            var healed = Break(heal);
            Assert(healed.Final.Units.Single(u => u.Id == 5).Hp == 350 && healed.Final.RedSp == 12);
            var silenced = Break(Status(212, "BuffParent", 0, 0, 8, 0, 4));
            Assert(silenced.RedActions[5] == 0 && silenced.Final.RedSp == 15 && silenced.Final.Buffs.Single().Silence);
        });
        check("可破坏物存活不阻止野外胜利", () =>
        {
            var data = Load("Destructible");
            var battle = BattleScenario.Extract(new JObject(), data, data).OpeningOnly(new());
            battle = battle with { Enemies = battle.Enemies.Where(u => u.Id is 6 or 9)
                .Select(u => u.Id == 6 ? u with { Hp = 1 } : u).ToArray() };
            var result = BattleSequence.Open(battle, [new(5, 0, Normal: true), new(1, 1, true),
                new(4, 3, true), new(2, 2, Normal: true), new(3, 4, Normal: true)]);
            Assert(result.Won && result.Final.Units.Single(u => u.Id == 9).Hp == 2880);
        });
        check("可破坏物不能掩盖敌人的出手顺序缺失", () =>
        {
            var data = Load("Destructible");
            data["board"]!["red"]!["order"]!.Last!.Remove();
            try { FieldPlan.Solve(data, default, new(), 1); }
            catch (InvalidDataException) { return; }
            throw new Exception("缺失出手单位未拒绝");
        });
        check("第四章四对八含两名驱散敌人，一万组行动内找到全员存活的多回合胜局", () =>
        {
            var data = Load("Dispel");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter() with { AllowDeaths = false };
            Assert(battle.Opposing.Count(s => s.Hostile.Any(m => m.Kind == ModifierKind.Dispel)) == 2);
            var solution = FormationSearch.Solve(battle, quickFirst: true) ?? throw new Exception("四对八未找到胜局");
            Assert(solution.Openings + solution.Finishes <= 10000);
            BattleSequence.VerifyVictory(battle, solution.Orders);
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(plan.Turns.Length is > 1 and <= 4 && plan.Turns.All(t => t.Moves.Length == 4));
            Assert(plan.Turns[0].Fighters.Count(f => !f.Ally) == 8);
        });
        check("高伤四对八重编号后统一求解，复测获胜分支并支持整场执行", () =>
        {
            var data = Load("Attrition");
            var state = new TacticsState { Ready = true, Turn = 1, FieldId = 5, Sp = 15, RedSp = 15, Capture = () => data };
            foreach (string side in new[] { "blue", "red" })
            {
                var team = data["board"]![side]!;
                foreach (var unit in team["units"]!) unit["id"] = 100 - (int)unit["id"]!;
                team["order"] = new JArray(team["order"]!.Values<int>().Select(id => 100 - id));
            }
            state.Fighters = new[] { "blue", "red" }.SelectMany(side => data["board"]![side]!["units"]!.Select(u =>
                new FieldUnit(side == "blue", (int)u["character"]!, (int)u["costume"]!,
                    side == "blue" ? -1 : (int)u["cell"]!, (long)u["hp"]!, Reservation: (int?)u["action"] ?? 0))).ToArray();
            state.Units = state.Fighters.Where(f => f.Ally)
                .Select((f, i) => new TacticsUnit(f.Character, f.Character.ToString(), i, 0, null, 0, false)).ToArray();
            var frame = new GameFrame { Tactics = state };
            var settings = new SolverSettings();
            using var work = new BackgroundWork<FieldPlan>();
            var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, settings);
            Assert(routine.CheckStart(frame) == null);
            var session = routine.CreateSession(frame, new());
            Assert(SpinWait.SpinUntil(() =>
            {
                Assert(session.Advance(1, frame) == null);
                return session.Finished;
            }, TimeSpan.FromSeconds(30)));
            var plan = routine.Plan ?? throw new Exception(session.Status.Message);
            Assert(plan.Critical && routine.Current(state) && settings.AllowCasualties && settings.AllowCritical && settings.RetryLimit == 5);
            Assert(plan.Notices.Any(n => n.Contains("模拟获胜") && n.Contains("/128")));
            Assert(plan.Turns.Length > 1 && plan.Turns.Any(t => t.Moves.Length < 4));
            Assert(plan.Turns.All(t => t.Moves.Length == t.Fighters.Count(f => f.Ally) &&
                t.Moves.Select(m => m.Cell).Distinct().Count() == t.Moves.Length));
            routine.Mode = SolverMode.Execute;
            Assert(routine.CheckStart(frame) == null);
            session = routine.CreateSession(frame, new() { StableFrames = 1 });
            var first = plan.Turns[0];
            state.Units = first.Moves.Select(m => new TacticsUnit(m.Character, m.Character.ToString(), m.Cell,
                m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray();
            frame.Ui["tactics.start"] = new UiTarget { Clickable = true };
            for (int i = 0; i < plan.Turns.Length; i++)
            {
                var current = plan.Turns[i];
                frame.Sequence++;
                frame.Tactics = new TacticsState
                {
                    FieldId = 5, Ready = true, Turn = i * 2 + 1, Sp = current.Sp, RedSp = current.RedSp,
                    Fighters = current.Fighters, Capture = state.Capture,
                    Units = current.Moves.Select(m => new TacticsUnit(m.Character, m.Character.ToString(), m.Cell,
                        m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray()
                };
                Assert(session.Advance(i + 2, frame)?.Target == "tactics.start");
                session.ActionCompleted(frame.Sequence, false);
            }
            frame.Sequence++;
            frame.Battle = new BattleState { WinVisible = true };
            Assert(session.Advance(20, frame) == null && session.Status.Phase == "completed");
            frame.Tactics = state;
            routine.Mode = SolverMode.Arrange;
            Assert(routine.CheckStart(frame) == null);
        });
        check("试算遵守站位锁定与取消，简单盘面优先不依赖暴击的方案", () =>
        {
            var data = Load("Support");
            var red = data["board"]!["red"]!;
            red["units"] = new JArray(red["units"]!.First!);
            red["order"] = new JArray(5);
            red["units"]![0]!["hp"] = 1;
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(!plan.Critical && plan.Turns.Length == 1);
            var locked = FieldPlan.Solve(data, default, new() { Reposition = false }, 1);
            Assert(locked.Notices.Any(n => n.Contains("固定")));
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            try { FormationTrials.Solve(battle, new CancellationToken(true)); }
            catch (OperationCanceledException) { return; }
            throw new Exception("试算未响应取消");
        });
        check("第四章提前击杀后从第三回合独立续算，保留双方 SP 和服装冷却", () =>
        {
            var data = DispelTurnThree();
            var plan = FieldPlan.Solve(data, default, new(), 3);
            Assert(plan.Notices.Length == 0 && plan.Turns.Length == 3);
            var current = plan.Turns[0];
            Assert(current.Sp == 11 && current.RedSp == 3 && current.Fighters.Length == 6);
            Assert(current.Fighters.Any(f => f.Character == 70470 && f.Cell == 9 && f.Hp == 299));
            Assert(current.Fighters.Any(f => f.Character == 70480 && f.Cell == 11 && f.Hp == 282));
            Assert(plan.Turns.Take(2).SelectMany(t => t.Moves).All(m => m.Costume is not (100401 or 161100)));
            Assert(plan.Turns[2].Moves.Any(m => m.Costume is 100401 or 161100));
            Assert(plan.Turns.All(t => t.Moves.Length == 4));

            // 整体平移两个回合，验证预约、搜索和重放都使用同一条时间轴。
            foreach (var record in data["board"]!.SelectTokens("*.units[*].skillTurns.*"))
                ((JValue)record).Value = (int)record + 2;
            var shifted = FieldPlan.Solve(data, default, new(), 5);
            Assert(JToken.DeepEquals(JObject.FromObject(plan), JObject.FromObject(shifted)));
        });
        check("续算仅有减伤的角色时攻魔向零取整，后续强化仍按小数基础值计算", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(703100001, "Barrier", 0, 0.5, 4, 2));
                enemy.Add(Status(337, "StatBuff", 12, 4, 4, 2, magic: 4));
            });
            var enemy = b.Enemies[0] with
            {
                Physical = 32.2, BasePhysical = 32.2, Magic = 17.9, BaseMagic = 17.9, Defense = 0.15
            };
            var barrier = b.Opposing[0].Self.Single(m => m.Kind == ModifierKind.Barrier);
            var resumed = BattleSequence.Resume(b with { Enemies = [enemy], FirstTurn = 3 },
                [new Buff(barrier.Effect, enemy.Id, enemy.Id, 1)]);
            var board = BattleSequence.Initial(resumed);
            Assert(board.Units.Single(u => u.Id == enemy.Id) is { Physical: 32, Magic: 17, Defense: 0.15 });
            Assert(board.Buffs.Single() is { Elapsed: 1, Effect.Rate: 0.5 });
            Assert(CastEnemy(resumed).Final.Units.Single(u => u.Id == enemy.Id) is { Physical: 161, Magic: 89 });
        });
        check("高伤第三回合按战斗编号恢复治疗和属性，减员后保留阵亡格并独立求解", () =>
        {
            var data = Load("Attrition");
            var blue = data["board"]!["blue"]!;
            var red = data["board"]!["red"]!;
            blue["sp"] = 8;
            red["sp"] = 20;
            blue["order"] = new JArray(2, 3, 1, 4);
            red["order"] = new JArray(12, 8, 9, 10, 11, 5, 7, 6);
            var units = blue["units"]!.ToArray();
            blue["units"] = new JArray(units[2], units[1], units[0], units[3]);
            int[] hp = [416, 384, 832, 0, 0, 0, 0, 335, 742, 637, 0, 641];
            int[] positions = [0, 6, 8, 10];
            int[] battleIds = [12, 9, 11, 10, 2, 3, 4, 5, 6, 7, 8, 1];
            int id = 0;
            foreach (var u in blue["units"]!.Concat(red["units"]!))
            {
                u["id"] = ++id;
                u["battleId"] = battleIds[id - 1];
                u["hp"] = u["stats"]!["CST_HEALTH"] = hp[id - 1];
                if (id <= 4) u["cell"] = positions[id - 1];
                else u["action"] = hp[id - 1] > 0 ? (int)u["costume"]! : 0;
                if (id is 1 or 2 or 4 or 12) u["skillTurns"]![(string)u["costume"]!] = id == 12 ? 2 : 1;
                if (id > 3) continue;
                var stats = u["stats"]!;
                u["baseStats"] = stats.DeepClone();
                stats["CST_MAGICDAMAGE"] = (double)stats["CST_MAGICDAMAGE"]! * 1.75;
                stats["CST_CRITICALCHANCE"] = (double)stats["CST_CRITICALCHANCE"]! + 0.5;
                u["buffs"] = new JArray(new[] { 0.75, 1, 0.5 }.Select((value, index) =>
                    JObject.FromObject(new { id = 161000001 + index, source = 9, duration = 4, elapsed = 2, stacks = 0, value })));
            }
            var plan = FieldPlan.Solve(data, default, new() { AllowCritical = false }, 3);
            Assert(!plan.Critical && plan.Turns.Length > 1 && plan.Turns[0].Moves.Length == 3);
            Assert(plan.Turns.All(t => t.Moves.All(move => move.Cell != 10 && move.Character != 16110)));
            blue["units"]![1]!["stats"]!["CST_MAGICDAMAGE"] = 128;
            try { FieldPlan.Solve(data, default, new(), 3); }
            catch (NotSupportedException e) when (e.Message.Contains("实战属性不符")) { return; }
            throw new Exception("重复叠加或缺失属性效果时应停止");
        });
        check("DeathTime 按编队配置跨轮生效，双方同步增伤且不重复叠加，关闭时保留原属性", () =>
        {
            var duel = Duel((_, _) => { });
            var rule = new DeathTimeRule(3, 777, 1, 0.5);
            var battle = duel with
            {
                Rules = duel.Rules with { DeathTime = rule },
                Opposing = [duel.Opposing[0] with { Reservations = [] }],
                Enemies = [duel.Enemies[0] with { MagicDefense = 0.5, BaseMagic = 93.75 }]
            };
            Placement[] order = [new(3, 0, Normal: true)];
            var first = BattleSequence.Open(battle, order);
            Assert(first.Hits.Single().Value == 50 && first.Final.Buffs.Length == 0);
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            var third = BattleSequence.Finish(battle, second.Final, order);
            Assert(third.Hits.Single().Value == 300 && third.Final.Buffs.Count(b => b.Effect.Id == 777) == 2);
            var enemy = third.Final.Units.Single(u => u.Id == 5);
            Assert(enemy.Magic == 187 && enemy.MagicDefense == 0);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            Assert(fourth.Hits.Single().Value == 280);
            var fifth = BattleSequence.Advance(battle, fourth.Final, 5, order);
            Assert(fifth.Hits.Single().Value == 600 && fifth.Final.Buffs.Count(b => b.Effect.Id == 777) == 2);
            foreach (var disabled in new DeathTimeRule?[] { null, rule with { StartTurn = -1 }, rule with { StartTurn = 15 } })
            {
                var other = battle with { FirstTurn = 11, Rules = duel.Rules with { DeathTime = disabled } };
                var normal = BattleSequence.Open(other, order);
                Assert(normal.Hits.Single().Value == 50 && normal.Final.Buffs.Length == 0);
            }
        });
        check("第四章第十一回合还原双方的 DeathTime，剩余两人可在当前回合获胜", () =>
        {
            var data = Load("Attrition");
            data["deathTime"] = JObject.FromObject(new DeathTimeRule(11, 100, 1, 0.5));
            var blue = data["board"]!["blue"]!;
            var red = data["board"]!["red"]!;
            blue["sp"] = 10;
            red["sp"] = 6;
            blue["order"] = new JArray(3, 2, 1, 4);
            red["order"] = new JArray(9, 12, 11, 8, 10, 5, 7, 6);
            var enemies = red["units"]!.ToArray();
            red["units"] = new JArray(enemies[..5], enemies[6], enemies[7], enemies[5]);
            int[] positions = [1, 4, 9, 10, 0, 1, 2, 4, 6, 9, 10, 11];
            int[] battleIds = [11, 9, 12, 10, 2, 3, 4, 5, 6, 8, 1, 7];
            int[] turns = [3, 5, 7, 1, 0, 0, 0, 0, 10, 0, 6, 4];
            int id = 0;
            foreach (var u in blue["units"]!.Concat(red["units"]!))
            {
                u["id"] = ++id;
                u["cell"] = positions[id - 1];
                u["battleId"] = battleIds[id - 1];
                u["action"] = 0;
                if (turns[id - 1] > 0) u["skillTurns"]![(string)u["costume"]!] = turns[id - 1];
                var stats = u["stats"]!;
                int hp = id switch { 2 => 384, 3 => 335, 9 => 441, _ => 0 };
                u["hp"] = stats["CST_HEALTH"] = hp;
                if (hp == 0) continue;
                u["baseStats"] = stats.DeepClone();
                if (id == 9) u["baseStats"]!["CST_MAGICDAMAGE"] = 93.75;
                stats["CST_MAGICDAMAGE"] = id switch { 2 => 256, 9 => 187, _ => 0 };
                stats["CST_PHYSICALDAMAGE"] = id == 3 ? 240 : 0;
                stats["CST_MAGICDEFENSE"] = stats["CST_PHYSICALDEFENSE"] = 0;
                u["buffs"] = new JArray(JObject.FromObject(new { id = 100, type = "DeathTime",
                    source = battleIds[id - 1], duration = 0, elapsed = 0, stacks = 0, value = 1.0 }));
            }
            var plan = FieldPlan.Solve(data, default, new() { AllowCritical = false }, 11);
            Assert(plan.Turns.Single().Moves.Length == 2 && plan.Notices.Contains("双方增伤降防 1 层 · 第 11 回合起"));
            var fixedCells = FieldPlan.Solve(data, default, new() { Reposition = false }, 11);
            Assert(fixedCells.Turns.Single().Moves.Select(m => m.Cell).OrderBy(i => i).SequenceEqual([4, 9]));
            blue["order"] = new JArray(2, 3, 1, 4);
            var fixedOrder = FieldPlan.Solve(data, default, new() { Reorder = false }, 11);
            Assert(fixedOrder.Turns.Single().Moves.Select(m => m.Character).SequenceEqual([16100, 10041]));
            data.Remove("deathTime");
            try { FieldPlan.Solve(data, default, new(), 11); }
            catch (NotSupportedException e) when (e.Message.Contains("持续效果 100")) { return; }
            throw new Exception("缺失关卡配置时不得按已知编号猜测系统效果");
        });
        check("第三章开局沿用敌方实际预约，后续使用率按整数边界、冷却、SP 和服装顺序判断", () =>
        {
            var data = Load("EnemyCritical");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            Assert(battle.Enemies.All(u => u.CritChance == 0.1 && u.CritDamage == 0.5));
            Assert(battle.Opposing.Count(s => s.SelfDestruct) == 6);
            var opening = BattleSequence.Open(battle, [new(3, 3, true), new(1, 11, true), new(2, 6, true)]);
            Assert(opening.RedReservations!.Where(p => p.Value != 0).Select(p => p.Key).Order().SequenceEqual([5, 7, 8]));
            Assert(battle.Friendly.Single(s => s.Actor == 2).SpGain == 3);
            Assert(opening.Final.BlueSp == battle.BlueSp - battle.Friendly.Sum(s => s.Cost) + 3);
            var caster = battle.Opposing.First();
            var first = caster.Reservations.Single();
            Assert(first.SkillUseRate == 0.5);
            var backup = first with { Costume = 123, SkillUseRate = 1 };
            caster = caster with { Reservations = [first, backup] };
            var history = new Dictionary<(int, int), int>();
            Assert(BattleSequence.Reserve(caster, 3, history, 3, random: new Roll(50)) == first);
            Assert(BattleSequence.Reserve(caster, 3, history, 3, random: new Roll(51)) == backup);
            Assert(BattleSequence.Reserve(caster, 2, history, 3, first.Costume) == null);
            history[(caster.Actor, first.Costume)] = 3;
            Assert(BattleSequence.Reserve(caster, 3, history, 3, first.Costume) == backup);
        });
        check("敌方暴击可作用于普攻与自爆，自爆结算全部目标后死亡占格，双方全灭不算胜利", () =>
        {
            var data = Load("EnemyCritical");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            var enemy = battle.Enemies.Single(u => u.Id == 5);
            battle = battle with
            {
                Enemies = [enemy], Opposing = [battle.Opposing.Single(s => s.Actor == 5)], AllowPlayerCritical = false,
                Allies = battle.Allies.Select((u, i) => u with { Cell = i == 0 ? 4 : i, Hp = 5000, MaxHp = 5000 }).ToArray()
            };
            Turn Reply(int action, int roll, long hp = 5000)
            {
                var board = BattleSequence.Initial(battle) with
                {
                    RedActions = new Dictionary<int, int> { [5] = action },
                    Units = [.. battle.Allies.Select(u => u with { Hp = hp }), enemy]
                };
                return BattleSequence.Advance(battle, board, 2, null, new Roll(roll));
            }
            var normal = Reply(0, 99);
            Assert(!normal.Won && Reply(0, 0).Hits.Single().Value > normal.Hits.Single().Value);
            var blast = Reply(703400, 0);
            Assert(blast.Won && blast.Hits.Length > 1 && blast.Hits[0].Value > Reply(703400, 99).Hits[0].Value);
            var dead = blast.Final.Units.Single(u => u.Id == 5);
            Assert(dead.Hp == 0 && dead.Cell == enemy.Cell && blast.Final.SkillTurns[(5, 703400)] == 2);
            Assert(!Reply(703400, 0, 1).Won);
        });
        check("第三章三对七在关闭我方随机暴击时仍复测敌方风险，预览逐轮核对预约变化", () =>
        {
            foreach (bool allow in new[] { true, false })
            {
                var plan = FieldPlan.Solve(Load("EnemyCritical"), default, new() { AllowCritical = allow }, 1);
                Assert(plan.Critical && plan.Turns.Length > 1 && plan.Notices.Any(n => n.Contains("/128")));
                var first = plan.Turns[0];
                Assert(first.Fighters.Count(u => u.Reservation == 703400) == 3);
                var next = plan.Turns[1];
                var state = new TacticsState { Sp = next.Sp, RedSp = next.RedSp, Fighters = next.Fighters.ToArray() };
                Assert(next.Matches(state));
                int index = Array.FindIndex(state.Fighters, u => !u.Ally);
                var current = state.Fighters[index];
                state.Fighters[index] = current with { Reservation = current.Reservation == 0 ? current.Costume : 0 };
                Assert(!next.Matches(state));
            }
        });
        check("备用服装吸血按命中前当前生命逐人结算，受生命倍率上限约束，回复不超过最大生命", () =>
        {
            var data = Load("Vampire");
            var battle = BattleScenario.Extract(new JObject(), data, data).Encounter();
            var main = battle.Opposing.Single(s => s.Actor == 10);
            var vampire = main.Alternatives.Single();
            Assert(vampire is { Costume: 705101, TrueDamage: true, VampireHealRate: 0.25, Damage.Stat: 2 });
            battle = battle with
            {
                FirstTurn = 3, InitialSkillTurns = new Dictionary<(int, int), int> { [(10, 705100)] = 2 },
                Opposing = [main], Enemies = [battle.Enemies.Single(u => u.Id == 10) with { CritChance = 1, CritDamage = 3 }]
            };
            var opening = BattleSequence.Open(battle, [new(1, 1, Normal: true), new(2, 0, Normal: true),
                new(3, 4, Normal: true), new(4, 2, Normal: true)]);
            Assert(opening.RedActions[10] == 705101);
            Turn Reply(long hp, long ownerHp, double limit, int element = 0)
            {
                var board = opening.Final with
                {
                    Units = opening.Final.Units.Select(u => u.Id == 10 ? u with { Hp = ownerHp } :
                        u with { Hp = hp, Element = element, MagicDefense = 0.9 }).ToArray()
                };
                return BattleSequence.EnemyTurn(battle with { Rules = battle.Rules with { HpLimit = limit } }, board);
            }
            var reply = Reply(101, 100, 50000);
            Assert(reply.Hits.Length == 4 && reply.Hits.All(h => h is { Value: 80, Before: 101, After: 21, Effect: 705101001 }));
            Assert(reply.Final.Units.Single(u => u.Id == 10).Hp == 180);
            Assert(reply.Final.SkillTurns[(10, 705100)] == 2 && reply.Final.SkillTurns[(10, 705101)] == 4);
            Assert(BattleSequence.Reserve(main, 20, reply.Final.SkillTurns, 5) == null);
            var capped = Reply(200, 1620, 51);
            Assert(capped.Hits.All(h => h.Value == 40) && capped.Final.Units.Single(u => u.Id == 10).Hp == 1624);
            var lethal = Reply(104, 100, 50000, 3);
            Assert(lethal.Hits.All(h => h.Value == 124 && h.After == 0) && lethal.Final.Units.Single(u => u.Id == 10).Hp == 224);
        });
        check("第四章四对六包含吸血备用技能时可以整场求解，不支持的吸血组合仍明确报告", () =>
        {
            var data = Load("Vampire");
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(plan.Turns.Length > 1 && !plan.Notices.Any(n => n.Contains("仅搜索本回合")));
            var effect = data["board"]!["red"]!["units"]!.Last!["rules"]!["reservations"]![1]!["alternate"]!["effects"]![0]!;
            effect["AddBuffId"] = 99;
            try { BattleScenario.Extract(new JObject(), data, data).Encounter(); }
            catch (NotSupportedException e) when (e.Message.Contains("Vampire")) { return; }
            throw new Exception("未解析的吸血附加效果不得静默跳过");
        });
        check("后续回合有未还原的持续效果时停止求解", () =>
        {
            var data = DispelTurnThree();
            data["board"]!["blue"]!["units"]![0]!["buffs"] = new JArray(new JObject { ["id"] = 161000002 });
            try { FieldPlan.Solve(data, default, new(), 3); }
            catch (NotSupportedException e) when (e.Message.Contains("持续效果")) { return; }
            throw new Exception("忽略了准备盘面的持续效果");
        });
        check("后续回合按敌方独立冷却核对预约，预约不符才限制为本回合搜索", () =>
        {
            var data = DispelTurnThree();
            var red = data["board"]!["red"]!;
            red["sp"] = 8;
            var plan = FieldPlan.Solve(data, default, new(), 3);
            Assert(plan.Notices.Length == 0);
            red["units"]!.Single(u => (int)u["id"]! == 11)["skillTurns"] = new JObject();
            plan = FieldPlan.Solve(data, default, new(), 3);
            Assert(plan.Notices.Any(n => n.Contains("仅搜索本回合") && n.Contains("敌方预约")));
            Assert(plan.Notices.Any(n => n.Contains("100401") && n.Contains("冷却")));
        });
        check("续算只给存活队员布阵，保留我方阵亡格", () =>
        {
            var data = DispelTurnThree();
            data["board"]!["blue"]!["units"]![0]!["hp"] = 0;
            foreach (var u in data["board"]!["red"]!["units"]!)
                if ((long)u["hp"]! > 0) u["hp"] = 1;
            var plan = FieldPlan.Solve(data, default, new(), 3);
            Assert(plan.Notices.Length == 0 && plan.Turns.Length > 0);
            Assert(plan.Turns.All(t => t.Moves.Length == 3 && t.Moves.All(m => m.Cell != 0 && m.Character != 16090)));
        });
        check("四对七按 SP 预约五个技能和两次普攻，七敌首轮全灭不依赖暴击", () =>
        {
            var data = Load("Support");
            var plan = FieldPlan.Solve(data, default, new(), 1);
            var moves = plan.Turns.Single().Moves;
            Assert(!plan.Notices.Any(n => n.Contains("禁用") || n.Contains("仅搜索")));
            var battle = Support();
            var order = moves.Select(m => new Placement((int)data["board"]!["blue"]!["units"]!
                .Single(u => (int)u["character"]! == m.Character)["id"]!, m.Cell, m.Costume > 0,
                m.Burst, m.Costume == 0)).ToArray();
            foreach (double crit in new[] { 0d, 1d })
            {
                var variant = battle with { Allies = battle.Allies.Select(u => u with { CritChance = crit }).ToArray() };
                var result = BattleSequence.Open(variant, order);
                Assert(result.Won && result.Final.Units.Where(u => u.Id >= 5).All(u => u.Hp == 0));
            }
            var normal = BattleSequence.Open(battle, order.Select(p => p with { Cast = false, Normal = true }).ToArray());
            Assert(normal.Final.RedSp == 0 && normal.RedActions.Count == 7);
            Assert(normal.RedActions.Where(p => p.Value == 0).Select(p => p.Key).Order().SequenceEqual([6, 11]));
        });
        check("沉默取消已预扣的技能，敌方改用普攻，效果到期可再次预约", () =>
        {
            var battle = Support();
            battle = battle with { Enemies = [battle.Enemies.Single(u => u.Id == 5) with { Hp = 3000, MaxHp = 3000 }],
                Opposing = [battle.Opposing.Single(s => s.Actor == 5)] };
            Placement[] order = [new(4, 1, true), new(1, 0, Normal: true), new(2, 2, Normal: true), new(3, 3, Normal: true)];
            var first = BattleSequence.Open(battle, order);
            Assert(first.RedActions[5] == 0 && first.Final.RedSp == 15 && first.Final.Buffs.Any(b => b.Silence));
            var reply = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(reply.Hits.Single().Effect == 0 && !reply.Final.Buffs.Any(b => b.Silence));
            order[0] = new(4, 1, Normal: true);
            Assert(BattleSequence.Finish(battle, reply.Final, order).RedActions[5] == 704600);
        });
        check("敌方折线范围按阵营镜像，逐击减伤、吸取 SP、受击回 SP 和回合末治疗", () =>
        {
            var battle = Support();
            battle = battle with { Enemies = [battle.Enemies.Single(u => u.Id == 9)],
                Opposing = [battle.Opposing.Single(s => s.Actor == 9)] };
            var first = BattleSequence.Open(battle, [new(1, 1, true), new(3, 0, true),
                new(2, 6, Normal: true), new(4, 4, Normal: true)]);
            Assert(first.Final.BlueSp == 14 && first.Final.Units.Single(u => u.Id == 1).Magic == 224);
            var reply = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(reply.Hits.Select(h => h.Target).SequenceEqual([3, 2, 3, 2]));
            Assert(reply.Hits.Select(h => h.Value).SequenceEqual([40L, 135L, 44L, 148L]));
            Assert(reply.Final.BlueSp == 12 && reply.Final.RedSp == 20);
            Assert(reply.Final.Units.Single(u => u.Id == 3).Hp == 832 && reply.Final.Units.Single(u => u.Id == 2).Hp == 357);
        });
        check("敌方沉默限制下轮施法，持续治疗与魔法力、暴击率加成同时到期", () =>
        {
            var battle = Support();
            battle = battle with { Enemies = [battle.Enemies.Single(u => u.Id == 5) with { Hp = 5000, MaxHp = 5000 }],
                Opposing = [battle.Opposing.Single(s => s.Actor == 5)] };
            Placement[] order = [new(1, 0, true), new(4, 1, Normal: true), new(2, 2, Normal: true), new(3, 3, Normal: true)];
            var first = BattleSequence.Open(battle, order);
            var second = BattleSequence.EnemyTurn(battle, first.Final);
            Assert(second.Final.Buffs.Any(b => b.Target == 4 && b.Silence));
            order[0] = new(1, 0, Normal: true);
            order[1] = new(4, 1, true);
            bool refused = false;
            try { BattleSequence.Finish(battle, second.Final, order); }
            catch (NotSupportedException) { refused = true; }
            Assert(refused);
            order[1] = new(4, 1, Normal: true);
            var third = BattleSequence.Finish(battle, second.Final, order);
            Assert(third.Final.Units.Single(u => u.Id == 1).Magic == 224);
            var fourth = BattleSequence.Advance(battle, third.Final, 4, null);
            var healer = fourth.Final.Units.Single(u => u.Id == 1);
            Assert(healer.Magic == 128 && healer.CritChance == 0.1 && !fourth.Final.Buffs.Any(b => b.Source == 1));
        });
        check("开局敌方未按可用 SP 预约时拒绝跨回合推演", () =>
        {
            var data = Load("Support");
            data["board"]!["red"]!["units"]![0]!["action"] = 0;
            try { BattleScenario.Extract(new JObject(), data, data).Encounter(); }
            catch (NotSupportedException e) when (e.Message.Contains("预约")) { return; }
            throw new Exception("未核对敌方开局预约");
        });
        check("受击子效果无法解析时不假设 SP 回复", () =>
        {
            var data = Load("Support");
            data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3)["rules"]!["effects"]![0]!["wounded"]!["ClassType"] = "Heal";
            var notices = new List<string>();
            BattleScenario.Extract(new JObject(), data, data).OpeningOnly(notices);
            Assert(notices.Single().Contains("受击附加效果"));
        });
        check("四段攻击的前置驱散影响首击，后置驱散从第二击起生效，受击回复先被移除", () =>
        {
            foreach (bool before in new[] { true, false })
            {
                var battle = Duel((guard, enemy) =>
                {
                    var dispel = Status(21, "BuffGroupCancel", 0, 0, 0, 0, 1, 9000);
                    enemy.Insert(before ? 0 : 1, dispel);
                    guard.Add(Status(22, "StatBuff", 6, 0.5, 4, 2));
                });
                var reply = Respond(battle);
                Assert(reply.Hits.Select(h => h.Value).SequenceEqual(new long[] { before ? 100 : 15, 110, 120, 130 }));
                Assert(reply.Final.BlueSp == 4 && reply.Final.Buffs.Length == 0);
                Assert(reply.Final.Units.Single(u => u.Id == 3).MagicDefense == 0);
            }
        });
        check("驱散保留减益、排除组和特殊来源，按残留状态重算攻防与暴伤", () =>
        {
            var battle = Duel((guard, enemy) =>
            {
                guard.Clear();
                var keep = Status(31, "StatBuff", 4, 0.5, 4, 2);
                keep["groups"] = new JArray(9000);
                var special = Status(32, "StatBuff", 8, 0.2, 4, 2);
                special["BuffMakerType"] = 5;
                var debuff = Status(33, "StatBuff", 4, -0.25, 4, 2);
                debuff["BuffType"] = 1;
                guard.Add(keep);
                guard.Add(special);
                guard.Add(debuff);
                guard.Add(Status(34, "StatBuff", 4, 0.5, 4, 2));
                guard.Add(Status(35, "Barrier", 0, 0.2, 4, 2));
                enemy.Add(Status(36, "BuffGroupCancel", 0, 0, 0, 0, 1, 9000));
            });
            var reply = Respond(battle);
            Assert(reply.Final.Buffs.Select(b => b.Effect.Id).SequenceEqual([31, 32, 33]));
            var ally = reply.Final.Units.Single(u => u.Id == 3);
            Assert(ally.Magic == 125 && ally.CritDamage == 0.2);
        });
        check("压制按施加顺序削弱正向防御，保留基础和减益，到期或驱散后恢复", () =>
        {
            Turn Case(bool before, int duration, bool dispel = false)
            {
                var battle = Duel((guard, enemy) =>
                {
                    guard.RemoveAt(1);
                    guard.Add(Status(301, "StatBuff", 6, 0.4, 6, 2));
                    guard.Add(Status(302, "StatBuff", 6, -0.1, 6, 2));
                    var pressure = Status(303, "Pressure", 0, 0.5, duration, 0);
                    pressure["BuffType"] = 1;
                    enemy.Insert(before ? 0 : 1, pressure);
                    if (dispel) enemy.Add(Status(304, "BuffGroupCancel", 0, 0, 0, 0, 2));
                });
                return Respond(battle with { Allies = [battle.Allies[0] with { MagicDefense = 0.2 }] });
            }
            var before = Case(true, 4);
            Assert(before.Hits[0].Value == 70 && Case(false, 4).Hits[0].Value == 50);
            Assert(Math.Abs(before.Final.Units.Single(u => u.Id == 3).MagicDefense - 0.3) < 1e-6);
            Assert(Case(true, 1).Final.Units.Single(u => u.Id == 3).MagicDefense == 0.5);
            Assert(Case(true, 4, true).Hits[1].Value == 55);
        });
        check("受伤比例反击按护盾吸收前的每段伤害计算，次数耗尽即止", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var reflect = Status(305, "WoundedAddBuff", 0, 2, 2, 2, 10);
                reflect["BuffCountType"] = 1;
                guard.Add(reflect);
                guard.Add(Status(306, "EnergyGuard", 1, 1, 4, 2));
            });
            var reply = Respond(b with { Enemies = [b.Enemies[0] with { Defense = 0.5, MagicDefense = 0.5 }] });
            Assert(reply.Hits.Where(h => h.Counter).Select(h => h.Value).SequenceEqual([100L, 110L]));
            Assert(reply.Final.Units.Single(u => u.Id == 3).Hp == 2000);
        });
        check("全体反击逐格命中攻击者同队，受击附加护盾由受击者提供", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(307, "WoundedAddBuff", 4, 1, 4, 2, magic: 3));
                var shield = Status(308, "WoundedAddBuff", 0, 0, 4, 2, magic: 2);
                shield["AddBuffId"] = 309;
                shield["wounded"] = Status(309, "EnergyGuard", 4, 4, 4, 1);
                guard.Add(shield);
            });
            b = b with { Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 2 }],
                Opposing = [b.Opposing[0] with { Repeats = 1 }] };
            var reply = Respond(b);
            Assert(reply.Hits.Where(h => h.Counter).Select(h => h.Target).SequenceEqual([5, 6]));
            Assert(reply.Final.Buffs.Single(x => x.Effect.Id == 309).Shield == 400);
        });
        check("状态组按存活人数叠加连锁加成，同人多效果只计一次", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(310, "StatBuff", 3, 0.1, 4, 2));
                enemy.Add(Status(311, "StatBuff", 3, 0.1, 4, 2));
                enemy.Add(Status(312, "StatBuff", 3, -0.1, 4, 0));
                var checkGroup = Status(313, "BuffGroupCheckAddBuff", 0, 100, 0, 2);
                var bonus = Status(314, "ChainBonusBuff", 0, 0.02, 4, 2);
                bonus["OverLapCount"] = 1;
                bonus["OverLapMax"] = 3;
                checkGroup["AddBuffId"] = 314;
                checkGroup["counted"] = bonus;
                enemy.Add(checkGroup);
            });
            var initial = CastEnemy(b);
            Assert(initial.Hits[1].Value == 110 && initial.Final.Buffs.Single(x => x.Effect.Id == 314).Stacks == 2);
            var next = CastEnemy(BattleSequence.Resume(b, initial.Final.Buffs));
            Assert(next.Hits[1].Value == 114 && next.Final.Buffs.Single(x => x.Effect.Id == 314).Stacks == 3);
        });
        check("条件真实伤害跳过防御，副目标即死保留主目标伤害", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0]["ConditionAddBuffId"] = 315;
                enemy[0]["alternate"] = Status(315, "DotDamage", 4, 1, 0, 0, 1);
                enemy[0]["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    ChainMore = 2, ChainMultiple = 0 });
            });
            var turn = CastEnemy(b with { Allies = [b.Allies[0] with { MagicDefense = 0.5 }] });
            Assert(turn.Hits[0].Value == 50 && turn.Hits[1].Value == 110);
            b = Duel((_, enemy) =>
            {
                enemy[0]["ConditionAddBuffId"] = 316;
                enemy[0]["alternate"] = Status(316, "InstantDeath", 0, 0, 0, 0, 1);
                enemy[0]["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    SubTarget = 1, ChainMultiple = 0 });
            });
            var s = b.Opposing[0] with { Range = 2, Radius = 1, Repeats = 1 };
            turn = CastEnemy(b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }], Opposing = [s] });
            Assert(turn.Hits.Single().Target == 3 && turn.Final.Units.Single(u => u.Id == 4).Hp == 0);
        });
        check("我方范围强化按施法者位置选取队友，连锁增伤读取命中前层数", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(325, "EnhancedDamage", 0, 1, 4, 3, 4, 1));
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["AttackRange"] = 4;
                unit["skill"]!["AttackRangeCount"] = 1;
            });
            var attack = b.Friendly[0] with { Actor = 4, Team = [], Range = 0, Repeats = 3, Damage = new Effect(326, 4, 1) };
            b = b with
            {
                Rules = b.Rules with { ChainRate = 0.1 },
                Friendly = [b.Friendly[0], attack with { Cost = 0, Magic = true }],
                Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }]
            };
            Turn Cast(int cell) => BattleSequence.Open(b, [new(3, 0, true), new(4, cell, true)]);
            Assert(Cast(1).Hits.Select(h => h.Value).SequenceEqual([200L, 220L, 120L]));
            Assert(Cast(2).Hits.Select(h => h.Value).SequenceEqual([100L, 110L, 120L]));
        });
        check("我方范围强化按每个队友的攻魔类型替换，爆发同时延长两个分支", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var stat = Status(441, "StatBuff", 3, 0.5, 4, 3);
                stat["ConditionAddBuffId"] = 442;
                stat["condition"] = JObject.FromObject(new { LogicalType = 0, AttackType = new[] { 1 } });
                stat["alternate"] = Status(442, "StatBuff", 4, 0.5, 4, 3);
                guard.Add(stat);
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["AttackRange"] = 12;
                unit["rules"]!["bursts"] = new JArray(JObject.FromObject(new
                {
                    Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                    SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                    ValueType = new[] { 12, 32 }, BuffOrder = new[] { 0, 0 }, ModifyValue = new[] { 2, 2 },
                    BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
                }));
            });
            b = b with { Friendly = [b.Friendly[0] with { Magic = true }, b.Friendly[0] with { Actor = 4, Magic = false }],
                Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }] };
            var board = BattleSequence.Open(b, [new(3, 0, true, 1), new(4, 1, Normal: true)]).Final;
            Assert(board.Buffs.Single(m => m.Target == 3).Effect is { Id: 442, Duration: 6 });
            Assert(board.Buffs.Single(m => m.Target == 4).Effect is { Id: 441, Duration: 6 });
            Assert(BattleSequence.Initial(BattleSequence.Resume(b, board.Buffs)).Buffs.Length == 2);
        });
        check("我方剩余 SP 施法使用预扣余量，持续回复在每个单方回合末生效", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(443, "DotDamage", 4, 1, 0, 0, 40, 0.5));
                guard.Add(Status(444, "SkillPointBuff", 0, 1, 2, 2));
            });
            b = b with { Friendly = [b.Friendly[0] with { Cost = 2, Repeats = 1 }] };
            var first = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(first.Hits[0].Value == 250 && first.Final.BlueSp == 1);
            var reply = BattleSequence.EnemyTurn(b, first.Final);
            Assert(reply.Final.BlueSp == 2 && reply.Final.Buffs.All(m => m.Effect.Id != 444));
        });
        check("我方连锁追加取同段最大增量，层数强化从下一段生效", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(451, "DotDamage", 4, 1, 0, 0));
                guard.Add(Status(452, "ChainBuff", 0, 1, 4, 2));
                var mark = Status(453, "ChainAddBuff", 0, 0, 4, 2);
                var bonus = Status(454, "StatBuff", 4, 0.1, 4, 2);
                bonus["OverLapCount"] = 1;
                bonus["OverLapMax"] = 3;
                mark["AddBuffId"] = 454;
                mark["counted"] = bonus;
                guard.Add(mark);
            });
            b = b with { Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 1 }],
                Opposing = [b.Opposing[0], b.Opposing[0] with { Actor = 6 }],
                Friendly = [b.Friendly[0] with { Range = 6, Repeats = 2 }] };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits.Length == 4 && turn.Hits[0].Value == 100 && turn.Hits[1].Value == 100);
            Assert(turn.Hits[2].Value == (long)(decimal)(120 * (1 + 2 * b.Rules.ChainRate)));
            Assert(turn.Final.Buffs.Single(m => m.Effect.Id == 454).Stacks == 3);
        });
        check("我方易伤按本段连锁选择分支，再按施法者属性生效", () =>
        {
            long Hit(int element, int chain)
            {
                var b = Duel((guard, _) =>
                {
                    guard.Clear();
                    var status = Status(455, "Vulnerable", 0, 0.5, 4, 0);
                    status["ConditionAddBuffId"] = 456;
                    status["condition"] = JObject.FromObject(new { LogicalType = 0, ChainMore = 2 });
                    status["alternate"] = Status(456, "Vulnerable", 0, 1, 4, 0, 6);
                    guard.Add(Status(457, "ChainBuff", 0, chain, 2, 2));
                    guard.Add(status);
                    guard.Add(Status(458, "DotDamage", 4, 1, 0, 0));
                });
                b = b with { Allies = [b.Allies[0] with { Element = element }], Enemies = [b.Enemies[0] with { Element = element }] };
                return BattleSequence.Open(b, [new(3, 0, true)]).Hits[0].Value;
            }
            Assert(Hit(4, 0) == 150 && Hit(4, 1) == 200 && Hit(3, 1) == 100);
        });
        check("我方免疫从表中读取治疗组，清除旧治疗并阻止同组新治疗", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(459, "Heal", 4, 1, 4, 2));
                var block = Status(460, "Immune", 0, 24, 2, 2, 1);
                block["immunity"] = JObject.FromObject(new { Id = 24, BuffClassType = new[] { "Heal" },
                    BuffSubType = new[] { 0 }, BuffGroupType = new[] { 100 } });
                guard.Add(block);
                guard.Add(Status(461, "Heal", 4, 1, 0, 2));
                var other = Status(462, "Heal", 4, 0.5, 0, 2);
                other["groups"] = new JArray(101);
                guard.Add(other);
            });
            b = b with { Allies = [b.Allies[0] with { Hp = 1000 }] };
            var board = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            Assert(board.Units.Single(u => u.Id == 3).Hp == 1050 && board.Buffs.Single().Effect.Id == 460);
        });
        check("我方受击追加在标记之后合并扣血，不重复增加连锁", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(463, "DotDamage", 4, 1, 0, 0));
                guard.Add(Status(464, "HitCountReactiveBuff", 4, 0.45, 2, 0));
            });
            b = b with { Friendly = [b.Friendly[0] with { Repeats = 2 }] };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            long basis = (long)(decimal)(100 * (1 + b.Rules.ChainRate));
            Assert(turn.Hits[0].Value == 100 && turn.Hits[1].Value == basis + (long)(decimal)(basis * 0.45));
            Assert(turn.Final.Units.Single(u => u.Id == 5).Chain == 2);
        });
        check("我方光环保留施放档位，重排站位和到期时同步重算属性", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var aura = Status(470, "Aura", 0, 0, 3, 3);
                var boost = Status(471, "StatBuff", 11, 0.5, 0, 1, magic: 0.2);
                boost["BuffCountType"] = 3;
                aura["aura"] = boost;
                aura["AddBuffId"] = 471;
                guard.Add(aura);
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["AttackRange"] = 4;
                unit["skill"]!["AttackRangeCount"] = 1;
                unit["rules"]!["bursts"] = new JArray(JObject.FromObject(new
                {
                    Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                    SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                    ValueType = new[] { 20 }, BuffOrder = new[] { 0 }, ModifyValue = new[] { 0.25 },
                    BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
                }));
            });
            var other = b.Allies[0] with { Id = 4, Cell = 1, ElementDamage = 0 };
            b = b with { Allies = [b.Allies[0], other], Friendly = [b.Friendly[0], b.Friendly[0] with { Actor = 4, Self = [], Bursts = [] }] };
            Board Cast(int level) => BattleSequence.Open(b, [new(3, 0, true, level), new(4, 1, Normal: true)]).Final;
            var board = Cast(0);
            Assert(board.Units.Single(u => u.Id == 4) is { ElementDamage: 0.5, CritChance: 0.2 });
            Assert(Cast(1).Units.Single(u => u.Id == 4).ElementDamage == 0.75);
            var resume = BattleSequence.Initial(BattleSequence.Resume(b, board.Buffs.Select(m =>
                new Buff(m.Effect, m.Source, m.Target, m.Elapsed))));
            Assert(resume.Units.Single(u => u.Id == 4).ElementDamage == 0.5);
            var reply = BattleSequence.EnemyTurn(b, board);
            var next = BattleSequence.Finish(b, reply.Final, [new(3, 0, Normal: true), new(4, 2, Normal: true)]);
            Assert(next.Steps[0].Board.Units.Single(u => u.Id == 4).CritChance == 0);
            Assert(next.Final.Buffs.All(m => m.Effect.Id is not (470 or 471)) && next.Final.Units.Single(u => u.Id == 3).CritChance == 0);
        });
        check("我方特殊目标按行动顺序选择下一位，末位回到队首", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(472, "EnhancedDamage", 0, 1, 4, 4));
                guard.Add(Status(473, "CoolTimeChange", 0, -2, 0, 4, 11));
            });
            var attack = b.Friendly[0] with { Actor = 4, Team = [], Repeats = 1, Cost = 0, Damage = new Effect(474, 4, 1) };
            b = b with { Friendly = [b.Friendly[0], attack], Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }] };
            var first = BattleSequence.Open(b, [new(3, 0, true), new(4, 1, true)]);
            var last = BattleSequence.Open(b, [new(4, 1, true), new(3, 0, true)]);
            Assert(first.Hits.Single().Value == 200 && last.Hits.Single().Value == 100);
            Assert(last.Final.SkillTurns[(4, attack.Costume)] == -1 && last.Final.Buffs.Single().Target == 4);
        });
        check("我方保留连锁按上限跨回合，效果失效后清零", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(475, "DotDamage", 4, 1, 0, 0));
                guard.Add(Status(476, "ChainKeeperBuff", 0, 2, 2, 0));
            });
            b = b with { Friendly = [b.Friendly[0] with { Repeats = 3 }] };
            var first = BattleSequence.Open(b, [new(3, 0, true)]);
            var reply = BattleSequence.EnemyTurn(b, first.Final);
            var next = BattleSequence.Finish(b, reply.Final, [new(3, 0, Normal: true)]);
            int Chain(Turn t) => t.Final.Units.Single(u => u.Id == 5).Chain;
            Assert(Chain(first) == 3 && Chain(reply) == 2 && Chain(next) == 1);
        });
        check("我方吸收范围减益按实际清除条目叠加，排除组不参与", () =>
        {
            var b = Duel((guard, enemy) =>
            {
                guard.Clear();
                var cancel = Status(477, "BuffGroupCancel", 0, 0, 0, 3, 6, 9000);
                var bonus = Status(478, "EnhancedDamage", 0, 0.1, 4, 3);
                bonus["OverLapCount"] = 1;
                bonus["OverLapMax"] = 15;
                cancel["AddBuffId"] = 478;
                cancel["counted"] = bonus;
                guard.Add(cancel);
                foreach (var id in new[] { 479, 480 })
                {
                    var debuff = Status(id, "StatBuff", 4, -0.1, 4, 0);
                    debuff["BuffType"] = 1;
                    if (id == 480) debuff["groups"] = new JArray(9000);
                    enemy.Add(debuff);
                }
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["AttackRange"] = 21;
                unit["skill"]!["AttackRangeCount"] = 3;
            });
            b = b with { Friendly = [b.Friendly[0], b.Friendly[0] with { Actor = 4, Team = [] }],
                Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }] };
            b = BattleSequence.Resume(b, [new(new Effect(479, 4, -0.1, 4), 5, 3, 0),
                new(new Effect(479, 4, -0.1, 4), 5, 4, 0), new(new Effect(480, 4, -0.1, 4), 5, 4, 0)]);
            var board = BattleSequence.Open(b, [new(3, 0, true), new(4, 1, Normal: true)]).Final;
            Assert(board.Buffs.Count(m => m.Effect.Id == 478 && m.Stacks == 2) == 2);
            Assert(board.Buffs.All(m => m.Effect.Id != 479) && board.Buffs.Any(m => m.Effect.Id == 480));
        });
        check("我方场地附带的同倍率显示效果不重复强化或计入普通增益", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(481, "DotDamage", 4, 1, 0, 0));
                var area = Status(482, "BattleAreaBuff", 0, 35, 0, 2);
                var stat = Status(483, "StatBuff", 4, 0.6, 10, 2);
                stat["BuffMakerType"] = 5;
                area["fields"] = new JArray(new JObject { ["TeamType"] = 1, ["effect"] = stat });
                guard.Add(area);
                guard.Add(Status(484, "BuffParent", 0, 0.6, 10, 2, 5));
            });
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits[0].Value == 160 && turn.Final.Buffs.Single().Effect.Id == 483);
        });
        check("我方变身沿用原服装免 SP 连续施放，冷却和持续时间不刷新", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(490, "DotDamage", 4, 0.1, 0, 0));
                guard.Add(Status(491, "Transformation", 0, 61303, 6, 2));
            });
            var skill = b.Friendly[0] with { Cost = 5, Cooldown = 7, Repeats = 1 };
            b = b with { Friendly = [skill] };
            var order = new Placement[] { new(3, 0, true) };
            var board = BattleSequence.Open(b, order).Final;
            Assert(board.BlueSp == 0 && board.SkillTurns[(3, skill.Costume)] == 1);
            for (int turn = 2; turn <= 6; turn++)
            {
                board = BattleSequence.Advance(b, board, turn, turn % 2 == 0 ? null : order).Final;
                Assert(board.BlueSp == 0 && board.SkillTurns[(3, skill.Costume)] == 1);
                if (turn < 6) Assert(board.Buffs.Single(m => m.Effect.Id == 491).Elapsed == turn);
            }
            Assert(!board.Buffs.Any(m => m.Effect.Id == 491));
            try { BattleSequence.Advance(b, board with { BlueSp = 5 }, 7, order); }
            catch (NotSupportedException e) when (e.Message.Contains("冷却")) { return; }
            throw new Exception("变身结束后提前解除了技能冷却");
        });
        check("我方特殊全体持续伤害逐段增加连锁，回合末只扣一次", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var dot = Status(492, "DotDamage", 3, 5, 2, 0);
                dot["BuffType"] = 1;
                guard.Add(dot);
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["rules"]!["range"] = 6;
                unit["skill"]!["AttackRange"] = 6;
                unit["skill"]!["RepeatCount"] = 3;
            });
            b = b with { Allies = [b.Allies[0] with { Physical = 100 }], Friendly = [b.Friendly[0] with { Magic = false }],
                Enemies = [b.Enemies[0] with { Defense = 0 }, b.Enemies[0] with { Id = 6, Cell = 1, Defense = 0 }],
                Opposing = [b.Opposing[0], b.Opposing[0] with { Actor = 6 }] };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Steps[0].Board.Units.Where(u => u.Id != 3).All(u => u.Chain == 3 && u.Hp == 2000));
            Assert(BattleSequence.Open(b, [new(3, 0, Normal: true)]).Hits.Length == 2);
            Assert(turn.Hits.Length == 2 && turn.Hits.All(h => h.Dot && h.Value == (long)(decimal)(500 * (1 + 3 * b.Rules.ChainRate))));
        });
        check("我方双召唤按不同空格入场，独立自爆和退场，不占用阵亡格", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(FriendlySummon(5000, 2));
                guard.Add(FriendlySummon(5010, 1));
                guard.Add(Status(493, "Barrier", 0, 0.3, 4, 2));
            });
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1, Hp = 0 }] };
            var first = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            int one = b.Pets[0].Skill.Actor, two = b.Pets[1].Skill.Actor;
            Assert(first.Units.Single(u => u.Id == one).Cell == 2 && first.Units.Single(u => u.Id == two).Cell == 3);
            Assert(first.Buffs.Single().Effect.Id == 493);
            var attack = BattleSequence.Finish(b, first, [new(one, 0, true), new(two, 3, true), new(3, 2, Normal: true)]);
            Assert(attack.Steps[0].Board.Units.All(u => u.Id != one) && attack.Steps[0].Board.Units.Any(u => u.Id == two));
            Assert(attack.Final.Units.All(u => u.Id != one && u.Id != two));
            Assert(attack.Hits.Any(h => h.Actor == one) && attack.Hits.Any(h => h.Actor == two));
        });
        check("我方召唤物按自身斜角范围给队友叠加属性，留在场上", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(FriendlySummon(5030, 5));
            });
            var first = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            var pet = b.Pets.Single();
            Board At(int cell) => BattleSequence.Finish(b, first with { BlueSp = 5 },
                [new(pet.Skill.Actor, 0, true), new(3, cell, Normal: true)]).Final;
            var diagonal = At(4);
            Assert(diagonal.Units.Any(u => u.Id == pet.Skill.Actor));
            Assert(diagonal.Buffs.Single(m => m.Target == 3).Stacks == 1 && !At(1).Buffs.Any(m => m.Target == 3));
        });
        check("我方双召唤同名也按角色表号选择正确的技能与行动", () =>
        {
            var state = new TacticsState { Units = [new(5000, "召唤物", 0, 0, null, 0, true),
                new(5010, "召唤物", 1, 0, null, 0, true)] };
            TacticsMove[] moves = [new("召唤物", 0, "damage", null, true, 0, 5000),
                new("召唤物", 1, "skills", null, true, 0, 5010)];
            Assert(TacticsPlanner.Plan(state, moves).Target == "cell:1");
            state.Selected = 5010;
            Assert(TacticsPlanner.Plan(state, moves).Target == "skills:5010:");
        });
        check("我方在场召唤物续算保留原编号和 HP，不重复分配队员", () =>
        {
            var data = Load();
            var blue = data["board"]!["blue"]!;
            var owner = blue["units"]!.First!;
            var summon = FriendlySummon(5030, 5);
            owner["rules"]!["effects"] = new JArray(summon);
            owner["rules"]!["bursts"] = new JArray();
            owner["skill"]!["AttackRange"] = 0;
            var pet = (JObject)owner.DeepClone();
            pet["pet"] = true;
            pet["id"] = 30;
            pet["hp"] = 123;
            pet["cell"] = 6;
            foreach (string key in new[] { "character", "costume", "rules", "skill" })
                pet[key] = summon["summon"]![key]!.DeepClone();
            blue["units"] = new JArray(owner, pet);
            blue["order"] = new JArray((int)owner["id"]!, 30);
            int actor = (int)owner["id"]!, costume = (int)owner["costume"]!;
            var b = BattleScenario.Extract(new JObject(), data, data).Encounter(3,
                new Dictionary<(int, int), int> { [(actor, costume)] = 1 });
            Assert(b.Pets.Single().Skill.Actor == 30 && b.Allies.Single().Id == actor);
            Assert(BattleSequence.Initial(b).Units.Single(u => u.Id == 30).Hp == 123);
            var result = BattleSequence.Open(b, [new(30, 0, true), new(actor, 4, Normal: true)]);
            Assert(result.Final.Buffs.Any(m => m.Effect.Id == 50301001 && m.Target == actor));
            var red = data["board"]!["red"]!;
            var enemy = red["units"]!.First!;
            enemy["hp"] = 1;
            red["units"] = new JArray(enemy);
            red["order"] = new JArray((int)enemy["id"]!);
            owner["skillTurns"] = new JObject { [costume.ToString()] = 1 };
            var plan = FieldPlan.Solve(data, default, new(), 3);
            Assert(plan.Turns.Single().Moves.Single(m => m.Pet).Character == 5030);
            Assert(plan.Turns[0].Fighters.Single(u => u.Character == 5030) is { Ally: true, Hp: 123 });
            var another = (JObject)pet.DeepClone();
            another["id"] = 31;
            another["hp"] = 120;
            another["cell"] = 7;
            another["battleId"] = 401;
            blue["units"]![1]!["battleId"] = 400;
            ((JArray)blue["units"]!).Add(another);
            ((JArray)blue["order"]!).Add(31);
            var pair = FieldPlan.Solve(data, default, new(), 3).Turns.Single();
            Assert(pair.Moves.Where(m => m.Pet).Select(m => m.PetBattleId).OrderBy(i => i).SequenceEqual([400, 401]));
            Assert(pair.Fighters.Where(u => u.Character == 5030).Select(u => u.Hp).OrderBy(i => i).SequenceEqual([120L, 123L]));
        });
        check("我方光环重复引用同一子状态只加一次属性", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var aura = Status(494, "Aura", 0, 0, 8, 3);
                var child = Status(495, "StatBuff", 11, 2, 0, 1, magic: 1);
                child["BuffCountType"] = 3;
                aura["AddBuffId"] = 495;
                aura["aura"] = child;
                guard.Add(aura);
                guard.Add(child.DeepClone());
            }, prepare: data => data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3)["skill"]!["AttackRange"] = 4);
            var board = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            Assert(board.Buffs.Count(m => m.Effect.Id == 495) == 1);
            Assert(board.Units.Single(u => u.Id == 3).ElementDamage == b.Allies[0].ElementDamage + 2);
        });
        check("我方光环护盾保留剩余值和空盾，回合末按来源魔力恢复，到期一起移除", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var aura = Status(480, "Aura", 0, 0, 3, 3);
                var shield = Status(481, "EnergyGuard", 4, 5, 0, 1, 1, 2);
                shield["BuffCountType"] = 3;
                aura["aura"] = shield;
                aura["AddBuffId"] = 481;
                guard.Add(aura);
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["AttackRange"] = 4;
                unit["skill"]!["AttackRangeCount"] = 1;
            });
            b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }],
                Friendly = [b.Friendly[0], b.Friendly[0] with { Actor = 4, Self = [] }] };
            var first = BattleSequence.Open(b, [new(3, 0, true), new(4, 1, Normal: true)]).Final;
            Assert(first.Buffs.Count(m => m.MaxShield == 500) == 2);
            var active = first.Buffs.Select(m => m.Effect.Id == 481 ? m with { Shield = m.Target == 3 ? 0 : 50 } : m).ToArray();
            var restored = BattleSequence.Resume(b, active);
            var board = BattleSequence.Initial(restored);
            long Shield(Board state, int id) => state.Buffs.Single(m => m.Target == id && m.Effect.Id == 481).Shield;
            Assert(Shield(board, 3) == 0 && Shield(board, 4) == 50);
            var same = BattleSequence.Open(restored, [new(3, 0, Normal: true), new(4, 1, Normal: true)]);
            Assert(Shield(same.Steps[0].Board, 4) == 50 && Shield(same.Final, 4) == 250 && Shield(same.Final, 3) == 200);
            var outside = BattleSequence.Open(restored, [new(3, 0, Normal: true), new(4, 2, Normal: true)]).Final;
            Assert(!outside.Buffs.Any(m => m.Target == 4));
            var inside = BattleSequence.Finish(b, outside, [new(3, 0, Normal: true), new(4, 1, Normal: true)]);
            Assert(Shield(inside.Steps[0].Board, 4) == 500 && !inside.Final.Buffs.Any(m => m.Effect.Id is 480 or 481));
            try { BattleSequence.Resume(b, active.Where(m => m.Target != 4)); }
            catch (NotSupportedException) { return; }
            throw new Exception("缺失的光环盾不能按满盾续算");
        });
        check("我方重复召唤按冷却和空格入场，同号旧单位自爆不影响新单位", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(FriendlySummon(5000, 2));
            });
            b = b with { Friendly = [b.Friendly[0] with { Cooldown = 3, Cost = 0 }] };
            int old = b.Pet!.Skill.Actor;
            var first = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            Placement[] order = [new(3, 0, true), new(old, 1, true)];
            bool cooling = false;
            try { BattleSequence.Finish(b, first, order); }
            catch (NotSupportedException e) when (e.Message.Contains("冷却")) { cooling = true; }
            Assert(cooling);
            var next = BattleSequence.Advance(b, first, 5, order);
            int fresh = next.Final.Summons.Last().Skill.Actor;
            Assert(fresh > old && next.Steps[0].Board.Units.Any(u => u.Id == old));
            Assert(next.Final.Units.Single(u => u.Id == fresh).Cell == 2 && !next.Final.Units.Any(u => u.Id == old));
            Assert(next.Final.SkillTurns.Keys.All(k => k.Actor != fresh && k.Actor != old));
            var again = BattleSequence.Advance(b, next.Final, 9, [new(fresh, 1, true), new(3, 0, true)]);
            Assert(again.Final.Units.Any(u => u.Id > fresh && u.Cell == 1) && !again.Final.Units.Any(u => u.Id == fresh));
        });
        check("我方重复召唤同号按战斗编号选择技能与调序", () =>
        {
            var state = new TacticsState { Units = [new(5000, "召唤物", 0, 0, null, 0, true, BattleId: 7),
                new(5000, "召唤物", 1, 0, null, 0, true, BattleId: 8)] };
            TacticsMove[] moves = [new("召唤物", 0, "damage", null, true, 0, 5000, 7),
                new("召唤物", 1, "skills", null, true, 0, 5000, 8)];
            state.Selected = -7;
            Assert(TacticsPlanner.Plan(state, moves).Target == "cell:1");
            state.Selected = -8;
            Assert(TacticsPlanner.Plan(state, moves).Target == "skills:-8:");
            state.Sorting = true;
            Assert(TacticsPlanner.Plan(state, [moves[1], moves[0]]).Target == "slot:-8");
        });
        check("我方重复召唤后施法者阵亡，清理同源单位和技能记录", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(FriendlySummon(5030, 5));
            });
            var owner = b.Allies[0] with { Hp = 1, Defense = 0, MagicDefense = 0 };
            b = b with { Allies = [owner], Friendly = [b.Friendly[0] with { Cost = 0, Cooldown = 1 }] };
            int old = b.Pet!.Skill.Actor;
            var first = BattleSequence.Open(b, [new(3, 0, true)]).Final;
            var next = BattleSequence.Finish(b, first, [new(3, 0, true), new(old, 1, true)]).Final;
            Assert(next.Summons.Length == 2 && next.Units.Length == 4);
            var reply = BattleSequence.Advance(b, next, 4, null).Final;
            Assert(reply.Units.Single(u => u.Id == 3).Hp == 0 && reply.Units.Length == 2);
            Assert(!reply.SkillTurns.Keys.Any(k => k.Actor == old));
        });
        check("教材开局通过独立求解预览与布阵，切关后不提交旧方案", () =>
        {
            // 教材导出不含我方站位和行动顺序。按样本排列补齐准备界面的输入，不使用攻略。
            var input = Load("11.2");
            var data = (JObject)input["rules"]!;
            data["group"] = input["group"];
            data["stage"] = input["stage"];
            data["board"] = new JObject { ["blue"] = input["blue"], ["red"] = input["red"] };
            foreach (string side in new[] { "blue", "red" })
            {
                var team = data["board"]![side]!;
                team["order"] = new JArray(team["units"]!.Select(u => (int)u["id"]!));
                if (side == "blue")
                    for (int i = 0; i < team["units"]!.Count(); i++) team["units"]![i]!["cell"] = i;
            }
            var state = ReadyField(data);
            state.Sp = (int)data["board"]!["blue"]!["sp"]!;
            state.RedSp = (int)data["board"]!["red"]!["sp"]!;
            state.Group = (int)data["group"]!;
            state.Stage = (int)data["stage"]!;
            var frame = new GameFrame { Tactics = state, Battle = new() { Playing = true } };
            using var work = new BackgroundWork<FieldPlan>();
            var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new());
            var settings = new ExecutionSettings { StableFrames = 1 };
            Assert(routine.CheckStart(frame) == null);
            var session = routine.CreateSession(frame, settings);
            Assert(SpinWait.SpinUntil(() =>
            {
                Assert(session.Advance(1, frame) == null);
                return session.Finished;
            }, TimeSpan.FromSeconds(5)));
            Assert(session.Status.Phase == "completed" && routine.Current(state));
            var turns = routine.Plan!.Turns;
            Assert(turns.Length == 2 && turns[0].Moves.Length == 2 && turns[1].Moves.Any(m => m.Burst > 0));
            state.Units = turns[0].Moves.Select(m => new TacticsUnit(m.Character, m.Character.ToString(), m.Cell,
                m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray();
            routine.Mode = SolverMode.Arrange;
            session = routine.CreateSession(frame, settings);
            Assert(session.Advance(2, frame) == null && session.Status.Phase == "completed");
            frame.Ui["tactics.start"] = new UiTarget { Clickable = true };
            routine.Mode = SolverMode.Execute;
            session = routine.CreateSession(frame, settings);
            state.Stage++;
            Assert(!routine.Current(state) && session.Advance(3, frame) == null && session.Status.Phase == "faulted");
            state.Stage--;
            state.Group++;
            Assert(!routine.Current(state) && routine.CheckStart(frame) == null);
            state.Stage = 0;
            Assert(routine.CheckStart(frame) == BattleSolverRoutine.PreparationHint);
            state.Board = true;
            state.Stage = 2;
            Assert(routine.CheckStart(frame) == BattleSolverRoutine.PreparationHint);
        });
        check("教材独立求解不依赖攻略，搜索期间切换期数则丢弃结果", () =>
        {
            var data = Load();
            var state = ReadyField(data);
            state.Group = 9999;
            state.Stage = 1;
            var frame = new GameFrame { Tactics = state };
            using var work = new BackgroundWork<FieldPlan>();
            var routine = new BattleSolverRoutine(work, i => i.ToString(), i => i.ToString(), i => i, new());
            Assert(state.Guide == null && routine.CheckStart(frame) == null);
            var session = routine.CreateSession(frame, new());
            state.Group++;
            Assert(session.Advance(1, frame) == null && session.Status.Phase == "faulted" && routine.Plan == null);
        });
        check("我方计数伤害区分普通增减益条目、组内层数及当前护盾", () =>
        {
            Turn Cast(int sub, double magic)
            {
                var b = Duel((guard, _) =>
                {
                    guard.Clear();
                    var stat = Status(401, "StatBuff", 5, 0.01, 4, 2);
                    stat["OverLapCount"] = 3;
                    stat["OverLapMax"] = 5;
                    guard.Add(stat);
                    guard.Add(Status(402, "EnergyGuard", 1, 0.2, 4, 2));
                    var field = Status(403, "StatBuff", 5, 0.01, 4, 2);
                    field["BuffMakerType"] = 5;
                    guard.Add(field);
                    var mark = Status(404, "StatBuff", 3, -0.1, 4, 0);
                    mark["OverLapCount"] = 2;
                    mark["OverLapMax"] = 5;
                    mark["BuffType"] = 1;
                    guard.Add(mark);
                    guard.Add(Status(405, "DotDamage", 4, 1, 0, 0, sub, magic));
                });
                return BattleSequence.Open(b, [new(3, 0, true)]);
            }
            Assert(Cast(30, 0.2).Hits[0].Value == 140);
            Assert(Cast(70, 0.2).Hits[0].Value == 120);
            Assert(Cast(51, 0.1).Hits[0].Value == 140);
            Assert(Cast(80, 100).Hits[0].Value == 200);
            Assert(Cast(90, 100).Hits[0].Value == 400);
        });
        check("我方条件直伤按目标状态组层数替换，后置驱散后下一段恢复原倍率", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var mark = Status(406, "StatBuff", 3, -0.1, 4, 0);
                mark["OverLapCount"] = 3;
                mark["OverLapMax"] = 5;
                guard.Add(mark);
                var hit = Status(407, "DotDamage", 4, 1, 0, 0);
                hit["ConditionAddBuffId"] = 408;
                hit["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = new[] { 100 }, ChainMultiple = 0 });
                hit["alternate"] = Status(408, "DotDamage", 4, 1, 0, 0, 80, 100);
                guard.Add(hit);
                guard.Add(Status(409, "BuffGroupCancel", 0, 100, 0, 0));
            });
            b = b with { Friendly = [b.Friendly[0] with { Repeats = 2 }], Rules = b.Rules with { ChainRate = 0 } };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits[0] is { Effect: 408, Value: 300 } && turn.Hits[1] is { Effect: 407, Value: 100 });
        });
        check("我方连锁条件替换沿用本段目标，前置条件驱散只清主目标", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(410, "StatBuff", 3, -0.1, 4, 0));
                var cancel = Status(411, "BuffParent", 0, 0, 0, 0, 5);
                cancel["ConditionAddBuffId"] = 412;
                cancel["condition"] = JObject.FromObject(new { LogicalType = 0, MainTarget = 1 });
                cancel["alternate"] = Status(412, "BuffGroupCancel", 0, 100, 0, 0);
                guard.Add(cancel);
                var hit = Status(413, "DotDamage", 4, 1, 0, 0);
                hit["ConditionAddBuffId"] = 414;
                hit["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    ChainMore = 2, ChainMultiple = 0 });
                hit["alternate"] = Status(414, "DotDamage", 4, 2, 0, 2);
                guard.Add(hit);
            });
            b = b with
            {
                Friendly = [b.Friendly[0] with { Repeats = 2, Range = 2, Radius = 1 }],
                Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 1 }]
            };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits.Count(h => h.Effect == 414 && h.Target != 3) == 2);
            Assert(turn.Final.Buffs.Single(m => m.Effect.Id == 410).Target == 6);
        });
        check("我方受击存活逐段回血并仅缩短当前服装冷却", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                foreach (var child in new[] { Status(415, "Heal", 1, 0.1, 0, 2),
                    Status(416, "CoolTimeChange", 0, -2, 0, 2, 10) })
                {
                    var parent = Status((int)child["Id"]! + 2, "WoundedAddBuff", 0, 0, 4, 2, magic: 1);
                    parent["AddBuffId"] = child["Id"]!;
                    parent["wounded"] = child;
                    guard.Add(parent);
                }
            });
            b = b with { InitialSkillTurns = new Dictionary<(int, int), int> { [(3, 555)] = -1 } };
            var turn = Respond(b);
            Assert(turn.Hits.Length == 4 && turn.Final.Units.Single(u => u.Id == 3).Hp == 2000);
            Assert(turn.Final.SkillTurns[(3, b.Friendly[0].Costume)] == -7 && turn.Final.SkillTurns[(3, 555)] == -1);
            var dead = Respond(b with { Allies = [b.Allies[0] with { Hp = 1 }] });
            Assert(dead.Final.Units.Single(u => u.Id == 3).Hp == 0 && dead.Final.SkillTurns[(3, b.Friendly[0].Costume)] == 1);
        });
        check("我方叠层爆发分别强化组计数直伤和持续伤害，目标标记从第二段生效", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(425, "DotDamage", 4, 0.2, 0, 0, 90, 201316));
                var boost = Status(426, "EnhancedDamage", 0, 0.05, 6, 2, 16);
                boost["groups"] = new JArray(201316);
                boost["OverLapCount"] = 3;
                boost["OverLapMax"] = 20;
                guard.Add(boost);
                var dot = Status(427, "DotDamage", 4, 1, 4, 0);
                dot["groups"] = new JArray(1004);
                guard.Add(dot);
                guard.Add(Status(428, "EnhancedDamage", 0, 0.5, 2, 2, 6, 1004));
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["RepeatCount"] = 2;
                unit["rules"]!["bursts"] = new JArray(JObject.FromObject(new
                {
                    Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                    SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                    ValueType = new[] { 13 }, BuffOrder = new[] { 1 }, ModifyValue = new[] { 2 },
                    BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
                }));
            });
            b = b with { Rules = b.Rules with { ChainRate = 0 } };
            long[] Values(int burst) => BattleSequence.Open(b, [new(3, 0, true, burst)]).Hits.Select(h => h.Value).ToArray();
            Assert(Values(0).SequenceEqual([60L, 90L, 165L]));
            Assert(Values(1).SequenceEqual([100L, 150L, 175L]));
        });
        check("我方减益延长区分自己与队友施加的状态，不延长受击次数", () =>
        {
            Turn Cast(int sub)
            {
                var b = Duel((guard, _) =>
                {
                    guard.Clear();
                    guard.Add(Status(429, "DotDamage", 4, 1, 0, 0));
                    foreach (int id in new[] { 430, 431, 432 })
                    {
                        var mark = Status(id, "Vulnerable", 0, 0.1, 4, 0);
                        mark["BuffType"] = 1;
                        if (id == 432) mark["BuffCountType"] = 1;
                        guard.Add(mark);
                    }
                    guard.Add(Status(433, "BuffTurnChange", 0, 2, 0, 0, sub));
                });
                var s = b.Friendly[0];
                var ally = s with { Actor = 4, Cost = 0, Hostile = [s.Hostile[1]] };
                b = b with { Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1 }],
                    Friendly = [s with { Hostile = [s.Hostile[0], s.Hostile[2], s.Hostile[3]] }, ally] };
                return BattleSequence.Open(b, [new(4, 1, true), new(3, 0, true)]);
            }
            int[] Durations(int sub) => Cast(sub).Final.Buffs.OrderBy(m => m.Effect.Id).Select(m => m.Effect.Duration).ToArray();
            Assert(Durations(2).SequenceEqual([6, 4, 4]));
            Assert(Durations(3).SequenceEqual([6, 6, 4]));
        });
        check("我方增益数量条件只数普通状态，延长回合不重置已过时间", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(419, "StatBuff", 5, 0.1, 2, 2));
                guard.Add(Status(420, "StatBuff", 6, 0.1, 2, 2));
                var counted = Status(421, "BuffParent", 0, 0, 0, 2, 5);
                counted["ConditionAddBuffId"] = 422;
                counted["condition"] = JObject.FromObject(new { LogicalType = 0, BuffMore = 2 });
                counted["alternate"] = Status(422, "StatBuff", 8, 0.5, 2, 2);
                guard.Add(counted);
                guard.Add(Status(423, "BuffTurnChange", 0, 2, 0, 2, 1));
                guard.Add(Status(424, "DotDamage", 4, 1, 0, 0));
            });
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Final.Buffs.Length == 3 && turn.Final.Buffs.All(m => m is { Elapsed: 1, Effect.Duration: 4 }));
            var restored = BattleSequence.Initial(BattleSequence.Resume(b, turn.Final.Buffs));
            Assert(restored.Units.Single(u => u.Id == 3).CritDamage == 0.5 && restored.Buffs.All(m => m.Effect.Duration == 4));
        });
        check("受击增伤跨回合保留施放时的附加倍率，逐击叠层且受上限约束", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var parent = Status(327, "WoundedAddBuff", 0, 0, 4, 2, magic: 2);
                parent["AddBuffId"] = 328;
                var extra = Status(328, "EnhancedDamage", 0, 0.2, 6, 1);
                extra["OverLapCount"] = 1;
                extra["OverLapMax"] = 2;
                parent["wounded"] = extra;
                guard.Add(parent);
            }, prepare: data =>
            {
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["rules"]!["bursts"] = new JArray(JObject.FromObject(new
                {
                    Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                    SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                    ValueType = new[] { 12, 20 }, BuffOrder = new[] { 0, 0 }, ModifyValue = new[] { 2, 0.15 },
                    BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
                }));
            });
            Turn Reply(int level) => BattleSequence.EnemyTurn(b, BattleSequence.Open(b, [new(3, 0, true, level)]).Final);
            Buff Extra(int level) => Reply(level).Final.Buffs.Single(m => m.Effect.Id == 328);
            Assert(Reply(0).Final.Buffs.Single(m => m.Effect.Id == 327).Effect.Duration == 4);
            Assert(Reply(1).Final.Buffs.Single(m => m.Effect.Id == 327).Effect.Duration == 6);
            var basic = Extra(0);
            var boosted = Extra(1);
            if (basic.Stacks != 2 || boosted.Stacks != 2 || Math.Abs(basic.Effect.Rate - 0.2) > 1e-6 ||
                Math.Abs(boosted.Effect.Rate - 0.35) > 1e-6)
                throw new Exception($"受击增伤倍率或层数不符 {basic} / {boosted}");
            var resumed = BattleSequence.Resume(b, [Extra(0)]);
            Assert(BattleSequence.Initial(resumed).Buffs.Single().Effect.Rate == 0.2);
        });
        check("我方自爆后保留阵亡格，双方同时全灭不算胜利", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(329, "SelfDestruction", 4, 5, 0, 0));
            });
            b = b with { Enemies = [b.Enemies[0] with { Hp = 100 }] };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(!turn.Won && turn.Final.Units.Single(u => u.Id == 3) is { Hp: 0, Cell: 0 });
            Assert(turn.Final.Units.Single(u => u.Id == 5).Hp == 0);
        });
        check("我方血之祝福在三段攻击前扣一次当前生命并强化物攻", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(100101001, "DotDamage", 3, 1.55, 0, 0));
                guard.Add(Status(100101002, "BloodBlessing", 3, 0.5, 2, 2, magic: 0.05));
            });
            b = b with
            {
                Friendly = [b.Friendly[0] with { Repeats = 3, Magic = false }],
                Allies = [b.Allies[0] with { Hp = 274, Physical = 100, BasePhysical = 100 }],
                Enemies = [b.Enemies[0] with { Defense = 0 }]
            };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits.Length == 3 && turn.Hits[0].Value == 232);
            Assert(turn.Final.Units.Single(u => u.Id == 3) is { Hp: 261, Physical: 150 });
            var resumed = BattleSequence.Resume(b, turn.Final.Buffs);
            Assert(BattleSequence.Initial(resumed).Units.Single(u => u.Id == 3) is { Hp: 274, Physical: 150 });
        });
        check("我方条件伤害按主副目标分别选倍率并计入命中人数", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var hit = Status(320, "DotDamage", 4, 0.6, 0, 0, 10, -0.05);
                hit["ConditionAddBuffId"] = 321;
                hit["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = Array.Empty<int>(),
                    MainTarget = 1, ChainMultiple = 0 });
                hit["alternate"] = Status(321, "DotDamage", 4, 0.8, 0, 0, 10, -0.05);
                guard.Add(hit);
            });
            b = b with
            {
                Friendly = [b.Friendly[0] with { Range = 2, Radius = 1, Repeats = 1 }],
                Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 1 }]
            };
            var turn = BattleSequence.Open(b, [new(3, 0, true)]);
            Assert(turn.Hits.Single(h => h.Target == 5) is { Effect: 321, Value: 70 });
            Assert(turn.Hits.Single(h => h.Target == 6) is { Effect: 320, Value: 50 });
        });
        check("我方爆发前置易伤并扩大范围，次档倍率仍作用于原技能", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                guard.Add(Status(322, "DotDamage", 4, 1, 0, 0));
            }, prepare: data =>
            {
                JObject Level(int level) => JObject.FromObject(new
                {
                    Id = level, ModifyAttackRange = level == 1 ? 2 : 0, ModifyAttackRangeCount = level == 1 ? 1 : 0,
                    ModifyAttackType = 0, SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                    ValueType = new[] { 10 }, BuffOrder = new[] { 0 }, ModifyValue = new[] { level == 1 ? 0 : 0.5 },
                    BuffPriority = new[] { level == 1 ? 1 : 0 },
                    effects = new[] { level == 1 ? Status(323, "Vulnerable", 0, 0.2, 4, 0) : Status(324, "StatBuff", 4, 0.5, 4, 2) }
                });
                var unit = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
                unit["skill"]!["RepeatCount"] = 1;
                unit["rules"]!["bursts"] = new JArray(Level(1), Level(2));
            });
            b = b with { Allies = [b.Allies[0] with { BaseMagic = 100 }],
                Enemies = [b.Enemies[0], b.Enemies[0] with { Id = 6, Cell = 1 }] };
            var first = BattleSequence.Open(b, [new(3, 0, true, 1)]);
            var second = BattleSequence.Open(b, [new(3, 0, true, 2)]);
            Assert(first.Hits.Length == 2 && first.Hits.All(h => h.Value == 120));
            Assert(second.Hits.Length == 2 && second.Hits.All(h => h.Value == 270));
        });
        check("敌方血之祝福在攻击前按当前生命扣血，恢复盘面不重复扣血", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy[0]["StatType"] = 3;
                enemy.Add(Status(317, "BloodBlessing", 3, 0.5, 4, 2, magic: 0.05));
            });
            b = b with { Enemies = [b.Enemies[0] with { Hp = 999, Physical = 100, BasePhysical = 100 }] };
            var turn = CastEnemy(b);
            Assert(turn.Hits[0].Value == 150 && turn.Final.Units.Single(u => u.Id == 5) is { Hp: 950, Physical: 150 });
            var resumed = BattleSequence.Resume(b, turn.Final.Buffs);
            Assert(BattleSequence.Initial(resumed).Units.Single(u => u.Id == 5) is { Hp: 999, Physical: 150 });
        });
        check("条件冷却作用于自身所有已使用服装，条件复活和连锁替换按状态组生效", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(318, "StatBuff", 3, 0.1, 4, 2));
                foreach (var child in new[] { Status(319, "CoolTimeChange", 0, -3, 0, 2, 11),
                    Status(320, "Revival", 0, 1, 4, 2), Status(321, "EnhancedDamage", 0, 1, 4, 2) })
                {
                    int id = (int)child["Id"]!;
                    var marker = id == 321 ? Status(331, "ChainBuff", 0, 1, 4, 2, 1) :
                        Status(id + 10, "BuffParent", 0, 0, 0, 2, 5);
                    marker["ConditionAddBuffId"] = id;
                    marker["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = new[] { 100 } });
                    marker["alternate"] = child;
                    enemy.Add(marker);
                }
            });
            var turn = CastEnemy(b with { InitialSkillTurns = new Dictionary<(int, int), int> { [(5, 999)] = 1 } });
            Assert(turn.Final.SkillTurns[(5, 999)] == -2 && turn.Final.SkillTurns[(5, b.Opposing[0].Costume)] == -1);
            Assert(turn.Final.Buffs.Select(x => x.Effect.Id).Order().SequenceEqual([318, 320, 321]));
        });
        check("免疫按攻击类型判定，不死要求指定状态达到层数", () =>
        {
            var b = Duel((_, enemy) =>
            {
                enemy.Add(Status(322, "BuffParent", 0, 0, 4, 2, 7));
                var mark = Status(323, "Vulnerable", 0, 0.1, 6, 2);
                mark["OverLapCount"] = 1;
                mark["OverLapMax"] = 4;
                enemy.Add(mark);
                var marker = Status(324, "BuffParent", 0, 0, 0, 2, 5);
                marker["ConditionAddBuffId"] = 325;
                marker["condition"] = JObject.FromObject(new { LogicalType = 0, BuffId = 323, BuffOverLapCount = 3 });
                marker["alternate"] = Status(325, "BuffParent", 0, 0, 4, 2, 10);
                enemy.Add(marker);
            });
            Turn Attack(int stacks, bool magic)
            {
                var mark = b.Opposing[0].Self.Single(m => m.Effect.Id == 323);
                var battle = BattleSequence.Resume(b, [new Buff(mark.Effect, 5, 5, 0, stacks)]);
                var board = CastEnemy(battle).Final;
                var basic = b.Friendly[0].Basic! with { Magic = magic, Damage = new Effect(326, 4, 50), Repeats = 1 };
                return BattleSequence.Finish(battle with { Friendly = [b.Friendly[0] with { Basic = basic }] }, board,
                    [new(3, 0, Normal: true)]);
            }
            var magicHit = Attack(1, true);
            Assert(Attack(1, false).Hits.Single().Value == 0 && magicHit.Won && magicHit.Hits.Single().Value == 6000);
            Assert(Attack(2, true).Final.Units.Single(u => u.Id == 5).Hp == 1);
        });
        check("范围减伤光环随击退重算，驱散或击杀施法者移除减伤，全队治疗不受光环范围限制", () =>
        {
            var b = Duel((_, enemy) =>
            {
                var aura = Status(332, "Aura", 0, 0, 4, 3);
                var barrier = Status(333, "Barrier", 0, 0.5, 0, 1);
                barrier["BuffCountType"] = 3;
                aura["AddBuffId"] = 333;
                aura["aura"] = barrier;
                enemy[0] = aura;
                enemy.Add(Status(334, "Heal", 4, 1, 4, 1));
            }, 21);
            var owner = b.Enemies[0] with { Hp = 1500 };
            var s = b.Opposing[0] with { Range = 21, Radius = 1 };
            b = b with { Enemies = [owner, owner with { Id = 6, Cell = 1 }, owner with { Id = 7, Cell = 9 }], Opposing = [s] };
            var board = CastEnemy(b).Final;
            int[] Protected(Board state) => state.Buffs.Where(x => x.Effect.Id == 333).Select(x => x.Target).Order().ToArray();
            Assert(Protected(board).SequenceEqual([5, 6]) && board.Units.Single(u => u.Id == 7).Hp == 1600);
            Assert(Protected(BattleSequence.Initial(BattleSequence.Resume(b, board.Buffs))).SequenceEqual([5, 6]));
            Turn Attack(double rate, bool dispel = false)
            {
                var cancel = new Modifier(new Effect(335, 0, 100), ModifierKind.Dispel, 0, [], 0, 0, 0, null);
                var basic = b.Friendly[0].Basic! with { Magic = true, Skip = false, Range = 0, Repeats = 1,
                    Damage = new Effect(336, 4, rate), Knockback = dispel ? null : new Displacement(4, 1, 0),
                    Hostile = dispel ? [cancel] : [] };
                return BattleSequence.Finish(b with { Friendly = [b.Friendly[0] with { Basic = basic }] }, board,
                    [new(3, 0, Normal: true)]);
            }
            var push = Attack(1);
            Assert(push.Hits.Single().Value == 50 && Protected(push.Final).SequenceEqual([5]));
            Assert(Protected(Attack(1, true).Final).Length == 0 && Protected(Attack(50).Final).Length == 0);
        });
        check("按攻击者属性反击不递归、不增加连锁，击杀攻击者后停止下一段", () =>
        {
            var battle = Duel((guard, _) =>
            {
                guard.Clear();
                var counter = Status(41, "WoundedAddBuff", 4, 2, 4, 2);
                counter["OwnerType"] = 1;
                guard.Add(counter);
            });
            battle = battle with { Enemies = [battle.Enemies[0] with { Hp = 350 }] };
            var reply = Respond(battle);
            Assert(reply.Won && reply.Hits.Select(h => h.Value).SequenceEqual([100L, 200L, 110L, 200L]));
            Assert(reply.Hits.Count(h => h.Counter && h.Effect == 41 && h.Actor == 3 && h.Target == 5) == 2);
            Assert(reply.Final.Units.Single(u => u.Id == 5).Chain == 0);
        });
        check("受击叠加属性受上限约束，目标减攻独立计时", () =>
        {
            var battle = Duel((guard, enemy) =>
            {
                var extra = Status(51, "StatBuff", 4, 0.25, 4, 2);
                extra["OverLapCount"] = 1;
                extra["OverLapMax"] = 2;
                guard[0]!["AddBuffId"] = 51;
                guard[0]!["wounded"] = extra;
                enemy.Add(Status(52, "StatBuff", 4, -0.25, 2, 0));
            });
            var reply = Respond(battle);
            Assert(reply.Final.Buffs.Single(b => b.Effect.Id == 51).Stacks == 2);
            Assert(reply.Final.Units.Single(u => u.Id == 3).Magic == 125);
            var next = BattleSequence.Finish(battle, reply.Final, [new(3, 0, Normal: true)]);
            Assert(next.Final.Units.Single(u => u.Id == 3).Magic == 150);
        });
        check("战斗求解响应取消，时限越界不保存", () =>
        {
            foreach (int seconds in new[] { 0, 301 })
            {
                try { new AppSettings { Solver = new() { Seconds = seconds } }.Validate(); }
                catch (InvalidDataException) { continue; }
                throw new Exception("无效时限未拒绝");
            }
            try { FieldPlan.Solve(Load(), new CancellationToken(true), new(), 1); }
            catch (OperationCanceledException) { return; }
            throw new Exception("取消未生效");
        });
    }

    private static JObject Status(int id, string kind, int stat, double rate, int duration, int apply,
        int sub = 0, double magic = 0) => JObject.FromObject(new
    {
        Id = id, ClassType = kind, StatType = stat, BuffValue = rate, MagicValue = magic, BuffTurn = duration,
        BuffApplyType = apply, SubType = sub, OwnerType = 0, AddBuffId = 0, ConditionAddBuffId = 0, BuffType = 0,
        BuffMakerType = 0, BuffCountType = 0, OverLapCount = 0, OverLapMax = 0, OverLapRedeucePerTurn = 0,
        groups = new[] { 100 }
    });

    private static JObject FriendlySummon(int character, int range)
    {
        var summon = Status(character + 100, "Summon", 0, character, 0, 2, magic: 1);
        var action = range == 5 ? Status(50301001, "StatBuff", 9, 0.25, 4, 3)
            : Status(character + 200, "SelfDestruction", 4, 3, 0, 0);
        if (range == 5)
        {
            action["OverLapCount"] = 1;
            action["OverLapMax"] = 4;
            action["OwnerType"] = 1;
        }
        summon["summon"] = JObject.FromObject(new
        {
            character, costume = character * 10 + 1,
            skill = new { AttackRange = range, AttackRangeCount = 1, RepeatCount = 1, TargetType = 0,
                MainTargetType = 0, SpReqCount = range == 5 ? 1 : 0, Cooldown = range == 5 ? 1 : 0 },
            rules = new { element = 0, targetType = 0, range = 0, rangeCount = 1, attackType = 1, spGain = 1,
                knockback = Status(2101, "KnockBack", 4, 0.3, 1, 0, 4), effects = new[] { action } }
        });
        return summon;
    }

    private static Encounter EnemySummoner(bool selfDestruct = false, bool missingStats = false, bool missingRates = false)
    {
        var summon = Status(248, "Summon", 0, 300, 0, 2, magic: 2);
        summon["OwnerType"] = 1;
        summon["summon"] = JObject.FromObject(new
        {
            character = 300, costume = 3000,
            stats = new { HealthValue = 400, PhysicalPowerValue = 25, MagicPowerValue = 50, PhysicalDefenseValue = 0,
                MagicDefenseValue = 0, CriticalChanceValue = 0, CriticalDamageRateValue = 0, ElementPowerValue = 0, ElementDefenseValue = 0 },
            skill = new { SpReqCount = 1, Cooldown = 3, SkillUseRate = 1, TargetType = 0, MainTargetType = 0,
                AttackRange = 0, AttackRangeCount = 1, RepeatCount = 1 },
            rules = new { element = 0, attackType = 1, targetType = 0, range = 0, rangeCount = 1, spGain = 1,
                effects = new[] { Status(249, selfDestruct ? "SelfDestruction" : "DotDamage", 4, 1, 0, 0) } }
        });
        if (missingStats) summon["summon"]!["stats"]!.Parent!.Remove();
        return Duel((_, enemy) => enemy[0] = summon, 0, missingRates ? null : data =>
        {
            data["damageRate"] = 3;
            data["healthRate"] = 1.5;
        });
    }

    private static Encounter Duel(Action<JArray, JArray> configure, int? enemyRange = null, Action<JObject>? prepare = null)
    {
        var data = Load("Support");
        JArray Effects(string side, int id) => (JArray)data["board"]![side]!["units"]!
            .Single(u => (int)u["id"]! == id)["rules"]!["effects"]!;
        var guard = Effects("blue", 3);
        foreach (var m in guard) { m["BuffType"] = 0; m["BuffMakerType"] = 0; }
        var enemy = Effects("red", 5);
        enemy.RemoveAt(1);
        if (enemyRange is int range)
            data["board"]!["red"]!["units"]!.Single(u => (int)u["id"]! == 5)["skill"]!["AttackRange"] = range;
        prepare?.Invoke(data);
        configure(guard, enemy);
        var b = BattleScenario.Extract(new JObject(), data, data).Encounter();
        Fighter Unit(Fighter u) => u with { Hp = 2000, MaxHp = 2000, Cell = 0, Element = 0,
            Magic = 100, MagicDefense = 0, CritChance = 0, CritDamage = 0 };
        return b with
        {
            BlueSp = 5, Allies = [Unit(b.Allies.Single(u => u.Id == 3))], Enemies = [Unit(b.Enemies.Single(u => u.Id == 5))],
            Friendly = [b.Friendly.Single(s => s.Actor == 3)],
            Opposing = [b.Opposing.Single(s => s.Actor == 5) with { Range = 0, Repeats = 4 }]
        };
    }

    private static Turn CastEnemy(Encounter battle) =>
        BattleSequence.EnemyTurn(battle, BattleSequence.Initial(battle) with
        {
            BlueSp = 5, RedSp = 5, RedActions = battle.Opposing.ToDictionary(s => s.Actor, s => s.Costume)
        });

    private static Turn Respond(Encounter battle) =>
        BattleSequence.EnemyTurn(battle, BattleSequence.Open(battle, [new(3, 0, true)]).Final);

    // 第四章实测第三回合。复用首回合静态配置，按当次准备快照重新分配我方局部编号。
    private static JObject DispelTurnThree()
    {
        var data = Load("Dispel");
        var blue = data["board"]!["blue"]!;
        var red = data["board"]!["red"]!;
        blue["sp"] = 11;
        red["sp"] = 3;
        blue["order"] = new JArray(2, 1, 4, 3);
        red["order"] = new JArray(11, 12, 7, 5, 6, 9, 8, 10);
        var units = blue["units"]!.ToArray();
        blue["units"] = new JArray(units[0], units[3], units[1], units[2]);
        int[] hp = [769, 353, 259, 303, 0, 0, 0, 0, 0, 0, 299, 282];
        int id = 0;
        foreach (var u in blue["units"]!.Concat(red["units"]!))
        {
            u["id"] = ++id;
            u["hp"] = u["stats"]!["CST_HEALTH"] = hp[id - 1];
            if (id <= 4) u["cell"] = id - 1;
            else u["action"] = id == 12 ? 704800 : 0;
            if (id is 2 or 3 or 11) u["skillTurns"]![(string)u["costume"]!] = id == 11 ? 2 : 1;
        }
        return data;
    }

    private static Encounter Support()
    {
        var data = Load("Support");
        return BattleScenario.Extract(new JObject(), data, data).Encounter();
    }

    private sealed class Roll(int percent) : Random
    {
        public override int Next(int maxValue) => percent * maxValue / 100;
        public override double NextDouble() => percent / 100d;
    }

    private static JObject Load(string name = "Field")
    {
        using var file = typeof(FieldTests).Assembly.GetManifestResourceStream($"Battle.{name}.json");
        using var reader = new StreamReader(file!);
        return JObject.Parse(reader.ReadToEnd());
    }

    private static void Assert(bool ok)
    {
        if (!ok) throw new Exception("战斗求解不符");
    }
}
