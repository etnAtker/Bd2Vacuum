using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void SearchTests(Action<string, Action> check)
    {
        check("搜索识别备用服装的条件即死、嵌套闪避和当前暴击强化", () =>
        {
            var battle = Duel((_, _) => { });
            var enemy = battle.Opposing.Single();
            var dodge = new Modifier(new Effect(475, 0, 0.5), ModifierKind.Dodge, 0, [], 0, 0, 0, null);
            var mark = dodge with { Kind = ModifierKind.Marker, OnHit = dodge };
            var alt = enemy with { Condition = new ConditionalDeath(new(), false, true), Self = [mark] };
            var crit = dodge with { Kind = ModifierKind.Stat, Effect = new(476, 7, 0.1) };
            battle = battle with
            {
                Opposing = [enemy with { Alternatives = [alt] }],
                Prepared = BattleSequence.Initial(battle) with { Buffs = [new Buff(crit.Effect, 3, 3, 0) { Definition = crit }] }
            };
            Assert(SearchProfile.Read(battle) is { Lethal: true, Dodge: true, EnemyRandom: true, PlayerRandom: true });
            Assert(!SearchProfile.Read(battle with { AllowPlayerCritical = false }).PlayerRandom);
        });
        check("复合属性光环的暴击增益参与搜索，关闭我方暴击后忽略", () =>
        {
            var b = Duel((_, _) => { });
            var stat = new Modifier(new Effect(477, 11, 0.2), ModifierKind.Stat, 0, [], 0, 0, 0, null) { MagicRate = 0.3 };
            var aura = stat with { Kind = ModifierKind.Aura, Aura = new SkillAura(4, 1, stat) };
            b = b with { Friendly = [b.Friendly.Single() with { Self = [aura] }] };
            Assert(SearchProfile.CriticalChange(stat) == 0.3 && SearchProfile.Read(b).PlayerRandom);
            Assert(!SearchProfile.Read(b with { AllowPlayerCritical = false }).PlayerRandom);
        });
        check("复测遇到禁用格时淘汰该路线", () =>
        {
            var b = Duel((_, _) => { });
            b = b with { Rules = b.Rules with { DeathCells = [new DeathCell(1, 2)] } };
            var plan = new Solution([[new Placement(3, 1, Normal: true)]], 1, 0);
            Assert(FormationTrials.Validate(b, plan, 2) == 0);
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
            var prep = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1);
            var encounter = prep.Build(settings.Burst) with { AllowDeaths = settings.AllowCasualties };
            var board = BattleSequence.Initial(encounter);
            var random = new Random(plan.CriticalSeed!.Value);
            for (int i = 0; i < plan.Turns.Length; i++)
            {
                var current = plan.Turns[i];
                var snapshot = i == 0 ? data : ReadySnapshot(data, board);
                frame.Sequence++;
                frame.Tactics = new TacticsState
                {
                    FieldId = 5, Ready = true, Turn = i * 2 + 1, Sp = current.Sp, RedSp = current.RedSp,
                    Fighters = current.Fighters, Capture = () => snapshot,
                    Units = current.Moves.Select(m => new TacticsUnit(m.Character, m.Character.ToString(), m.Cell,
                        m.Costume, m.Costume > 0 ? m.Costume.ToString() : null, m.Burst, m.Pet)).ToArray()
                };
                Assert(session.Advance(i + 2, frame)?.Target == "tactics.start");
                session.ActionCompleted(frame.Sequence, false);
                if (i + 1 == plan.Turns.Length) break;
                var order = current.Moves.Select(m => new Placement(
                    prep.Roster.Single(p => (int)p.Value["character"]! == m.Character).Key,
                    m.Cell, m.Costume > 0, m.Burst, m.Costume == 0)).ToArray();
                var attack = BattleSequence.Advance(encounter, board, 2 * i + 1, order, random);
                board = BattleSequence.Advance(encounter, attack.Final, 2 * i + 2, null, random).Final;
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
            var blue = data["board"]!["blue"]!;
            blue["order"] = new JArray(blue["order"]!.Values<int>().Reverse());
            var expected = blue["order"]!.Values<int>().Select(id =>
            {
                var u = blue["units"]!.Single(u => (int)u["id"]! == id);
                return ((int)u["character"]!, (int)u["cell"]!);
            }).ToArray();
            var plan = FieldPlan.Solve(data, default, new(), 1);
            Assert(!plan.Critical && plan.Turns.Length == 1);
            Assert(plan.Turns[0].Moves.Select(m => (m.Character, m.Cell)).SequenceEqual(expected));
            var fixedOrder = FieldPlan.Solve(data, default, new() { Reorder = false }, 1);
            Assert(fixedOrder.Turns[0].Moves.Select(m => (m.Character, m.Cell)).SequenceEqual(expected));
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
            var ready = BattleSequence.Prepare(battle, fourth.Final, 5);
            var resumed = BattleSequence.Resume(battle with { FirstTurn = 5 }, ready.Buffs, ready with { Buffs = [] });
            Assert(ready.Units.SequenceEqual(BattleSequence.Initial(resumed).Units));
            Assert(ready.Units.Single(u => u.Id == 5).Magic == 281);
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
                // 关闭我方暴击时，另外覆盖无剩余比较预算的多回合方案。
                var options = new SolverSettings { AllowCritical = allow };
                var plan = FieldPlan.Solve(Load("EnemyCritical"), default, options, 1, elapsedMs: allow ? 0 : options.Seconds * 1000);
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
        check("敌方响应新增己方持续伤害可在首轮获胜，末轮搜索保留该路线", () =>
        {
            var battle = Duel((_, _) => { });
            var dot = BattleScenario.IsolatedModifier(Status(926901003, "DotDamage", 3, 1, 12, 1));
            var reply = new Skill(5, 926901, 0, false, false, 12, 1, 1, new Effect(926901001, 3, 10),
                [], [dot], [], 0, 0, 0, [])
            {
                Basic = battle.Opposing[0].Basic, FixedCell = 4, InitialAction = 926901,
                Reservations = [new Reservation(926901, 0, 0)]
            };
            battle = battle with
            {
                Allies = [battle.Allies[0] with { Physical = 100, Magic = 100 }],
                Enemies = [battle.Enemies[0] with { Physical = 30, Hp = 120, MaxHp = 120 }],
                Opposing = [reply]
            };
            var attack = BattleSequence.Open(battle, [new(3, 0, Normal: true)]);
            Assert(!attack.Won && BattleSequence.EnemyTurn(battle, attack.Final).Won);
            Assert(RoundSearch.CanFinishOnResponse(battle, attack.Final));
            var win = RoundSearch.Solve(battle, SearchProfile.Read(battle), false, maxRounds: 1);
            Assert(win?.Orders.Length == 1);
            BattleSequence.VerifyVictory(battle, win!.Orders);
        });
        check("看板样本全部提前结束时保留低暴击分支的收尾行动", () =>
        {
            var ally = new Fighter(3, 0, 1000, 1000, 0, 0, 100, 0, 0, 0, 0, 0) { CritChance = 0.46, CritDamage = 1 };
            var enemy = new Fighter(5, 0, 1120, 1120, 0, 0, 1, 0, 0, 0, 0, 0) { CritChance = 0.1 };
            var basic = new Skill(3, 0, 0, false, false, 0, 1, 1, new Effect(1, 3, 1), [], [], [], 0, 0, 0, []);
            var attack = basic with { Costume = 103300, Repeats = 8, Cooldown = 5, Basic = basic };
            var reply = basic with { Actor = 5 };
            var battle = new Encounter(new Rules(3, 12, 20, 1, 0.1, 100000), 0.9, [ally], [enemy], 5, 5,
                [new Move(3, false, false, new Effect(2, 3, 0), 2, 1)],
                [attack], [reply with { Basic = reply }]);
            var trial = FormationTrials.Solve(battle)!;
            Assert(trial.Wins == 128 && trial.Samples == 128);
            Assert(FormationTrials.Validate(battle, trial.Plan with { Orders = [trial.Plan.First] }, 512) == 506);
            Assert(trial.Plan.Orders.Length == 2 && FormationTrials.Validate(battle, trial.Plan, 512) == 512);
            BattleSequence.VerifyVictory(battle, trial.Plan.Orders, trial.CriticalSeed);
        });
        check("第三章关闭我方暴击时，比较胜局可保留全员并提前一轮结束", () =>
        {
            var data = Load("EnemyCritical");
            var battle = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1).Build()
                with { AllowPlayerCritical = false };
            var first = FormationTrials.Solve(battle, milliseconds: 0)!;
            var result = FormationTrials.Solve(battle)!;
            Assert(first.Plan.Orders.Length == 2 && result.Plan.Orders.Length == 1);
            Assert(result.Samples == 128 && result.Wins == 128 && FormationTrials.Validate(battle, result.Plan, 64) == 64);
            var final = BattleSequence.VerifyVictory(battle, result.Plan.Orders, result.CriticalSeed);
            Assert(final.Units.Where(u => battle.IsAlly(u.Id)).All(u => u.Hp == u.MaxHp));
            var retry = FormationTrials.Solve(battle, attempt: 1, tried: moves => moves.SequenceEqual(result.Plan.First));
            Assert(retry != null && !retry.Plan.First.SequenceEqual(result.Plan.First));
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
            Turn Reply(long hp, long ownerHp, double limit, int element = 0, int conversion = 0)
            {
                var board = opening.Final with
                {
                    Units = opening.Final.Units.Select(u => u.Id == 10 ? u with { Hp = ownerHp } :
                        u with { Hp = hp, Element = element, MagicDefense = 0.9 }).ToArray()
                };
                if (conversion != 0)
                {
                    var type = new Modifier(new Effect(280700501, 0, 0), ModifierKind.DamageType, conversion, [], 2, 0, 0, null);
                    board = board with { Buffs = [.. board.Buffs, new Buff(type.Effect, 10, 10, 0) { Definition = type }] };
                }
                return BattleSequence.EnemyTurn(battle with { Rules = battle.Rules with { HpLimit = limit } }, board);
            }
            var reply = Reply(101, 100, 50000);
            Assert(reply.Hits.Length == 4 && reply.Hits.All(h => h is { Value: 80, Before: 101, After: 21, Effect: 705101001 }));
            Assert(reply.Final.Units.Single(u => u.Id == 10).Hp == 180);
            foreach (int conversion in new[] { 1, 2 })
            {
                var converted = Reply(101, 600, 50000, conversion: conversion);
                Assert(converted.Hits.Length == 4 && converted.Hits.All(h => h.Value == 80));
                Assert(converted.Final.Units.Single(u => u.Id == 10).Hp == 680);
            }
            Assert(reply.Final.SkillTurns[(10, 705100)] == 2 && reply.Final.SkillTurns[(10, 705101)] == 4);
            Assert(BattleSequence.Reserve(main, 20, reply.Final.SkillTurns, 5) == null);
            var capped = Reply(200, 1620, 51);
            Assert(capped.Hits.All(h => h.Value == 40) && capped.Final.Units.Single(u => u.Id == 10).Hp == 1624);
            var lethal = Reply(104, 100, 50000, 3);
            Assert(lethal.Hits.All(h => h.Value == 124 && h.After == 0) && lethal.Final.Units.Single(u => u.Id == 10).Hp == 224);
        });
        check("备用服装独立读取普攻范围与 SP，旧快照沿用同攻型主服装的普攻", () =>
        {
            var data = Load("Vampire");
            Skill Read() => BattleScenario.Extract(new JObject(), data, data).Encounter().Opposing.Single(s => s.Actor == 10);
            var main = Read();
            Assert(main.Basic != null && main.Alternatives.Single().Basic == main.Basic);
            var alternate = data["board"]!["red"]!["units"]!.Last!["rules"]!["reservations"]![1]!["alternate"]!;
            alternate["basic"] = JObject.FromObject(new { attackType = 1, range = 6, rangeCount = 1, targetType = 1, spGain = 2 });
            Assert(Read().Alternatives.Single().Basic is { Magic: true, Range: 6, Skip: true, SpGain: 2 });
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
    }
}
