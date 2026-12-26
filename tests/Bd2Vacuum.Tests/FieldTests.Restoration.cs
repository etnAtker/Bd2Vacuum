using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void RestorationTests(Action<string, Action> check)
    {
        check("同号效果按施法角色区分后续行为，来源不明时拒绝歧义", () =>
        {
            var b = Duel((_, _) => { });
            var first = new Modifier(new Effect(473, 0, 1), ModifierKind.Dodge, 0, [], 0, 0, 0, null);
            var second = first with { Kind = ModifierKind.Immortal };
            var skill = b.Friendly[0] with { Self = [first], Bursts = [] };
            var index = new EffectIndex(b with { Friendly = [skill, skill with { Actor = 4, Self = [second] }] }, 0);
            var buff = new Buff(first.Effect, 4, skill.Actor, 0);
            Assert(index.Resolve(buff, [buff]) == second);
            Assert(index.Resolve(buff with { Source = skill.Actor }, [buff]) == first);
            Assert(index.Resolve(buff with { Source = 99 }, [buff]) == null);
        });
        check("血量和 SP 相同也要区分持续效果、冷却和死亡区域，局部编号不参与比较", () =>
        {
            var source = Load("Precast");
            var key = TurnEvidence.Capture(source, 1);
            foreach (string kind in new[] { "elapsed", "shield", "cooldown", "zone" })
            {
                var copy = (JObject)source.DeepClone();
                var caster = copy["board"]!["red"]!["units"]![1]!;
                if (kind == "zone") copy["deathCells"] = new JArray(new JObject { ["cell"] = 7, ["remaining"] = 2 });
                else if (kind == "cooldown") caster["skillTurns"]!["712600"] = 2;
                else caster["buffs"]![0]![kind] = 39;
                Assert(!key.Matches(TurnEvidence.Capture(copy, 1)));
            }
            var red = source["board"]!["red"]!;
            var unit = red["units"]![1]!;
            unit["id"] = 55;
            red["order"] = new JArray(red["order"]!.Values<int>().Select(n => n == 5 ? 55 : n));
            foreach (var b in unit["buffs"]!) b["sourceUnit"] = 55;
            Assert(key.Matches(TurnEvidence.Capture(source, 1)));
        });
        check("外部效果按实例来源还原，永久盾保留余额，最大冷却缩减沿用服装记录", () =>
        {
            var data = Load("Precast");
            var caster = data["board"]!["red"]!["units"]![1]!;
            var shield = Status(818, "EnergyGuard", 1, 1, 10, 2);
            shield["BuffMakerType"] = 2;
            shield["BuffCountType"] = 2;
            var reduction = Status(819, "CoolTimeChange", 0, 2, 4, 2, 2);
            reduction["BuffMakerType"] = 2;
            foreach (var row in new[] { shield, reduction })
                ((JArray)caster["buffs"]!).Add(JObject.FromObject(new
                {
                    id = (int)row["Id"]!, type = (string)row["ClassType"]!, external = row, sourceUnit = 5,
                    duration = (int)row["BuffTurn"]!, elapsed = 0, stacks = 0, value = (double)row["BuffValue"]!,
                    shield = row == shield ? 30 : 0, maxShield = row == shield ? 80 : 0
                }));
            caster["cooldownReductions"] = new JObject { ["712600"] = 3 };
            var scenario = BattleScenario.Extract(new JObject(), data, data);
            var prepared = scenario.ReadPreparation(1);
            var b = prepared.Build();
            var again = scenario.ReadPreparation(1);
            Assert(again.Active.Count == prepared.Active.Count && again.History.Count == prepared.History.Count &&
                again.Reductions.SequenceEqual(prepared.Reductions) && again.External.Length == prepared.External.Length);
            var board = BattleSequence.Initial(b);
            var skill = b.Opposing.Single(s => s.Actor == 5) with { Reservations = [new Reservation(712600, 0, 6)] };
            Assert(board.Buffs.Single(x => x.Effect.Id == 818) is { Shield: 30, MaxShield: 80 });
            Assert(BattleSequence.Reserve(skill, 9, prepared.History, 3, board: board) == null &&
                BattleSequence.Reserve(skill, 9, prepared.History, 4, board: board)?.Costume == 712600);
        });
        check("免驱散只保护指定类型，纯粹持续伤害穿过永久盾", () =>
        {
            var immune = Status(820, "Immune", 0, 5, 3, 2);
            immune["BuffMakerType"] = 2;
            immune["immunity"] = JObject.FromObject(new { Id = 5, BuffClassType = new[] { "BuffGroupCancel", "BuffGroupCancel" },
                BuffSubType = new[] { 1, 0 }, BuffGroupType = new[] { 0, 0 } });
            var pure = Status(821, "DotDamage", 1, 0.1, 2, 2, 2);
            pure["BuffMakerType"] = 6;
            var shield = Status(822, "EnergyGuard", 1, 1, 10, 2);
            shield["BuffMakerType"] = 2;
            shield["BuffCountType"] = 2;
            var d = Duel((_, enemy) => enemy[0] = Status(823, "BuffGroupCancel", 0, 0, 0, 0, 1));
            var guard = d.Friendly[0].Self.First(m => m.Effect.Duration > 0);
            var b = d with { ExternalEffects = new[] { immune, pure, shield }.Select(BattleScenario.ExternalModifier).ToArray() };
            var active = b.ExternalEffects.Select(m => new Buff(m.Effect, 3, 3, 0,
                Shield: m.Kind == ModifierKind.Shield ? 800 : 0)).Append(new Buff(guard.Effect, 3, 3, 0));
            var result = CastEnemy(BattleSequence.Resume(b, active));
            Assert(result.Final.Buffs.Any(x => x.Effect.Id == guard.Effect.Id) &&
                result.Final.Buffs.Single(x => x.Effect.Id == 822).Shield == 800 &&
                result.Hits.Single() is { Dot: true, Effect: 821, Value: > 0 });
        });
        check("独立还原校验按效果号区分通过项和层数错误", () =>
        {
            var b = Duel((_, _) => { });
            var stat = b.Friendly[0].Self.First();
            var invalid = stat with { Effect = new Effect(824, 0, 1, 2), MaxStacks = 2, StackGain = 0 };
            var result = Bd2Vacuum.Replay.BattleAudit.Generate([stat, invalid]);
            Assert(result.Passed.SetEquals([stat.Effect.Id]) && result.Errors.ContainsKey(824));
        });
        check("角色章节首回合预施法，双方战斗编号均为零时保留嘲讽、减伤和服装冷却", () =>
        {
            var data = Load("Precast");
            var scenario = BattleScenario.Extract(new JObject(), data, data);
            var prepared = scenario.ReadPreparation(1);
            var board = BattleSequence.Initial(prepared.Build());
            Assert(board.Buffs.Count(b => b.Source == 5 && b.Target == 5) == 2 &&
                board.SkillTurns[(5, 712600)] == 1 && FieldPlan.Solve(data, default, new(), 1).Turns.Length == 1);
            var caster = data["board"]!["red"]!["units"]![1]!;
            caster["battleId"] = 7;
            caster["buffs"]![0]!["source"] = 7;
            caster["buffs"]![0]!["sourceUnit"] = 4;
            try { BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1); }
            catch (NotSupportedException e) when (e.Message.Contains("来源编号")) { return; }
            throw new Exception("来源实例与战斗编号冲突时仍继续求解");
        });
        check("首轮尚无战斗编号时按实例还原跨阵营效果和预施法冷却，来源不明时拒绝猜测", () =>
        {
            var data = Load("Support");
            var target = data["board"]!["blue"]!["units"]![0]!;
            var actor = data["board"]!["red"]!["units"]![0]!;
            int id = (int)actor["id"]!, costume = (int)actor["costume"]!;
            actor["skillTurns"] = new JObject { [costume.ToString()] = 1 };
            target["baseStats"] = target["stats"]!.DeepClone();
            target["buffs"] = new JArray(JObject.FromObject(new { id = 2, source = 0, sourceUnit = id, duration = 4,
                elapsed = 0, stacks = 0, value = 0.25 }));
            var prepared = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1);
            Assert(prepared.History[(id, costume)] == 1 && prepared.Active.Single().Source == id && prepared.Active[0].Target == (int)target["id"]!);
            target["buffs"]![0]!["sourceUnit"] = 0;
            try { BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1); }
            catch (NotSupportedException e) when (e.Message.Contains("来源")) { return; }
            throw new Exception("误用战斗编号 0 还原来源");
        });
        check("续算备用服装的两层增伤，合计倍率只应用一次并校验有效层数", () =>
        {
            var data = Load("StackedBoost");
            var buff = (JObject)data["board"]!["red"]!["units"]![0]!["buffs"]![0]!;
            var previous = FieldPlan.Solve(data, default, new(), 5);
            buff["perStack"] = 0.4;
            buff["effectiveStacks"] = 2;
            var current = FieldPlan.Solve(data, default, new(), 5);
            Assert(previous.Turns.Length == 2 && current.Turns.Length == 2);
            var scenario = BattleScenario.Extract(new JObject(), data, data);
            var prepared = scenario.ReadPreparation(5);
            var battle = prepared.Build();
            var restored = BattleSequence.Initial(battle);
            var sample = new Bd2Vacuum.Replay.BattleAudit.Sample("StackedBoost");
            Bd2Vacuum.Replay.BattleAudit.Compare(battle, FormationTrials.Solve(battle)!, sample);
            Assert(sample.Checkpoints == 1 && sample.Matched == 1 && sample.Effects.Contains(712700001));
            Assert(restored.Buffs.Single() is { Stacks: 2, Effect.Rate: 0.4 });
            buff["effectiveStacks"] = 3;
            try { FieldPlan.Solve(data, default, new(), 5); }
            catch (NotSupportedException e) when (e.Message.Contains("倍率与层数不符")) { return; }
            throw new Exception("未发现层数和总倍率不匹配");
        });
        check("按施放时命中人数恢复攻击力，缺少人数或实战面板不符时停止", () =>
        {
            var data = Load("Support");
            var actor = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
            actor["rules"]!["effects"] = new JArray(Status(3502002, "StatBuff", 3, 0.15, 4, 2, 10));
            actor["baseStats"] = actor["stats"]!.DeepClone();
            actor["baseStats"]!["CST_PHYSICALDAMAGE"] = 100;
            actor["stats"]!["CST_PHYSICALDAMAGE"] = 145;
            actor["buffs"] = new JArray(JObject.FromObject(new { id = 3502002, source = 0, sourceUnit = 3,
                sourceCostume = (int)actor["costume"]!, sourceBurst = 0, duration = 4, elapsed = 2,
                stacks = 0, value = 0.15, perStack = 0.15, targetCount = 3 }));
            Fighter Restore()
            {
                var scenario = BattleScenario.Extract(new JObject(), data, data);
                var prepared = scenario.ReadPreparation(1);
                return BattleSequence.Initial(prepared.Build()).Units.Single(u => u.Id == 3);
            }
            Assert(Restore().Physical == 145);
            foreach (int count in new[] { 2, 0 })
            {
                actor["buffs"]![0]!["targetCount"] = count;
                try { Restore(); }
                catch (NotSupportedException e) when (e.Message.Contains(count == 0 ? "命中人数" : "实战属性")) { continue; }
                throw new Exception("接受了不匹配的命中人数");
            }
        });
        check("叠层减伤按有效层数结算，原始层数可超过上限", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var barrier = Status(974102005, "Barrier", 0, 0.03, 4, 2);
                barrier["OverLapCount"] = 1;
                barrier["OverLapMax"] = 30;
                guard.Add(barrier);
            });
            var row = JObject.FromObject(new { id = 974102005, duration = 4, elapsed = 1, stacks = 10,
                effectiveStacks = 10, value = 0.3, perStack = 0.03, sourceBurst = 0 });
            var restored = BattleSequence.Resume(b, [BattleScenario.ReadBuff(row, 3, 3)]);
            Assert(CastEnemy(restored).Hits.First().Value == 70);
            row["stacks"] = 32;
            row["effectiveStacks"] = 30;
            row["value"] = 0.9;
            Assert(BattleSequence.Initial(BattleSequence.Resume(b, [BattleScenario.ReadBuff(row, 3, 3)]))
                .Buffs.Single() is { Stacks: 30, RawStacks: 32 });
            row["stacks"] = 2;
            try { BattleSequence.Resume(b, [BattleScenario.ReadBuff(row, 3, 3)]); }
            catch (NotSupportedException e) when (e.Message.Contains("原始层数")) { return; }
            throw new Exception("原始层数和有效层数矛盾时继续求解");
        });
        check("关闭后续爆发仍按原施放档位恢复同倍率父效果及受击附加状态", () =>
        {
            var data = Load("Support");
            var actor = data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3);
            var parent = Status(327, "WoundedAddBuff", 0, 0, 4, 2, magic: 2);
            parent["AddBuffId"] = 328;
            parent["wounded"] = Status(328, "Barrier", 0, 0.2, 6, 1);
            actor["rules"]!["effects"] = new JArray(parent);
            actor["rules"]!["bursts"] = new JArray(JObject.FromObject(new
            {
                Id = 1, ModifyAttackRange = 0, ModifyAttackRangeCount = 0, ModifyAttackType = 0,
                SpReqCount = 0, ModifyRepeatCount = 0, CooldownDecreaseValue = 0,
                ValueType = new[] { 20 }, BuffOrder = new[] { 0 }, ModifyValue = new[] { 0.15 },
                BuffPriority = Array.Empty<int>(), effects = Array.Empty<JObject>()
            }));
            actor["baseStats"] = actor["stats"]!.DeepClone();
            actor["buffs"] = new JArray(JObject.FromObject(new { id = 327, source = 0, sourceUnit = 3,
                sourceCostume = (int)actor["costume"]!, sourceBurst = 1, duration = 4, elapsed = 1,
                stacks = 0, value = 0.0, perStack = 0.0 }));
            Encounter Restore()
            {
                var scenario = BattleScenario.Extract(new JObject(), data, data);
                var prepared = scenario.ReadPreparation(1);
                return prepared.Build(allowBurst: false);
            }
            var battle = Restore();
            Assert(battle.Friendly.All(s => s.Bursts.Length == 0));
            var board = BattleSequence.Initial(battle);
            var skill = battle.Opposing.First(s => s.Damage != null);
            var guard = board.Units.Single(u => u.Id == 3) with { Hp = 10000, MaxHp = 10000, Cell = 0 };
            var enemy = battle.Enemies.Single(u => u.Id == skill.Actor) with { Cell = 0 };
            var duel = battle with { Allies = [guard], Enemies = [enemy], Opposing = [skill with { Range = 0 }] };
            var reply = BattleSequence.EnemyTurn(duel, board with { Units = [guard, enemy],
                RedActions = new Dictionary<int, int> { [enemy.Id] = skill.Costume } });
            Assert(reply.Final.Buffs.Any(b => b.Effect.Id == 328 && Math.Abs(b.Effect.Rate - 0.35) < 1e-6));
            ((JObject)actor["buffs"]![0]!).Remove("sourceBurst");
            try { Restore(); }
            catch (NotSupportedException e) when (e.Message.Contains("327")) { return; }
            throw new Exception("无法区分附加倍率时猜测了档位");
        });
    }
}
