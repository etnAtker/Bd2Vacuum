using Bd2Vacuum.Battle;
using Bd2Vacuum.Replay;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

if (args is not ["bench-dynamic", _, _] && args is not ["bench-openings", _, _, _] && args is not ["audit", _, _, ..] && args is not ["cards", _, _, _, _] && args is not ["scan", _, _] && (args.Length != 2 ||
    args[0] is not ("bench" or "bench-openings" or "predict" or "verify" or "export" or "solve" or "verify-battle" or "diff" or "coverage" or "scan")))
{
    Console.Error.WriteLine("用法：Bd2Vacuum.Replay predict|verify|export|verify-battle|diff <采样文件>，solve|coverage <配置文件>，cards <战斗表> <野外快照> <章节号> <新目录>，bench <样本文件或目录>，bench-dynamic <样本文件或目录> <每场次数>，bench-openings <角色章节文件或目录> [次数 种子]，scan <战斗表文件> [样本目录]，audit <战斗表文件> <样本目录> [整场记录 ...]");
    return 2;
}

try
{
    if (args is ["cards", var tables, var reference, var pack, var directory])
    {
        if (!int.TryParse(pack, out int packId)) throw new InvalidDataException("章节号必须为整数");
        return CharacterPack.Export(tables, reference, packId, directory);
    }
    if (args[0] == "bench") return Benchmark.Run(args[1]);
    if (args[0] == "bench-dynamic")
    {
        if (!int.TryParse(args[2], out int count) || count < 1) throw new InvalidDataException("动态评测次数须为正整数");
        return Benchmark.Run(args[1], dynamicSamples: count);
    }
    if (args[0] == "bench-openings")
    {
        int draws = 12, seed = 0;
        if (args.Length == 4 && (!int.TryParse(args[2], out draws) || draws <= 0 || !int.TryParse(args[3], out seed)))
            throw new InvalidDataException("抽样次数须为正整数，种子须为整数");
        return Benchmark.Run(args[1], draws: draws, seed: seed);
    }
    using TextReader lines = args[1] == "-" ? Console.In : File.OpenText(args[1]);
    if (args[0] == "audit")
    {
        var catalog = new BattleCatalog(JObject.Parse(lines.ReadToEnd()));
        var audit = new BattleAudit();
        int result = Benchmark.Run(args[2], audit);
        var traces = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in args.Skip(3).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(file);
            if (!traces.TryAdd(name, null)) throw new InvalidDataException($"记录文件重名 {name}");
            try
            {
                using var input = File.OpenText(file);
                Replay("verify-battle", input, TextWriter.Null, audit);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or
                ArgumentException or NotSupportedException or JsonException)
            {
                traces[name] = e.Message;
                result = 1;
            }
        }
        Console.WriteLine(JsonConvert.SerializeObject(audit.Report(catalog, traces), Formatting.Indented));
        return catalog.GeneratedFailures == 0 ? result : 1;
    }
    if (args[0] == "scan")
    {
        using var reader = new JsonTextReader(lines);
        var catalog = new BattleCatalog(JObject.Load(reader));
        using var output = new JsonTextWriter(Console.Out) { Formatting = Formatting.Indented, CloseOutput = false };
        JsonSerializer.CreateDefault().Serialize(output, catalog.Report(args.ElementAtOrDefault(2)));
        return 0;
    }
    if (args[0] is "solve" or "coverage")
    {
        var data = JObject.Parse(lines.ReadToEnd());
        if (data["rules"] is not JObject || data["blue"] is not JObject || data["red"] is not JObject)
            throw new InvalidDataException("独立战斗配置需要 rules、blue 和 red");
        var scenario = new BattleScenario(data);
        if (args[0] == "coverage")
        {
            foreach (var (character, cost, missing, coverage) in scenario.Coverage())
            {
                string order = string.Join(" → ", coverage.Order.Select(m => $"#{m.Actor}@{m.Cell}"));
                Console.WriteLine($"角色 {character}，基础消耗 {cost} SP，开局缺 {missing} SP，覆盖 {coverage.Targets.Length} 人 [{string.Join(",", coverage.Targets)}]，{order}");
            }
            return 0;
        }
        if (data["pack"] != null) throw new InvalidDataException("角色章节配置仅用于 bench 离线评测");
        var battle = scenario.Encounter();
        var metrics = new SearchMetrics();
        var trial = FormationTrials.Solve(battle, metrics: metrics);
        var plan = trial?.Plan;
        if (plan == null) throw new InvalidOperationException("已支持的行动组合中未找到胜局");
        var final = BattleSequence.VerifyVictory(battle, plan.Orders, trial!.CriticalSeed);
        Console.Error.WriteLine($"已推演 {metrics.Expansions} 次我方行动组合（含复测），我方行动 {plan.Orders.Length} 回合");
        Console.WriteLine(JsonConvert.SerializeObject(scenario.Plan(plan, final)));
        return 0;
    }
    return Replay(args[0], lines, Console.Out);
}
catch (Exception error)
{
    Console.Error.WriteLine("推演失败 · " + error.Message);
    return 1;
}

