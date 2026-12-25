using UnityEngine;
using static Bd2Vacuum.MapResourcePlanner;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private static readonly string[] Grades = ["N", "R", "SR", "UR"];
    private static readonly string[] Qualities = ["普通", "高级", "顶级", "传说"];
    private string startHint = "";
    private EquipmentCollectionPlan? plan;
    private EquipmentCostEstimate? costs;
    private (string[] Cells, Color Color)[] equipmentRows = [];
    private readonly Dictionary<(int, int), long> held = new();
    private bool materials;
    private static readonly string[] TestKeys = ["Escape", "Enter", "Space", "Tab"];
    private string? confirmTest;

    private void RefreshPanel(GameFrame frame)
    {
        startHint = runner.Running || frame.Loading || frame.Blocked || selected == TaskKind.BattleSolver
            ? "" : routine.CheckStart(frame) ?? "";
        if (tab == 4) reader.InspectControls(routine, frame);
        if (tab != 0 || selected != TaskKind.EquipmentCollection) return;
        if (frame.EquipmentCollection is not { } collection || frame.EquipmentCrafting is not { } crafting)
        {
            plan = null; costs = null; estimate.Dispose(); return;
        }
        var options = applied.EquipmentCollection;
        var current = plan = EquipmentCollectionPlanner.Create(collection, crafting, options);
        var rows = collection.Entries.Where(e => options.Includes(e.Grade)).GroupBy(e => e.GroupId);
        var highlight = runner.Running ? runner.Status?.State : null;
        equipmentRows = rows.Select(group =>
        {
            var first = group.First();
            var recipe = crafting.Recipes.FirstOrDefault(r => r.EquipmentIds.Contains(first.EquipmentId));
            string Mark(int q) => group.Any(e => e.Quality == q && e.Collected) ? "已得" :
                options.Includes(first.Grade, q) ? "缺少" : "跳过";
            return (new[] { $"{Grades[first.Grade - 1]}  {first.Name}", Mark(0), Mark(1), Mark(2), Mark(3) },
                recipe != null && highlight == "recipe:" + recipe.Id ? Accent : Ink);
        }).ToArray();
        held.Clear();
        foreach (var r in crafting.Recipes)
            foreach (var item in r.Materials) held[(item.Type, item.Id)] = item.Owned;
        held[(12, 0)] = crafting.Catalyst;
        if (!current.Complete && (crafting.CharacterId == null || crafting.TalentLevel == null ||
            current.CandidateRecipes.Any(r => !r.CatalystCost.HasValue))) return;
        var key = string.Join(",", current.Missing.Select(e => e.EquipmentId)) + "/" +
            string.Join(",", current.CandidateRecipes.Select(r => $"{r.Id}:{r.CatalystCost}"));
        costs = estimate.Get(key, token => EquipmentCostEstimator.Estimate(current,
            new EquipmentBatchPolicy(options.AllowedExtraCraftPercent), options.EstimatePercentile, token));
    }

    private void Dashboard(ref float y)
    {
        Text(2, y, 116, TaskName(selected), Accent, 20);
        if (routine is BattleSolverRoutine solver && latest != null) { SolverPanel(ref y, solver, latest); return; }
        y += 32;
        if (latest == null) return;
        if (latest.Loading || latest.Blocked) Line(ref y, latest.Loading ? "游戏加载中" : "游戏界面暂不可操作", Alert);
        else if (runner.Status is { } last && startHint.Length > 0 && startHint != last.Message)
            Line(ref y, startHint, Muted, 15);
        if (selected == TaskKind.Tactics)
        {
            if (latest.Tactics is not { Guide: { } guide } state) return;
            int count = guide.Stages.Length;
            int cleared = guide.StageNumbers.Count(state.Cleared.Contains);
            Line(ref y, $"第 {guide.Group} 组 · 攻略 {guide.Date} · 已通关 {cleared}/{count}", Ink);
            foreach (int i in guide.StageNumbers)
            {
                int x = (i - 1) % 3 * 202;
                bool done = state.Cleared.Contains(i);
                var label = done ? "已通关" : state.Stage == i ? "当前关卡" : "待挑战";
                Fill(new(x, y, 194, 38), Raised);
                Text(x, y + 6, 194, $"第 {i} 关 · {label}", done || state.Stage == i ? Accent : Ink, 15, true);
                if (i % 3 == 0 || i == count) y += 46;
            }
            if (state.Turn > 0)
            {
                var detail = state.Ready ? $"SP {state.Sp}" : "战斗中";
                Line(ref y, $"第 {state.Stage} 关 · 第 {state.Turn} 回合 · {detail}", Ink);
                if (state.Units.Length > 0)
                {
                    Header(ref y, TurnColumns);
                    for (int i = 0; i < state.Units.Length; i++)
                    {
                        var u = state.Units[i];
                        string action = u.Action switch { -1 => "击退", 0 => "普攻", _ => u.Costume ?? "召唤物技能" };
                        TurnRow(ref y, i, u.Name, u.Cell, action, u.Burst);
                    }
                    y += 8;
                }
            }
            if (Button(0, y, Body, $"攻略出处 · {guide.Source.Title} ↗")) Application.OpenURL(guide.Source.Url);
            y += 42;
            return;
        }
        if (selected == TaskKind.MainStory)
        {
            var q = latest.Quest;
            if (q == null) return;
            Header(ref y, QuestColumns);
            Row(ref y, QuestColumns, Ink, q.PackId.ToString(), q.Difficulty.ToString(), q.Id?.ToString(),
                q.Complete ? "已完成" : q.Kind, latest.QuicklyQuest?.SelectedQuestId?.ToString());
            if (latest.QuicklyQuest is { Objective.Length: > 0 } quest) Line(ref y, quest.Objective, Muted);
            string[] names = ["定位", "探索", "剧情", "战斗", "结算", "返回", "领取"];
            int current = runner.Status?.State switch
            {
                "locate" => 0, "exploration" => 1, "story" => 2, "battle-entry" or "battle" => 3,
                "settlement" => 4, "returning" => 5, "reward" => 6, _ => -1
            };
            y += 16;
            for (int i = 0; i < names.Length; i++)
            {
                Fill(new(i * 88, y, 80, 4), i == current ? Accent : Raised);
                Text(i * 88, y + 8, 80, names[i], i == current ? Accent : Muted, 16, true);
            }
            y += 60;
            var b = latest.Battle;
            bool solving = applied.MainStory.UseBattleSolver;
            string mode = solving ? "战斗求解 · 自动提交" : "自动战斗";
            string status = b?.Playing != true ? "未在战斗" :
                b.Auto ? "战斗中" : !solving ? "自动战斗已关" :
                latest.Tactics is { Turn: > 0 } turn ? $"第 {turn.Turn} 回合" : "战斗中";
            Header(ref y, BattleColumns);
            Row(ref y, BattleColumns, Ink, status, mode, b?.Result);
        }
        if (selected == TaskKind.EquipmentCollection)
        {
            if (plan == null || latest.EquipmentCrafting is not { } craft) return;
            Header(ref y, CollectionColumns);
            Row(ref y, CollectionColumns, Ink, $"{plan.Collected} / {plan.Total}", plan.Missing.Count.ToString(),
                $"{craft.EquipmentCount} / {craft.EquipmentCapacity}");
            y += 6;
            if (costs is { } c)
            {
                Header(ref y, EstimateColumns);
                Row(ref y, EstimateColumns, Ink, "期望", c.ExpectedCrafts.ToString("N1"), c.ExpectedBatches.ToString("N1"));
                Row(ref y, EstimateColumns, Ink, $"{applied.EquipmentCollection.EstimatePercentile}% 分位",
                    c.CraftsQuantile.ToString("N0"), c.BatchesQuantile.ToString("N0"));
                Line(ref y, $"预计多制造 {c.ExtraCraftPercent:F1}%    批次减少 {c.ReducedBatchPercent:F1}%", Muted, 14);
                if (Button(0, y, Body, materials ? "收起材料" : "查看材料")) materials = !materials;
                y += 34;
                if (materials)
                {
                    Header(ref y, MaterialColumns);
                    foreach (var item in c.Materials)
                    {
                        if (RowVisible(y))
                        {
                            held.TryGetValue((item.Type, item.Id), out var have);
                            Fill(new(0, y, Body, RowHeight - 1), Surface);
                            Cell(y, MaterialColumns, 0, item.Name, Ink);
                            Cell(y, MaterialColumns, 1, item.Expected.ToString("N1"), have < item.Expected ? Alert : Ink);
                            Cell(y, MaterialColumns, 2, item.Quantile.ToString("N0"), have < item.Quantile ? Alert : Ink);
                            Cell(y, MaterialColumns, 3, have.ToString("N0"), have < item.Quantile ? Alert : Ink);
                        }
                        y += RowHeight;
                    }
                    y += 6;
                }
            }
            else if (craft.CharacterId != null) Line(ref y, "等待制造预估", Muted);
            Header(ref y, EquipmentColumns);
            foreach (var row in equipmentRows) Row(ref y, EquipmentColumns, row.Color, row.Cells);
        }
        if (selected == TaskKind.MapResource && latest.MapResource is { } map)
        {
            var options = applied.MapResource;
            var chapter = map.Packs.FirstOrDefault(p => p.PackId == map.PackId)?.Label ?? $"章节 ID  {map.PackId}";
            Header(ref y, LocationColumns);
            Row(ref y, LocationColumns, Ink, chapter, map.Maps.FirstOrDefault(m => m.MapId == map.MapId)?.Name, map.Catalyst.ToString("N0"));
            y += 6;
            Header(ref y, TalentColumns);
            foreach (var kind in new[] { Overwhelm, Absorb, Summon })
            {
                var b = Budget(map, kind);
                Row(ref y, TalentColumns, Ink, Label(kind), b.Remaining.ToString(), b.Limit.ToString(), Select(map, kind)?.CharacterId.ToString());
            }
            y += 6;
            Header(ref y, ResourceColumns);
            foreach (var row in map.Maps)
            {
                static string Count(int count) => count < 0 ? "?" : count.ToString();
                Row(ref y, ResourceColumns, row.MapId == map.MapId ? Accent : Ink, row.Name, Count(row.Normal),
                    Count(row.Hidden), Count(row.Overwhelm), Count(row.Summon));
            }
            y += 6;
            Header(ref y, ChapterColumns);
            foreach (var p in options.Ordered(map.Packs).Where(p => !options.DisabledPacks.Contains(p.PackId)))
            {
                if (!RowVisible(y)) { y += RowHeight; continue; }
                Row(ref y, ChapterColumns, p.PackId == map.PackId ? Accent : Ink, p.Label,
                    p.Boxes?.ToString() ?? "?", p.Monsters?.ToString() ?? "?");
            }
        }
        if (selected == TaskKind.Fishing)
        {
            var options = applied.Fishing;
            if (options.AutoSell) Line(ref y, $"鱼篓达 {options.SellAtPercent}% 时卖出全部可售鱼，含已有的未锁定稀有鱼", Alert);
            if (latest.Fishing is not { } f) return;
            var stats = runner.Status as FishingStatus;
            Header(ref y, FishingColumns);
            Row(ref y, FishingColumns, Ink, f.AreaId.ToString(), f.Phase, $"{f.Count} / {f.Capacity}");
            Fill(new(0, y, Body, 6), Raised);
            if (f.Capacity > 0) Fill(new(0, y, Body * Mathf.Clamp01((float)f.Count / f.Capacity), 6), Accent);
            y += 14;
            Header(ref y, CatchColumns);
            Row(ref y, CatchColumns, Ink, $"{stats?.Casts ?? 0} 竿", $"{stats?.Catches ?? 0} 条", $"{stats?.Sold ?? 0} 条");
            y += 8;
            Header(ref y, FishColumns);
            Row(ref y, FishColumns, Ink, stats?.LastCatch, f.Distance, f.Seconds);
            y += 8;
            Header(ref y, AimColumns);
            Row(ref y, AimColumns, Ink, $"{options.ChargeMinPercent}～{options.ChargeMaxPercent}%",
                $"{options.WeakMinPercent}～{options.WeakMaxPercent}%");
        }
    }

    private void Diagnostics(ref float y)
    {
        if (latest == null) return;
        Line(ref y, $"游戏 MVID   {PluginInfo.GameMvid}", Muted, 14);
        Line(ref y, $"帧 {latest.Sequence}   {latest.Width} × {latest.Height}   输入模块绑定 {(input!.MouseBound ? "是" : "否")}   加载 {latest.Loading}   遮挡 {latest.Blocked}", Ink, 14);
        bool idle = !runner.Running && !testing;
        for (int i = 0; i < TestKeys.Length; i++)
        {
            string key = TestKeys[i];
            if (Button(i * 152, y, 145,
                confirmTest == key ? "确认 " + key : key, false, idle))
                Confirm(new() { Kind = "key", Key = key });
        }
        y += 39;
        foreach (var pair in latest.Ui)
        {
            string id = pair.Key;
            Text(0, y, 470, $"{id}    ({pair.Value.X:F0}, {pair.Value.Y:F0})", Ink, 14);
            if (Button(477, y, 125, confirmTest == id ? "确认点击" : "测试点击", false, idle && pair.Value.Clickable && id != "fishing.sale.confirm"))
                Confirm(new() { Kind = "click", Target = id });
            y += 34;
        }
        foreach (var name in latest.VisibleUi) Line(ref y, name, Muted, 14);
    }

    private void Confirm(GameAction action)
    {
        string? key = action.Target ?? action.Key;
        if (confirmTest == key) { confirmTest = null; request = () => Test(action); }
        else confirmTest = key;
    }
}
