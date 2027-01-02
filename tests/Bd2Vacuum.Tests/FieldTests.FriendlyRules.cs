using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void FriendlyRulesTests(Action<string, Action> check)
    {
        check("连锁属性强化逐段检查命中前连锁，边界生效且不改面板，续算保留判定", () =>
        {
            foreach (int sub in new[] { 21, 22 })
            {
                var b = Duel((guard, _) =>
                {
                    guard.Clear();
                    guard.Add(Status(160600001, "StatBuff", 9, 3.2, 6, 1, sub, 5));
                    guard.Add(Status(160600002, "Barrier", 0, 0.3, 6, 1));
                }, prepare: data => data["board"]!["blue"]!["units"]!.Single(u => (int)u["id"]! == 3)["skill"]!["AttackRange"] = 6);
                var attack = b.Friendly[0] with { Actor = 4, Team = [], Range = 0, Cost = 0, Repeats = 7,
                    Magic = true, Damage = new Effect(326, 4, 1) };
                b = b with
                {
                    Rules = b.Rules with { ChainRate = 0 }, Friendly = [b.Friendly[0], attack],
                    Allies = [b.Allies[0], b.Allies[0] with { Id = 4, Cell = 1, ElementDamage = 0.5 }],
                    Enemies = [b.Enemies[0] with { Element = 1, Hp = 5000, MaxHp = 5000 }]
                };
                var turn = BattleSequence.Open(b, [new(3, 0, true), new(4, 1, true)]);
                long[] expected = sub == 22 ? [470, 470, 470, 470, 470, 470, 150] : [150, 150, 150, 150, 150, 470, 470];
                Assert(turn.Hits.Select(h => h.Value).SequenceEqual(expected));
                var board = turn.Steps[0].Board;
                Assert(board.Units.Single(u => u.Id == 4).ElementDamage == 0.5);
                var resumed = BattleSequence.Resume(b, board.Buffs.Select(m => new Buff(m.Effect, m.Source, m.Target, 0)));
                Assert(BattleSequence.Initial(resumed).Units.Single(u => u.Id == 4).ElementDamage == 0.5);
                Assert(BattleSequence.Open(resumed, [new(4, 1, true), new(3, 0, Normal: true)]).Hits
                    .Where(h => h.Actor == 4).Select(h => h.Value).SequenceEqual(expected));
                var neutral = b with { Enemies = [b.Enemies[0] with { Element = 0 }] };
                Assert(BattleSequence.Open(neutral, [new(3, 0, true), new(4, 1, true)]).Hits.All(h => h.Value == 100));
            }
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
        check("固定站位与顺序时按敌方当前攻型选择削攻效果，无需敌方技能队列", () =>
        {
            var data = Load("Support");
            var board = data["board"]!;
            var actor = board["blue"]!["units"]!.Single(u => (int)u["id"]! == 4);
            var enemy = board["red"]!["units"]!.Single(u => (int)u["id"]! == 5);
            board["blue"]!["units"] = new JArray(actor);
            board["red"]!["units"] = new JArray(enemy);
            board["blue"]!["order"] = new JArray(4);
            board["red"]!["order"] = new JArray(5);
            actor = board["blue"]!["units"]![0]!;
            enemy = board["red"]!["units"]![0]!;
            var stat = Status(604003, "StatBuff", 3, -0.35, 2, 0);
            stat["ConditionAddBuffId"] = 604012;
            stat["condition"] = JObject.FromObject(new { LogicalType = 0, AttackType = new[] { 1 } });
            stat["alternate"] = Status(604012, "StatBuff", 4, -0.35, 2, 0);
            actor["rules"]!["effects"] = new JArray(Status(604001, "DotDamage", 3, 0.25, 0, 0), stat);
            actor["rules"]!["bursts"] = new JArray();
            actor["skill"]!["RepeatCount"] = 7;
            foreach (int type in new[] { 0, 1 })
            {
                enemy["rules"]!["attackType"] = type;
                var battle = BattleScenario.Extract(new JObject(), data, data).OpeningOnly([]);
                var cast = BattleSequence.Open(battle, [new(4, 7, true)]);
                Assert(cast.Final.Buffs.Any(b => b.Effect.Id == (type == 1 ? 604012 : 604003)));
                FieldPlan.Solve(data, default, new() { Reposition = false, Reorder = false }, 1);
            }
        });
        check("我方范围强化按每个队友的攻魔类型替换，爆发同时延长两个分支", () =>
        {
            var b = Duel((guard, _) =>
            {
                guard.Clear();
                var stat = Status(441, "StatBuff", 3, 0.5, 4, 3);
                stat["ConditionAddBuffId"] = 442;
                stat["condition"] = JObject.FromObject(new { LogicalType = 0, AttackType = new[] { 1 } });
                stat["alternate"] = Status(442, "StatBuff", 4, 0.7, 6, 3);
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
            Assert(board.Buffs.Single(m => m.Target == 3).Effect is { Id: 442, Rate: 0.7, Duration: 8 });
            Assert(board.Buffs.Single(m => m.Target == 4).Effect is { Id: 441, Rate: 0.5, Duration: 6 });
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
    }
}