static int Replay(string commandName, TextReader lines, TextWriter output, BattleAudit? audit = null)
{
    JObject Next()
    {
        return JObject.Parse(lines.ReadLine() ?? throw new InvalidDataException("回合记录不完整"));
    }
    JToken Read(string kind, int turn)
    {
        var row = Next();
        if ((string?)row["kind"] != kind || (int?)row["turn"] != turn)
            throw new InvalidDataException($"需要第 {turn} 回合的 {kind} 记录");
        return row["data"]!;
    }
    var session = Read("session", 0);
    if ((int?)session["schema"] != 2)
        throw new NotSupportedException("仅支持格式 2 的战斗采样");
    var start = Read("before", 1);
    if ((string?)start["engine"] != "V2" || (bool?)start["blue"] != true)
        throw new NotSupportedException("仅支持 V2 我方先手");
    var ready = Read("ready", 1);
    if (commandName == "export")
    {
        var data = BattleScenario.Extract(session, start, ready).Export();
        output.WriteLine(data.ToString(Formatting.Indented));
        return 0;
    }
    if (commandName is "verify-battle" or "diff")
    {
        var initial = BattleScenario.Extract(session, start, ready);
        var encounter = initial.ReadPreparation(1).Build();
        static Placement[] Order(JToken board, Board state)
        {
            var blue = board["blue"]!;
            var units = blue["units"]!.ToDictionary(u => (int)u["id"]!);
            var dead = state.Units.Where(u => u.Hp == 0).Select(u => u.Id).ToHashSet();
            return blue["order"]!.Values<int>().Where(id => !dead.Contains(id)).Select(id =>
            {
                var u = units[id];
                bool cast = (int)u["action"]! == (int)u["costume"]!;
                int command = (int)u["action"]!;
                if (!cast && command is not (0 or -1))
                    throw new NotSupportedException("仅支持普攻、击退或当前服装技能");
                return new Placement(id, (int)u["cell"]!, cast, (int)u["burst"]!, command == 0);
            }).ToArray();
        }
        var state = BattleSequence.Initial(encounter);
        int actions = 0, hits = 0, turn = 0;
        while (true)
        {
            turn++;
            var before = turn == 1 ? start : Read("before", turn);
            var current = turn == 1 ? ready : Read("ready", turn);
            Equal("行动方", turn % 2 == 1, (bool)before["blue"]!);
            var order = turn % 2 == 1 ? Order(before["board"]!, state) : null;
            var prediction = BattleSequence.Advance(encounter, state, turn, order);
            if (audit != null && turn > 1 && order != null)
                audit.CompareRecorded(BattleScenario.Extract(session, before, current), turn, order, prediction);
            bool partial = commandName == "diff";
            bool displayed = CheckTurn(turn, prediction, Next, partialTrace: partial ? lines : null);
            actions += prediction.Steps.Length;
            hits += prediction.Hits.Length;
            state = prediction.Final;
            if (partial)
            {
                output.WriteLine($"回合 {turn} 逻辑一致，行动 {prediction.Steps.Length} 次，伤害 {prediction.Hits.Length} 次，双方 SP {state.BlueSp}/{state.RedSp}");
                if (!displayed || lines.Peek() < 0)
                {
                    output.WriteLine($"已核对 {turn} 个单方回合的逻辑结算，未验证表现。末回合预测胜利 {prediction.Won}");
                    return 0;
                }
            }
            if (prediction.Won) break;
        }
        if (lines.ReadLine() != null) throw new InvalidDataException("胜利后仍有采样记录");
        output.WriteLine($"整场通过，共 {turn} 个单方回合，{actions} 次行动，{hits} 次伤害");
        return 0;
    }
    var input = OpeningReader.Read(ready);
    var result = Simulator.Resolve(input);
    if (commandName == "predict")
    {
        output.WriteLine(JsonConvert.SerializeObject(result));
        return 0;
    }

    CheckTurn(1, new Turn(result.Steps, result.Hits, result.Final, false), Next, result);
    output.WriteLine($"第 {start["group"]} 组第 {start["stage"]} 关首回合通过，{result.Steps.Length} 次行动，{result.Hits.Length} 次伤害，其中持续伤害 {result.Hits.Count(h => h.Dot)} 次");
    return 0;
}

