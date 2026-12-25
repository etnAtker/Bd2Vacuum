using Newtonsoft.Json.Linq;

internal static class BattleTrace
{
    private sealed record Hit(int Action, int Actor, int Target, long Value, bool Critical);

    // 事件字典没有时间顺序，按完整伤害键和出现次数核对。
    private static Hit ReadHit(JToken row) => new((int)row["action"]!, (int)row["actor"]!, (int)row["target"]!,
        (long)row["value"]!, (bool)row["critical"]!);

    private static IEnumerable<Hit> Hits(JToken events) => events.Where(e =>
        ((string)e["type"]!).EndsWith("_DAMAGE", StringComparison.Ordinal)).Select(ReadHit).Where(h => h.Value > 0);

    internal static void Check(string file)
    {
        int turn = 0, count = 0, actions = 0;
        JToken? calculated = null;
        var logic = new List<Hit>();
        var display = new List<Hit>();
        using var lines = File.ReadLines(file).GetEnumerator();
        if (!lines.MoveNext() || JObject.Parse(lines.Current) is not { } first ||
            (string?)first["kind"] != "session" || (int?)first["data"]?["schema"] is not (1 or 2))
            throw new InvalidDataException("缺少版本 1 或 2 采样头");
        var needsReady = false;
        while (lines.MoveNext())
        {
            var row = JObject.Parse(lines.Current);
            var data = row["data"]!;
            var kind = (string)row["kind"]!;
            int next = (int)row["turn"]!;
            if (turn != 0 && next != turn) throw new InvalidDataException($"第 {turn} 回合未结束");
            if (needsReady && kind is not ("ready" or "damage")) throw new InvalidDataException("缺少行动前盘面");
            switch (kind)
            {
                case "before" when turn == 0 && next > 0:
                    if ((string?)data["engine"] != "V2") throw new InvalidDataException("仅支持 V2 战斗");
                    turn = next;
                    needsReady = (int?)first["data"]?["schema"] == 2;
                    actions = 0;
                    logic.Clear();
                    display.Clear();
                    Console.Write($"第 {data["group"]} 组第 {data["stage"]} 关第 {turn} 回合");
                    break;
                case "ready" when needsReady && data["board"] is JObject:
                    needsReady = false;
                    break;
                case "action" when turn > 0 && calculated == null:
                    actions++;
                    break;
                case "damage" when turn > 0:
                    if ((string?)data["phase"] != (calculated == null ? "logic" : "display"))
                        throw new InvalidDataException("伤害阶段与结算顺序不符");
                    if ((long)data["value"]! > 0) (calculated == null ? logic : display).Add(ReadHit(data));
                    break;
                case "calculated" when turn > 0 && calculated == null:
                    calculated = data;
                    break;
                case "displayed" when calculated != null:
                    var events = (JArray)calculated["events"]!;
                    var expected = Hits(events).ToArray();
                    var remaining = Hits(data["remaining"]!).ToArray();
                    Console.WriteLine($"，{actions} 次行动，{events.Count} 条事件，正伤害 {expected.Length} 条，表现 {display.Count} 条，剩余 {remaining.Length} 条");
                    Compare(expected, logic, "逻辑");
                    Compare(expected, display.Concat(remaining), "表现及剩余");
                    CompareBoards(calculated["board"]!, data["board"]!);
                    turn = 0;
                    calculated = null;
                    count++;
                    break;
                default: throw new InvalidDataException("采样记录顺序异常 " + kind);
            }
        }
        if (count == 0 || turn != 0) throw new InvalidDataException("采样为空或末回合未结束");
    }

    private static void Compare(IEnumerable<Hit> expected, IEnumerable<Hit> actual, string phase)
    {
        var counts = expected.CountBy(h => h).ToDictionary();
        foreach (var hit in actual)
            if (!counts.ContainsKey(hit) || --counts[hit] < 0)
                throw new InvalidDataException($"{phase}多出伤害 {hit}");
        foreach (var (hit, count) in counts)
            if (count > 0) throw new InvalidDataException($"{phase}缺少伤害 {hit} × {count}");
    }

    private static void CompareBoards(JToken logic, JToken display)
    {
        void Diff(string name, JToken? a, JToken? b)
        {
            if (!JToken.DeepEquals(a, b)) Console.WriteLine($"  {name} 差异，逻辑 {a}，表现 {b}");
        }
        Diff("胜负", logic["result"], display["result"]);
        foreach (string side in new[] { "blue", "red" })
        {
            Diff(side + " SP", logic[side]!["sp"], display[side]!["sp"]);
            var a = logic[side]!["units"]!.ToDictionary(u => (int)u["id"]!);
            var b = display[side]!["units"]!.ToDictionary(u => (int)u["id"]!);
            foreach (var id in a.Keys.Union(b.Keys))
                foreach (var key in new[] { "hp", "cell" })
                    Diff($"{side} #{id} {key}", a.GetValueOrDefault(id)?[key], b.GetValueOrDefault(id)?[key]);
        }
    }
}
