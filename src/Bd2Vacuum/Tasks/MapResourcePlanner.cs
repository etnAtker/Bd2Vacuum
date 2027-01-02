namespace Bd2Vacuum;

public sealed class MapResourceSettings
{
    public int[] PackOrder { get; set; } = [];
    public int[] DisabledPacks { get; set; } = [];
    public bool ContinueOverwhelmAfterAbsorb { get; set; }

    public void Validate()
    {
        if (!Valid(PackOrder) || !Valid(DisabledPacks))
            throw new InvalidDataException("章节编号必须为正整数且不能重复");

        static bool Valid(int[]? ids) => ids != null && ids.All(id => id > 0) && ids.Distinct().Count() == ids.Length;
    }

    public IEnumerable<MapResourcePack> Ordered(IEnumerable<MapResourcePack> packs)
    {
        int Rank(MapResourcePack pack)
        {
            var index = Array.IndexOf(PackOrder, pack.PackId);
            return index < 0 ? int.MaxValue : index;
        }
        return packs.OrderBy(Rank).ThenBy(pack => pack.PackId);
    }
}

public sealed class MapResourcePlanner(MapResourceState state, bool continueOverwhelmAfterAbsorb = false)
{
    public const int Overwhelm = 3, Absorb = 4, Research = 6, Stealth = 17, Summon = 20;
    // 只看已知的每日次数，角色在本章受限、缺少天赋药或未读到吸取天赋都不能证明次数耗尽。
    public bool StopAfterChapter { get; } = !continueOverwhelmAfterAbsorb &&
        Budget(state, Absorb) is { Limit: > 0, Remaining: 0 };

    public static string Label(int kind) => kind switch
    {
        Overwhelm => "制伏", Absorb => "吸取", Research => "探查", Stealth => "潜行", Summon => "召集",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static (int Remaining, int Limit) Budget(MapResourceState state, int kind)
    {
        int total = 0, remaining = 0;
        foreach (var group in state.Skills.Where(s => s.Kind == kind).GroupBy(s => s.GroupId))
        {
            int limit = group.Max(s => s.Limit);
            total += limit;
            remaining += Math.Max(0, limit - group.Max(s => s.Used));
        }
        return (remaining, total);
    }

    public static MapTalent? Select(MapResourceState state, int kind, int reservedCost = 0)
    {
        var candidates = state.Skills.Where(s => s.Kind == kind && s.Available &&
            (long)s.Cost + reservedCost <= state.Catalyst && (kind is Research or Stealth || s.Used < s.Limit));
        var ordered = kind is Overwhelm or Absorb or Summon
            ? candidates.OrderBy(s => s.Level).ThenBy(s => s.Exp >= s.NeedExp).ThenByDescending(s => s.Exp)
            : candidates.OrderByDescending(s => s.Level);
        return ordered.ThenBy(s => s.CharacterId).FirstOrDefault();
    }

    // 进章后角色禁用状态可能改变。只为吸取和制伏进章，汇总未知时保留核对机会。
    public bool MayCollect(MapResourcePack pack)
    {
        if (StopAfterChapter) return false;
        bool Has(int kind) => state.Skills.Any(s => s.Kind == kind && s.Used < s.Limit && s.Cost <= state.Catalyst &&
            (kind != Absorb || state.ResearchActive || state.Skills.Any(t => t.Kind == Research && (long)t.Cost + s.Cost <= state.Catalyst)));
        return (pack.Boxes != 0 && Has(Absorb)) || (pack.Monsters != 0 && Has(Overwhelm));
    }

    public MapTalent? NextSkill(MapResourceRow row)
    {
        if (row.IsHuntingGround) return null;
        bool here = row.MapId == state.MapId;
        if ((here ? state.ActiveOverwhelm > 0 : row.Overwhelm != 0) && Select(state, Overwhelm) is { } overwhelm)
            return overwhelm;
        if (row.Normal + row.Hidden > 0)
        {
            if (state.ResearchActive)
            {
                if (Select(state, Absorb) is { } absorb) return absorb;
            }
            else if (Select(state, Research) is { } research && Select(state, Absorb, research.Cost) != null)
                return research;
        }
        // 只为已确认的奖励怪跨图。抵达后以实际激活的目标为准。
        return (here ? state.ActiveSummon : row.Summon) > 0 ? Select(state, Summon) : null;
    }
}