static void Equal<T>(string label, T predicted, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(predicted, actual))
        throw new InvalidDataException($"{label} 不符，预测 {predicted}，实际 {actual}");
}

static bool CheckTurn(int turn, Turn prediction, Func<JObject> next, Resolution? opening = null, TextReader? partialTrace = null)
{
    int action = 0, hit = 0;
    bool calculated = false;
    string location = "开始";
    try
    {
        return Compare();
    }
    catch (InvalidDataException error)
    {
        throw new InvalidDataException($"回合 {turn} · {location} · {error.Message}", error);
    }

    bool Compare()
    {
        while (true)
        {
            if (calculated && partialTrace?.Peek() < 0) return false;
            var row = next();
            Equal("回合", turn, (int)row["turn"]!);
            var data = row["data"]!;
            switch ((string)row["kind"]!)
            {
                case "damage" when calculated && (string?)data["phase"] == "display": break;
                case "damage" when !calculated && (string?)data["phase"] == "logic":
                    location = $"伤害 {hit + 1}";
                    if (hit >= prediction.Hits.Length) throw new InvalidDataException($"多出伤害 {data["actor"]} → {data["target"]}，伤害值 {data["value"]}");
                    var h = prediction.Hits[hit++];
                    location = BattleDiff.Position(h);
                    Equal("所属行动", h.Action, h.Dot ? action : action + 1);
                    BattleDiff.CheckDamage(h, data);
                    break;
                case "action" when !calculated:
                    if (action >= prediction.Steps.Length) throw new InvalidDataException($"回合 {turn} 多出行动");
                    var s = prediction.Steps[action++];
                    location = $"行动 {action} · 角色 {s.Actor}";
                    Equal("行动序号", action, (int)data["index"]!);
                    Equal("行动者", s.Actor, (int)data["actor"]!);
                    Equal("目标", string.Join(",", s.Targets), string.Join(",", data["targets"]!.Values<int>()));
                    Equal("蓝方 SP", s.Board.BlueSp, (int)data["blueSp"]!);
                    Equal("红方 SP", s.Board.RedSp, (int)data["redSp"]!);
                    CheckUnits(s.Board, data["units"]!, false);
                    break;
                case "calculated" when !calculated:
                    location = "回合末";
                    Equal("行动数", prediction.Steps.Length, action);
                    Equal("伤害数", prediction.Hits.Length, hit);
                    var b = data["board"]!;
                    Equal("胜负", prediction.Won ? "BRT_BLUE_WIN" : "BRT_NONE", (string)b["result"]!);
                    Equal("蓝方 SP", prediction.Final.BlueSp, (int)b["blue"]!["sp"]!);
                    Equal("红方 SP", prediction.Final.RedSp, (int)b["red"]!["sp"]!);
                    foreach (var u in b["red"]!["units"]!)
                        if (prediction.RedActions.TryGetValue((int)u["id"]!, out int actionId))
                            Equal($"敌方 {u["id"]} 预约服装", actionId, (int)u["action"]!);
                    CheckUnits(prediction.Final, b["blue"]!["units"]!.Concat(b["red"]!["units"]!), true, opening == null);
                    CheckEvents(prediction.Hits, data);
                    if (opening != null)
                    {
                        CheckSkillTurns(opening.Final, b["blue"]!);
                        return false;
                    }
                    CheckSkillTurns(prediction.Final, b["blue"]!);
                    CheckSkillTurns(prediction.Final, b["red"]!);
                    calculated = true;
                    break;
                case "displayed" when calculated: return true;
                default: throw new InvalidDataException($"回合 {turn} 记录顺序异常");
            }
        }
    }
}

