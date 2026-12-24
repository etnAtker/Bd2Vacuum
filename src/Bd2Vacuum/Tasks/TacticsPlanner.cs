using Newtonsoft.Json;

namespace Bd2Vacuum;

internal sealed record TacticsMove(string Name, int Cell, string Action, string? Costume, bool Pet, int Burst);
internal sealed record TacticsSource(string Title, string Url);
internal sealed record TacticsGuide(int Group, TacticsSource Source, TacticsMove[][][] Stages)
{
    public string Date { get; private set; } = "";
    public IEnumerable<int> StageNumbers => Enumerable.Range(1, Stages.Length);
    public static readonly TacticsGuide[] All = Load();

    private static TacticsGuide[] Load()
    {
        var assembly = typeof(TacticsGuide).Assembly;
        return assembly.GetManifestResourceNames().Where(n => n.StartsWith("Tactics.", StringComparison.Ordinal))
            .Select(name =>
            {
                using var stream = new StreamReader(assembly.GetManifestResourceStream(name)!);
                var guide = JsonConvert.DeserializeObject<TacticsGuide>(stream.ReadToEnd())
                    ?? throw new InvalidDataException("战术教材攻略为空");
                guide.Date = name.Split('.')[1];
                return guide;
            }).ToArray();
    }
}

internal sealed record TacticsCostume(int Id, string Name)
{
    public static TacticsCostume? Only(IEnumerable<int> skillIds, Func<int, string> lookup)
    {
        int only = 0;
        foreach (int id in skillIds)
        {
            if (id <= 0 || only != 0 && id != only) return null;
            only = id;
        }
        return only == 0 ? null : new(only, lookup(only));
    }
}

internal sealed record TacticsUnit(int Id, string Name, int Cell, int Action, string? Costume, int Burst, bool Pet,
    TacticsCostume? OnlyCostume = null);
internal sealed class TacticsState
{
    public int Group { get; set; }
    public int Stage { get; set; }
    public int Turn { get; set; }
    public int Sp { get; set; }
    public int Selected { get; set; }
    public bool Board { get; set; }
    public bool Popup { get; set; }
    public bool Ready { get; set; }
    public bool Sorting { get; set; }
    public bool Auto { get; set; }
    public bool AutoSkill { get; set; }
    public bool AutoBurst { get; set; }
    public int[] Cleared { get; set; } = [];
    public TacticsUnit[] Units { get; set; } = [];
    public TacticsGuide? Guide => TacticsGuide.All.SingleOrDefault(g => g.Group == Group);
}

internal sealed record TacticsStep(string Target, string Message, Func<TacticsState, bool> Confirm,
    string? Destination = null);

internal static class TacticsPlanner
{
    public static TacticsStep Plan(TacticsState state, TacticsMove[] moves, bool useOnlyCostume = true)
    {
        var units = state.Units;
        var live = moves.Where(m => m.Action != "dead").ToArray();
        TacticsUnit? Match(TacticsMove m) => units.SingleOrDefault(u => m.Pet ? u.Pet : u.Name == m.Name && !u.Pet);
        if (units.Length != live.Length || live.Any(m => Match(m) == null))
            throw new InvalidOperationException("阵容与攻略不符，当前为 " + string.Join("、", units.Select(u => u.Name)));

        TacticsStep ToggleOrder() => new("order", state.Sorting ? "关闭顺序调整" : "打开顺序调整",
            s => s.Sorting != state.Sorting);
        foreach (var move in live)
        {
            var unit = Match(move)!;
            if (unit.Cell == move.Cell) continue;
            if (state.Sorting) return ToggleOrder();
            return new("cell:" + unit.Cell, $"{unit.Name} 移至格 {move.Cell + 1}",
                s => s.Units.Any(u => u.Id == unit.Id && u.Cell == move.Cell), "cell:" + move.Cell);
        }
        for (int i = 0; i < live.Length; i++)
        {
            var unit = Match(live[i])!;
            if (units[i].Id == unit.Id) continue;
            if (!state.Sorting) return ToggleOrder();
            int slot = i;
            return new("slot:" + unit.Id, $"{unit.Name} 调至第 {i + 1} 位",
                s => s.Units.ElementAtOrDefault(slot)?.Id == unit.Id, "slot:" + units[i].Id);
        }
        if (state.Sorting) return ToggleOrder();
        // 先切回普攻、击退或降低爆发，腾出 SP 后再分配技能。
        foreach (var move in live.OrderBy(m => m.Action == "skills" && Match(m)!.Burst <= m.Burst ? 1 : 0))
        {
            var unit = Match(move)!;
            var substitute = useOnlyCostume && move is { Action: "skills", Pet: false } &&
                unit.OnlyCostume is { } only && only.Name != move.Costume ? only : null;
            bool Matches(TacticsUnit u) => move.Action switch
            {
                "repel" => u.Action == -1,
                "damage" => u.Action == 0,
                "skills" when substitute != null => u.Action == substitute.Id,
                "skills" => u.Action > 0 && (move.Pet || u.Costume == move.Costume),
                _ => false
            };
            if (Matches(unit) && (unit.Action <= 0 || unit.Burst == move.Burst)) continue;
            if (state.Selected != unit.Id)
                return new("cell:" + unit.Cell, "选择" + unit.Name, s => s.Selected == unit.Id);
            if (!Matches(unit))
            {
                if (substitute != null)
                    return new($"skillId:{unit.Id}:{substitute.Id}",
                        $"{unit.Name} · {move.Costume} → {substitute.Name}（唯一服装）",
                        s => s.Units.Any(u => u.Id == unit.Id && Matches(u)));
                var label = move.Action == "damage" ? "普攻" : move.Action == "repel" ? "击退" : move.Costume ?? "召唤物技能";
                return new(move.Action + ":" + unit.Id + ":" + move.Costume, $"{unit.Name} · {label}",
                    s => s.Units.Any(u => u.Id == unit.Id && Matches(u)));
            }
            int delta = Math.Sign(move.Burst - unit.Burst);
            return new((delta > 0 ? "plus:" : "minus:") + unit.Id, $"{unit.Name} 爆发 {unit.Burst + delta} 级",
                s => s.Units.Any(u => u.Id == unit.Id && u.Action == unit.Action && u.Burst == unit.Burst + delta));
        }
        return new("start", "提交本回合", s => s.Ready && s.Turn > state.Turn);
    }
}
