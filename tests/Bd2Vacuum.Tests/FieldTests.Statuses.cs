using Bd2Vacuum;
using Bd2Vacuum.Battle;

using Newtonsoft.Json.Linq;

internal static partial class FieldTests
{
    private static void StatusesTests(Action<string, Action> check)
    {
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
    }
}