static void CheckUnits(Board board, IEnumerable<JToken> actual, bool final, bool checkStacks = false)
{
    var units = actual.ToDictionary(u => (int)u["id"]!);
    Equal("角色数", board.Units.Length, units.Count);
    foreach (var fighter in board.Units)
    {
        var u = units[fighter.Id];
        if (final && fighter.Hp > 0)
        {
            var stats = u["stats"]!;
            Equal($"角色 {fighter.Id} 的属性伤害与抗性", (fighter.ElementDamage, fighter.Resistance),
                ((double)stats["CST_ELEMENT_DAMAGE"]!, (double)stats["CST_ELEMENT_RESISTANCE"]!));
            Equal($"角色 {fighter.Id} 的物攻、魔攻、物防、魔防",
                (fighter.Physical, fighter.Magic, fighter.Defense, fighter.MagicDefense),
                ((double)stats["CST_PHYSICALDAMAGE"]!, (double)stats["CST_MAGICDAMAGE"]!,
                    (double)stats["CST_PHYSICALDEFENSE"]!, (double)stats["CST_MAGICDEFENSE"]!));
        }
        Equal($"角色 {fighter.Id} 的格号、HP、连锁", (fighter.Cell, fighter.Hp, fighter.Chain),
            ((int)u["cell"]!, (long)u["hp"]!, (int)u["chain"]!));
        var effects = board.Buffs.Where(b => b.Target == fighter.Id).ToArray();
        var buffs = u["buffs"]!.ToArray();
        Equal($"角色 {fighter.Id} 效果数", effects.Length, buffs.Length);
        for (int i = 0; i < buffs.Length; i++)
        {
            var b = buffs[i];
            var effect = effects[i];
            Equal("效果号", effect.Effect.Id, (int)(final ? b["id"]! : b));
            if (checkStacks) Equal("效果层数", effect.Stacks, (int?)b["effectiveStacks"] ?? (int)b["stacks"]!);
            if (final)
            {
                BattleDiff.CheckEffect(effect, b);
            }
        }
    }
}

static void CheckSkillTurns(Board result, JToken blue)
{
    foreach (var u in blue["units"]!)
    {
        int id = (int)u["id"]!;
        var turns = (JObject)u["skillTurns"]!;
        var used = result.SkillTurns.Where(p => p.Key.Actor == id).ToArray();
        Equal($"角色 {id} 技能数", used.Length, turns.Count);
        foreach (var item in used)
        {
            string key = item.Key.Costume.ToString();
            Equal($"角色 {id} 服装 {key} 技能回合", item.Value, (int)turns[key]!);
            if (u["cooldownReductions"] is JObject reductions)
                Equal($"角色 {id} 服装 {key} 冷却缩减", result.CooldownReductions.GetValueOrDefault(item.Key), (int?)reductions[key] ?? 0);
        }
    }
}

static void CheckEvents(Hit[] hits, JToken data)
{
    // 事件字典无序，独立检查效果号和段号。调用先后顺序由 damage 记录验证。
    var counts = hits.CountBy(h => (h.Action, h.Actor, h.Target, h.Effect, h.Repeat, h.Dot, h.Counter, h.Value)).ToDictionary();
    foreach (var e in data["events"]!)
    {
        string type = (string)e["type"]!;
        if (!type.EndsWith("_DAMAGE", StringComparison.Ordinal)) continue;
        var key = ((int)e["action"]!, (int)e["actor"]!, (int)e["target"]!, (int)e["buff"]!,
            (int)e["hit"]!, type == "BAET_DOT_DAMAGE", type == "BAET_WOUNDED_DAMAGE", (long)e["value"]!);
        if (type is not ("BAET_DAMAGE" or "BAET_DOT_DAMAGE" or "BAET_WOUNDED_DAMAGE") || (bool)e["critical"]! ||
            !counts.ContainsKey(key) || --counts[key] < 0)
            throw new InvalidDataException($"伤害事件不符 {type} {key}");
    }
    if (counts.Values.Any(n => n != 0)) throw new InvalidDataException($"缺少伤害事件 {counts.First(p => p.Value != 0).Key}");
}
