using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void SummonsTests(Action<string, Action> check)
    {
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
            var pair = FieldPlan.Solve(data, default, new(), 3, attempt: 1).Turns.Single();
            // 只交换实例编号，仍应优先选中原本的首轮。
            var swapped = pair.Moves.Select(m => m.Pet ? m with { PetBattleId = m.PetBattleId == 400 ? 401 : 400 } : m).ToArray();
            var retry = FieldPlan.Solve(data, default, new(), 3, attempt: 1, tried: [swapped]);
            Assert(retry.Turns.Single().Moves.SequenceEqual(pair.Moves));
            var repeated = FieldPlan.Solve(data, default, new(), 3, attempt: 1, tried: [pair.Moves]);
            Assert(!repeated.Turns.Single().Moves.SequenceEqual(pair.Moves));
            var current = new TacticsState
            {
                Sp = pair.Sp, RedSp = pair.RedSp, Fighters = pair.Fighters,
                Units = [new(5030, "召唤物", 6, 0, null, 0, true, BattleId: 400),
                    new(5030, "召唤物", 7, 0, null, 0, true, BattleId: 401)]
            };
            Assert(pair.Matches(current));
            current.Fighters = pair.Fighters.Select(u => u.PetBattleId switch
            {
                400 => u with { Hp = 120 },
                401 => u with { Hp = 123 },
                _ => u
            }).ToArray();
            Assert(!pair.Matches(current));
            Assert(pair.Evidence.Matches(TurnEvidence.Capture(data, 3)));
            blue["units"]![1]!["chain"] = 2;
            var left = TurnEvidence.Capture(data, 3);
            blue["units"]![1]!["chain"] = 0;
            blue["units"]![2]!["chain"] = 2;
            Assert(!left.Matches(TurnEvidence.Capture(data, 3)));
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
    }
}
