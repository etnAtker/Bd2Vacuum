using System.Collections.ObjectModel;
using Bd2Vacuum.Protocol;
using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum.Gui;

public sealed class MapPackChoice(int id, string name, bool enabled) : ObservableObject
{
    public int Id { get; } = id;
    public string Name { get; } = name;
    private bool enabledValue = enabled;
    public bool Enabled { get => enabledValue; set => Set(ref enabledValue, value); }
}

public sealed class MapResourceDraft : ObservableObject
{
    public ObservableCollection<MapPackChoice> Chapters { get; } = [];
    public bool Empty => Chapters.Count == 0;
    private bool continueOverwhelmAfterAbsorb;
    public bool ContinueOverwhelmAfterAbsorb
    {
        get => continueOverwhelmAfterAbsorb;
        set => Set(ref continueOverwhelmAfterAbsorb, value);
    }

    public MapResourceDraft(MapResourceSettings saved)
    {
        ContinueOverwhelmAfterAbsorb = saved.ContinueOverwhelmAfterAbsorb;
        foreach (var id in saved.PackOrder.Union(saved.DisabledPacks))
            Chapters.Add(new(id, $"章节 ID {id}", !saved.DisabledPacks.Contains(id)));
    }

    public void LoadChapters(MapResourcePack[] packs)
    {
        bool wasEmpty = Empty;
        foreach (var pack in packs.OrderBy(p => p.PackId))
        {
            var current = Chapters.FirstOrDefault(row => row.Id == pack.PackId);
            var title = MapResourcePanelModel.Title(pack);
            if (current == null) Chapters.Add(new(pack.PackId, title, true));
            else if (current.Name != title) Chapters[Chapters.IndexOf(current)] = new(current.Id, title, current.Enabled);
        }
        if (Empty != wasEmpty) Notify(nameof(Empty));
    }

    public void SetAll(bool enabled)
    {
        foreach (var chapter in Chapters) chapter.Enabled = enabled;
    }

    public void InsertAt(MapPackChoice choice, int gap)
    {
        int index = Chapters.IndexOf(choice);
        if (index < 0 || gap < 0 || gap > Chapters.Count) return;
        int target = gap > index ? gap - 1 : gap;
        if (index != target) Chapters.Move(index, target);
    }

    public MapResourceSettings Build()
    {
        var result = new MapResourceSettings
        {
            ContinueOverwhelmAfterAbsorb = ContinueOverwhelmAfterAbsorb,
            PackOrder = Chapters.Select(row => row.Id).ToArray(),
            DisabledPacks = Chapters.Where(row => !row.Enabled).Select(row => row.Id).ToArray()
        };
        result.Validate();
        return result;
    }
}

public sealed record ResourceMapItem(string Name, string Normal, string Hidden, string Summon, string Overwhelm, string State);
public sealed record ResourcePackItem(string Name, string Boxes, string Monsters, string State);

public sealed class MapResourcePanelModel(MapResourceSettings saved, MapResourceDraft draft) : RoutinePanelModel
{
    private MapResourceSettings settings = saved;
    private MapResourceState? current;
    private string summary = "等待地图数据", status = "", absorb = "—", summon = "—", overwhelm = "—", supplies = "";
    public string Summary { get => summary; private set => Set(ref summary, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public string AbsorbBudget { get => absorb; private set => Set(ref absorb, value); }
    public string SummonBudget { get => summon; private set => Set(ref summon, value); }
    public string OverwhelmBudget { get => overwhelm; private set => Set(ref overwhelm, value); }
    public string Supplies { get => supplies; private set => Set(ref supplies, value); }
    public ObservableCollection<ResourceMapItem> Maps { get; } = [];
    public ObservableCollection<ResourcePackItem> Packs { get; } = [];

    internal static string Title(MapResourcePack pack)
    {
        var category = pack.Tab switch { 2 => "大师", 3 => "主线", 4 => "角色", 7 => "活动", _ => "章节" };
        var number = pack.Tab is 2 or 3 or 4 && pack.DisplayNumber > 0 ? $" {pack.DisplayNumber}" : "";
        return $"{category}{number} · {pack.Name}";
    }

    public void Apply(MapResourceSettings value)
    {
        settings = value;
        Refresh();
    }
    public override void UpdateStatus(RoutineStatus? value) => Status = value?.Message ?? "";
    public override void UpdateObservation(Observation? observation)
    {
        current = observation?.MapResource;
        if (current != null) draft.LoadChapters(current.Packs);
        Refresh();
    }
    private void Refresh()
    {
        if (current is not { } state)
        {
            Summary = "等待地图数据";
            Supplies = "";
            AbsorbBudget = SummonBudget = OverwhelmBudget = "—";
            Maps.Clear(); Packs.Clear();
            return;
        }
        string Counts(int kind)
        {
            var (remaining, limit) = Budget(state, kind);
            return limit > 0 ? $"{remaining} / {limit}" : "—";
        }
        static string Count(int? value) => value is >= 0 ? value.ToString()! : "—";
        var planner = new MapResourcePlanner(state, settings.ContinueOverwhelmAfterAbsorb);
        var pack = state.Packs.FirstOrDefault(p => p.PackId == state.PackId);
        Summary = pack == null ? $"当前章节 {state.PackId}" : Title(pack);
        AbsorbBudget = Counts(Absorb);
        SummonBudget = Counts(Summon);
        OverwhelmBudget = Counts(Overwhelm);
        var research = state.ResearchActive ? "生效中" : Select(state, Research) == null ? "不可用" : "可用";
        var currentMap = state.Maps.FirstOrDefault(m => m.MapId == state.MapId);
        var station = state.PortalAffordable && state.WaypointCost is >= 0 && currentMap?.HasWaypoint == true;
        var travel = currentMap?.IsHuntingGround == true ? "离开狩猎图" : station ? "固定传送阵" : "普通寻路";
        var fee = station && state.WaypointCost > 0 ? $"    ·    传送费 {state.WaypointCost} 金币" : "";
        Supplies = $"天赋药 {state.Catalyst:N0}    ·    探查{research}    ·    优先{travel}{fee}";
        var rows = state.Maps.Where(m => m.MapId == state.MapId || m.Normal + m.Hidden > 0 || m.Summon != 0 || m.Overwhelm != 0);
        Sync(Maps, rows.Select(m =>
        {
            bool here = m.MapId == state.MapId;
            return new ResourceMapItem(string.IsNullOrEmpty(m.Name) ? $"地图 {m.MapId}" : m.Name, Count(m.Normal),
                Count(m.Hidden), Count(here ? state.ActiveSummon : m.Summon), Count(here ? state.ActiveOverwhelm : m.Overwhelm),
                m.IsHuntingGround ? (here ? "离开狩猎图" : "跳过狩猎图") :
                here ? "所在地图" : planner.NextSkill(m) != null ? "待核对" : "跳过");
        }));
        Sync(Packs, settings.Ordered(state.Packs).Select(p => new ResourcePackItem(Title(p), Count(p.Boxes), Count(p.Monsters),
            settings.DisabledPacks.Contains(p.PackId) ? "已禁用" : p.PackId == state.PackId ? "当前章节" :
            planner.MayCollect(p) ? "待核对" : "跳过")));
    }

    private static void Sync<T>(ObservableCollection<T> items, IEnumerable<T> rows)
    {
        int index = 0;
        foreach (var row in rows)
        {
            if (index >= items.Count) items.Add(row);
            else if (!Equals(items[index], row)) items[index] = row;
            index++;
        }
        while (items.Count > index) items.RemoveAt(index);
    }
}
