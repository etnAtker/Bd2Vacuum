using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void RestorationTests(Action<string, Action> check)
    {
        static JObject Permanent(int id, string type, double value, int sub = 0, double magic = 0)
        {
            var row = Status(id, type, 0, value, 0, 2, sub, magic);
            row["BuffMakerType"] = 6;
            row["BuffCountType"] = 2;
            return row;
        }

        check("海滨天使的潜能倍率和持续回合用于首轮预测及第三回合还原", () =>
        {
            var data = Load("Destructible");
            var caster = data["board"]!["blue"]!["units"]!.Single(u => (int)u["costume"]! == 1107);
            var rule = caster["rules"]!["effects"]!.Single(e => (int)e["Id"]! == 1107501);
            rule["BuffValue"] = 1.7;
            rule["BuffTurn"] = 10;
            Encounter Read(int turn) => BattleScenario.Extract(new JObject(), data, data).ReadPreparation(turn).Build();
            var order = Enumerable.Range(1, 5).Select(id => new Placement(id, id - 1, id == 3, Normal: id != 3)).ToArray();
            var first = BattleSequence.Open(Read(1), order).Final;
            Assert(first.Buffs.Single(b => b.Effect.Id == 1107501 && b.Target == 3).Effect is { Rate: 1.7, Duration: 10 });

            caster["baseStats"] = caster["stats"]!.DeepClone();
            caster["buffs"] = new JArray(JObject.FromObject(new
            {
                id = 1107501, sourceUnit = 3, sourceCostume = 1107, sourceBurst = 0,
                duration = 10, elapsed = 2, stacks = 0, perStack = 1.7, value = 1.7
            }));
            var restored = BattleSequence.Initial(Read(3)).Buffs.Single(b => b.Effect.Id == 1107501);
            Assert(restored.Elapsed == 2 && restored.Effect is { Rate: 1.7, Duration: 10 });
            rule["BuffValue"] = 1.6;
            try { BattleSequence.Initial(Read(3)); }
            catch (NotSupportedException e) when (e.Message.Contains("无法还原持续效果 1107501")) { return; }
            throw new Exception("未拒绝与技能倍率冲突的持续效果");
        });
        check("找回的命运按潜能后的每目标倍率分别计算爆发档位", () =>
        {
            var data = Load("Destructible");
            var caster = data["board"]!["blue"]!["units"]!.Single(u => (int)u["costume"]! == 3501);
            caster["rules"]!["effects"]!.Single(e => (int)e["Id"]! == 3501501)["MagicValue"] = 1.5;
            var battle = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(1).Build();
            var skill = battle.Friendly.Single(s => s.Costume == 3501);
            Assert(skill.RatePerTarget == 1.5 && skill.Bursts.Length == 3);
            Assert(Math.Abs(skill.AtLevel(1).RatePerTarget - 2.3) < 1e-9);
            Assert(Math.Abs(skill.AtLevel(3).RatePerTarget - 3.1) < 1e-9);
        });
        check("护盾触发费用惩罚替换，组号零的驱散不移除未标记零组的护盾", () =>
        {
            var cost = Status(717201002, "SpReduction", 0, 1, 4, 0);
            cost["ConditionAddBuffId"] = 717201011;
            cost["condition"] = JObject.FromObject(new { LogicalType = 0, BuffGroup = new[] { 2006 } });
            cost["alternate"] = Status(717201011, "BuffGroupCancel", 0, 0, 0, 0);
            var battle = Duel((_, enemy) => enemy.Add(cost));
            Assert(CastEnemy(battle).Final.Buffs.Any(b => b.SpChange == 1));
            var shield = Status(100505003, "EnergyGuard", 1, 1.2, 4, 1);
            shield["groups"] = new JArray(100, 200, 300, 2006, 200601, 2006010);
            var mod = BattleScenario.IsolatedModifier(shield);
            var active = new Buff(mod.Effect, 3, 3, 0, Shield: 2000, MaxShield: 2000) { Definition = mod };
            var prepared = battle with { Prepared = BattleSequence.Initial(battle) with { Buffs = [active] } };
            var result = CastEnemy(prepared);
            Assert(result.Final.Buffs.Any(b => b.Effect.Id == 100505003 && b.Shield > 0));
            Assert(result.Final.Buffs.All(b => b.Effect.Id != 717201002));
        });
        check("永久免疫按效果组拒绝沉默和属性削弱，跨回合保留并允许无关状态", () =>
        {
            var row = Permanent(280700101, "Immune", 10);
            row["immunity"] = JObject.Parse("""
                {"Id":10,"BuffClassType":["KnockBack","BuffParent","StatBuff"],
                 "BuffSubType":[0,4,0],"BuffGroupType":[1005,1003,1001]}
                """);
            var immune = BattleScenario.ExternalModifier(row);
            var duel = Duel((_, enemy) =>
            {
                var silence = Status(801, "BuffParent", 0, 0, 4, 0, 4);
                silence["groups"] = new JArray(1003);
                var stat = Status(802, "StatBuff", 4, -0.5, 4, 0);
                stat["groups"] = new JArray(1001);
                enemy.Add(silence);
                enemy.Add(stat);
                enemy.Add(Status(803, "Vulnerable", 0, 0.2, 4, 0));
            });
            var initial = BattleSequence.Resume(duel with { ExternalEffects = [immune] }, [new(immune.Effect, 3, 3, 0)]);
            var turn = CastEnemy(initial);
            Assert(turn.Final.Buffs.Any(b => b.Effect.Id == 803) && turn.Final.Buffs.All(b => b.Effect.Id is not (801 or 802)));
            Assert(turn.Final.Buffs.Single(b => b.Effect.Id == immune.Effect.Id).Elapsed == 0);
        });
        check("永久连锁产生的增伤可仅凭外部父效果续算，保留层数和后续伤害", () =>
        {
            var chain = Permanent(291300101, "ChainAddBuff", 0);
            var boost = Permanent(291300105, "EnhancedDamage", 0.05);
            chain["BuffMakerType"] = boost["BuffMakerType"] = 2;
            boost["OverLapCount"] = 1;
            boost["OverLapMax"] = 99;
            chain["AddBuffId"] = 291300105;
            chain["counted"] = boost;
            var passive = BattleScenario.ExternalModifier(chain);
            var audit = Bd2Vacuum.Replay.BattleAudit.Generate([passive]);
            Assert(audit.Errors.Count == 0 && audit.Passed.SetEquals([291300101, 291300105]));
            var battle = Duel((_, _) => { }) with { ExternalEffects = [passive] };
            var state = CastEnemy(BattleSequence.Resume(battle, [new(passive.Effect, 5, 5, 0)])).Final;
            Assert(state.Buffs.Single(b => b.Effect.Id == 291300105).Stacks == 4);
            var active = state.Buffs.Select(b => b with { Definition = null, OnHit = null });
            var restored = BattleSequence.Resume(battle, active, state with { Buffs = [] });
            var expected = CastEnemy(battle with { Prepared = state });
            var actual = CastEnemy(restored);
            Assert(expected.Hits.Length > 0 && expected.Hits.SequenceEqual(actual.Hits));
            Assert(actual.Final.Buffs.Single(b => b.Effect.Id == 291300105).Stacks == 8);
            var ready = BattleSequence.Resume(battle, [new(passive.Effect, 3, 3, 0)]);
            var push = BattleSequence.Open(ready, [new(3, 0)]);
            Assert(push.Final.Buffs.Single(b => b.Effect.Id == 291300105).Stacks == 1);
            var dot = BattleScenario.IsolatedModifier(Status(901, "DotDamage", 4, 0.1, 4, 0));
            var status = ready.Friendly[0] with
                { Damage = null, Repeats = 2, Self = [], Team = [], Hostile = [dot], StatusAttack = true };
            var applied = BattleSequence.Open(ready with { Friendly = [status] }, [new(3, 0, true)]);
            Assert(applied.Final.Buffs.Single(b => b.Effect.Id == 291300105).Stacks == 2);
        });
        check("永久连锁上限与受击回血分别按施法者和受击者结算", () =>
        {
            var limit = BattleScenario.ExternalModifier(Permanent(280300801, "ChainLimit", 2));
            var wounded = Permanent(290400001, "WoundedAddBuff", 0, magic: 1);
            wounded["BuffMakerType"] = 2;
            wounded["AddBuffId"] = 290400005;
            wounded["wounded"] = Status(290400005, "Heal", 1, 0.1, 0, 2);
            var heal = BattleScenario.ExternalModifier(wounded);
            var b = Duel((_, _) => { });
            var prepared = BattleSequence.Resume(b with { ExternalEffects = [limit, heal] },
                [new(limit.Effect, 5, 5, 0), new(heal.Effect, 3, 3, 0)]);
            var turn = CastEnemy(prepared);
            Assert(turn.Hits.Length == 4 && turn.Final.Units.Single(u => u.Id == 3).Chain == 1);
            Assert(turn.Hits[1].Before > turn.Hits[0].After);
        });
        check("永久攻击类型变更按真实和纯粹伤害分别匹配增伤，段数与普通选敌独立判断", () =>
        {
            var duel = Duel((_, _) => { });
            var basic = duel.Opposing[0].Basic!;
            long Hit(int type, int boost, int repeats = 0)
            {
                var change = BattleScenario.ExternalModifier(Permanent(831, "AttackTypeChange", 0, type));
                var bonus = BattleScenario.ExternalModifier(Permanent(832, "EnhancedDamage", 1, boost, repeats));
                var b = BattleSequence.Resume(duel with { ExternalEffects = [change, bonus] },
                    [new(change.Effect, 5, 5, 0), new(bonus.Effect, 5, 5, 0)]);
                return CastEnemy(b).Hits.First().Value;
            }
            long normal = Hit(1, 8);
            Assert(normal > 0 && Hit(1, 7) == 2 * normal && Hit(2, 8) == 2 * Hit(2, 7));
            Assert(Hit(1, 13, 4) == 2 * normal && Hit(1, 13, 3) == normal);
            Assert(Hit(1, basic.Skip ? 10 : 9) == 2 * normal && Hit(1, basic.Skip ? 9 : 10) == normal);
        });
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
            var d = Duel((_, enemy) =>
            {
                enemy[0] = Status(823, "BuffGroupCancel", 0, 0, 0, 0, 1);
                enemy[0]!["groups"] = new JArray(100, 0);
            });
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
        check("敌方预施法后首回合不补选备用服装，下一次预约仍按各自冷却判断", () =>
        {
            var data = Load("PrecastBackup");
            var scenario = BattleScenario.Extract(new JObject(), data, data);
            var prepared = scenario.ReadPreparation(1);
            var battle = prepared.Build();
            var skill = battle.Opposing.Single();
            Assert(BattleSequence.OpeningReservations(battle).Single() == null &&
                BattleSequence.Reserve(skill, 14, prepared.History, 3)?.Costume == 720601 &&
                BattleSequence.Reserve(skill, 14, prepared.History, 5)?.Costume == 720600);
            Assert(BattleSequence.Reserve(skill with { PriorityUse = false }, 14, prepared.History, 1)?.Costume == 720601 &&
                BattleSequence.Reserve(skill, 14, Board.NoTurns, 1)?.Costume == 720600);
            var first = BattleSequence.Open(battle, [new(1, 11, Normal: true), new(2, 8, Normal: true)]);
            Assert(first.RedReservations![3] == 0 && first.Final.RedSp == 14);
            Assert(FieldPlan.Solve(data, default, new(), 1).Turns[0].Fighters.Single(u => !u.Ally).Reservation == 0);
            scenario.Data["red"]!["units"]![0]!["action"] = 720601;
            try { scenario.ReadPreparation(1).Build(); }
            catch (NotSupportedException e) when (e.Message.Contains("敌方预约")) { return; }
            throw new Exception("预施法后仍接受冲突的预约");
        });
        check("角色章节配置从预施法前推演，强化、SP、冷却与实机首轮一致，多次抽样不重复结算", () =>
        {
            var data = Load("PrecastBackup");
            var scenario = BattleScenario.Extract(new JObject(), data, data);
            var live = BattleSequence.Initial(scenario.ReadPreparation(1).Build());
            var red = scenario.Data["red"]!;
            red["sp"] = 15;
            var enemy = red["units"]![0]!;
            enemy["stats"] = enemy["baseStats"]!;
            enemy["skillTurns"] = new JObject();
            enemy["buffs"] = new JArray();
            enemy["action"] = 720600;
            enemy["rules"]!["reservations"]![1]!["alternate"]!["AttackType"] = 1;
            var battle = Bd2Vacuum.Replay.CharacterPack.Prepare(scenario);
            var (sample, weight) = Bd2Vacuum.Replay.CharacterPack.Openings(battle, 12).Single();
            var board = BattleSequence.Initial(sample);
            Assert(weight == 12 && sample.Opposing.Single().InitialAction == 0 && battle.Opposing.Single().InitialAction == 0 &&
                board.RedSp == live.RedSp && board.RedSp == 14 && board.SkillTurns[(3, 720600)] == 1 &&
                board.Units.Single(u => u.Id == 3).Physical == live.Units.Single(u => u.Id == 3).Physical &&
                board.Buffs.Single() is { Elapsed: 0, Effect: { Id: 720600001, Duration: 8, Rate: 2 } });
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
        check("实战计划用下一我方准备阶段的关卡增伤核对续算盘面", () =>
        {
            var data = Load("StackedBoost");
            data["deathTime"] = JObject.FromObject(new DeathTimeRule(7, 100, 1, 0.5));
            var plan = FieldPlan.Solve(data, default, new(), 5);
            var ready = BattleScenario.Extract(new JObject(), data, data).ReadPreparation(5);
            var battle = ready.Build();
            int Character(int id) => (int)ready.Roster[id]["character"]!;
            var order = plan.Turns[0].Moves.Select(m => new Placement(
                battle.Allies.Single(u => Character(u.Id) == m.Character).Id, m.Cell, m.Costume > 0, m.Burst, m.Costume == 0)).ToArray();
            var random = plan.CriticalSeed is int seed ? new Random(seed) : null;
            var attack = BattleSequence.Advance(battle, BattleSequence.Initial(battle), 5, order, random);
            var end = BattleSequence.Advance(battle, attack.Final, 6, null, random).Final;
            var next = BattleSequence.Prepare(battle, end, 7);
            Assert(next.Buffs.Any(b => b.Effect.Id == 100));
            Assert(plan.Turns[1].Evidence.Matches(TurnEvidence.From(next, battle, Character)));
            Assert(!plan.Turns[1].Evidence.Matches(TurnEvidence.From(end, battle, Character)));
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
