using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void ConditionsTests(Action<string, Action> check)
    {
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
            var squad = b with
            {
                Allies = [b.Allies[0], b.Allies[0] with { Id = 6 }, b.Allies[0] with { Id = 7 },
                    b.Allies[0] with { Id = 8, Hp = 0, Cell = 11 }],
                Friendly = [b.Friendly[0], b.Friendly[0] with { Actor = 6, Basic = b.Friendly[0].Basic! with { Actor = 6 } },
                    b.Friendly[0] with { Actor = 7, Basic = b.Friendly[0].Basic! with { Actor = 7 } }]
            };
            var start = BattleSequence.Open(squad, [new(3, 0, true), new(6, 1, Normal: true), new(7, 2, Normal: true)]);
            var applied = BattleSequence.EnemyTurn(squad, start.Final).Final.Buffs.Where(m => m.Effect.Id == 328).ToArray();
            Assert(applied.Length == 3 && applied.All(m => m.TargetCount == 3));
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
}
