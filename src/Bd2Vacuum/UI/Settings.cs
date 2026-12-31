using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private int packDrag;
    private void CommonSettings(ref float y)
    {
        if (!host.Development)
            draft.AutoCheckUpdates = Switch(ref y, "自动检查更新", draft.AutoCheckUpdates);
        Text(2, y, 470, host.UpdateStatus, Muted, 14);
        if (Button(481, y, 129, "检查更新", false, host.CanCheck)) host.Check();
        y += 38;
        var s = draft.Execution;
        Number(ref y, "窗口不透明度（%）", draft.WindowOpacity,
            static (a, n) => a.WindowOpacity = n, AppSettings.MinOpacity, 100, 5);
        hidden = Switch(ref y, "隐藏状态条（本次游戏）", hidden, false);
        ShortcutSettings(ref y);
        Line(ref y, "执行参数", Accent, 15);
        Number(ref y, "连续稳定观测次数", s.StableFrames, static (a, n) => a.Execution.StableFrames = n, 1);
        Number(ref y, "动作确认超时（毫秒）", s.ConfirmationTimeoutMs,
            static (a, n) => a.Execution.ConfirmationTimeoutMs = n, 1, int.MaxValue, 100);
        Number(ref y, "输入按住时间（毫秒）", s.HoldMs, static (a, n) => a.Execution.HoldMs = n, 30, 2000, 10);
        draft.WriteLog = Switch(ref y, "保存任务与输入日志", draft.WriteLog);
        Line(ref y, "便利性功能", Accent, 15);
        draft.MuteOnFocusLoss = Switch(ref y, "游戏失焦时静音", draft.MuteOnFocusLoss);
        draft.RightClickBack = Switch(ref y, "右键返回", draft.RightClickBack);
        draft.CounselingHint = Switch(ref y, "谈心答案提示", draft.CounselingHint);
        draft.CollectibleHighlight = Switch(ref y, "高亮未收集的一次性调查点", draft.CollectibleHighlight);
    }

    private void TaskSettings(ref float y)
    {
        if (selected == TaskKind.BattleSolver)
        {
            var options = draft.Solver;
            Number(ref y, "搜索时限（秒）", options.Seconds, static (a, n) => a.Solver.Seconds = n, 1, 300, 5);
            options.Reposition = Switch(ref y, "允许调整站位", options.Reposition);
            options.Reorder = Switch(ref y, "允许调整出手顺序", options.Reorder);
            options.Burst = Switch(ref y, "允许使用爆发", options.Burst);
            Number(ref y, "重新挑战次数（0 关闭）", options.RetryLimit, static (a, n) => a.Solver.RetryLimit = n, 0, 99, 1);
            if (!options.Reposition || !options.Reorder) Line(ref y, "仅搜索本回合击杀", Muted);
            return;
        }
        if (selected == TaskKind.EquipmentCollection) { EquipmentOptions(ref y); return; }
        if (selected == TaskKind.MapResource) { MapOptions(ref y); return; }
        if (selected == TaskKind.Fishing)
        {
            var f = draft.Fishing;
            f.AutoSell = Switch(ref y, "自动出售", f.AutoSell);
            if (f.AutoSell) Line(ref y, "出售范围包括已有的未锁定稀有鱼", Alert);
            Number(ref y, "鱼篓出售阈值（%）", f.SellAtPercent, static (a, n) => a.Fishing.SellAtPercent = n, 1, 100);
            Number(ref y, "抛竿上限（0 不限）", f.MaxCasts, static (a, n) => a.Fishing.MaxCasts = n);
            Number(ref y, "抛竿蓄力下限（%）", f.ChargeMinPercent, static (a, n) => a.Fishing.ChargeMinPercent = n, 0, 99);
            Number(ref y, "抛竿蓄力上限（%）", f.ChargeMaxPercent, static (a, n) => a.Fishing.ChargeMaxPercent = n, 1, 100);
            Number(ref y, "暴击区下限（%）", f.WeakMinPercent, static (a, n) => a.Fishing.WeakMinPercent = n, 0, 99);
            Number(ref y, "暴击区上限（%）", f.WeakMaxPercent, static (a, n) => a.Fishing.WeakMaxPercent = n, 1, 100);
            return;
        }
        if (selected == TaskKind.Tactics)
        {
            draft.TacticsUseOnlyCostume = Switch(ref y, "服装名不符时使用唯一技能", draft.TacticsUseOnlyCostume);
            return;
        }
        var s = draft.MainStory;
        s.UseBattleSolver = Switch(ref y, "使用战斗求解", s.UseBattleSolver);
        Line(ref y, "各阶段等待上限（秒）", Accent, 15);
        Number(ref y, "阶段定位", s.LocateTimeoutSeconds, static (a, n) => a.MainStory.LocateTimeoutSeconds = n, 1);
        Number(ref y, "快速探索", s.ExplorationTimeoutSeconds, static (a, n) => a.MainStory.ExplorationTimeoutSeconds = n, 1);
        Number(ref y, "剧情推进", s.StoryTimeoutSeconds, static (a, n) => a.MainStory.StoryTimeoutSeconds = n, 1);
        Number(ref y, "进入战斗", s.BattleEntryTimeoutSeconds, static (a, n) => a.MainStory.BattleEntryTimeoutSeconds = n, 1);
        Number(ref y, s.UseBattleSolver ? "整场战斗" : "自动战斗", s.BattleTimeoutSeconds, static (a, n) => a.MainStory.BattleTimeoutSeconds = n, 1);
        Number(ref y, "战斗结算", s.SettlementTimeoutSeconds, static (a, n) => a.MainStory.SettlementTimeoutSeconds = n, 1);
        Number(ref y, "返回探索", s.ReturnTimeoutSeconds, static (a, n) => a.MainStory.ReturnTimeoutSeconds = n, 1);
        Number(ref y, "领取奖励", s.RewardTimeoutSeconds, static (a, n) => a.MainStory.RewardTimeoutSeconds = n, 1);
    }

    private void EquipmentOptions(ref float y)
    {
        var s = draft.EquipmentCollection;
        float top = y;
        bool Grade(int col, int row, bool enabled)
        {
            if (!Button(92 + col * 130, top + 36 + row * 36, 122, enabled ? "已选" : "—", enabled)) return enabled;
            settingsChanged = true;
            return !enabled;
        }
        for (int i = 0; i < 4; i++)
        {
            Text(0, y + 36 + 36 * i, 90, Grades[i], Ink);
            Text(92 + 130 * i, y, 122, Qualities[i], Muted, 15, true);
        }
        s.IncludeNNormal = Grade(0, 0, s.IncludeNNormal);
        s.IncludeNAdvanced = Grade(1, 0, s.IncludeNAdvanced);
        s.IncludeNSuperior = Grade(2, 0, s.IncludeNSuperior);
        s.IncludeNLegendary = Grade(3, 0, s.IncludeNLegendary);
        s.IncludeRNormal = Grade(0, 1, s.IncludeRNormal);
        s.IncludeRAdvanced = Grade(1, 1, s.IncludeRAdvanced);
        s.IncludeRSuperior = Grade(2, 1, s.IncludeRSuperior);
        s.IncludeRLegendary = Grade(3, 1, s.IncludeRLegendary);
        s.IncludeSrNormal = Grade(0, 2, s.IncludeSrNormal);
        s.IncludeSrAdvanced = Grade(1, 2, s.IncludeSrAdvanced);
        s.IncludeSrSuperior = Grade(2, 2, s.IncludeSrSuperior);
        s.IncludeSrLegendary = Grade(3, 2, s.IncludeSrLegendary);
        s.IncludeUrNormal = Grade(0, 3, s.IncludeUrNormal);
        s.IncludeUrAdvanced = Grade(1, 3, s.IncludeUrAdvanced);
        s.IncludeUrSuperior = Grade(2, 3, s.IncludeUrSuperior);
        s.IncludeUrLegendary = Grade(3, 3, s.IncludeUrLegendary);
        y += 186;
        if (Button(0, y, Body, s.Order == EquipmentCraftOrder.LowGradeFirst ? "制造顺序   N → R → SR → UR" : "制造顺序   UR → SR → R → N"))
        {
            s.Order = s.Order == EquipmentCraftOrder.LowGradeFirst ? EquipmentCraftOrder.HighGradeFirst : EquipmentCraftOrder.LowGradeFirst;
            settingsChanged = true;
        }
        y += 38;
        Number(ref y, "制造件数上限（0 不限）", s.MaxCrafts, static (a, n) => a.EquipmentCollection.MaxCrafts = n);
        Number(ref y, "结果等待上限（秒）", s.ResultTimeoutSeconds,
            static (a, n) => a.EquipmentCollection.ResultTimeoutSeconds = n, 1);
        Number(ref y, "预估分位数（%）", s.EstimatePercentile,
            static (a, n) => a.EquipmentCollection.EstimatePercentile = n, 1, 99);
        Number(ref y, "允许期望增耗（%）", (int)Math.Round(s.AllowedExtraCraftPercent * 10),
            static (a, n) => a.EquipmentCollection.AllowedExtraCraftPercent = n / 10d, 0, 1000, 5, true);
    }

    private void MapOptions(ref float y)
    {
        var s = draft.MapResource;
        s.ContinueOverwhelmAfterAbsorb = Switch(ref y, "吸取耗尽后继续跨章制伏", s.ContinueOverwhelmAfterAbsorb);
        if (latest?.MapResource is not { Packs.Length: > 0 } map) { packDrag = 0; Line(ref y, "请进入章节地图", Muted); return; }
        var packs = s.Ordered(map.Packs).ToList();
        var disabled = new HashSet<int>(s.DisabledPacks);
        if (Button(0, y, 86, "全选")) disabled.ExceptWith(packs.Select(p => p.PackId));
        if (Button(92, y, 86, "全不选")) disabled.UnionWith(packs.Select(p => p.PackId));
        Text(194, y, 404, "拖动调整优先级", Muted, 14);
        y += 38;
        var e = Event.current;
        if (!Application.isFocused || e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) packDrag = 0;
        Header(ref y, ChapterColumns);
        const int step = 36;
        y += 4;
        var firstRow = new Rect(0, y - 2, Body, step);
        for (int i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            bool include = !disabled.Contains(pack.PackId);
            if (Button(0, y, 78, include ? "已选" : "跳过", include) && !disabled.Remove(pack.PackId)) disabled.Add(pack.PackId);
            var rect = new Rect(86, y, Body - 86, 32);
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition) &&
                e.mousePosition.y >= scroll.y && e.mousePosition.y < scroll.y + View)
            { packDrag = pack.PackId; e.Use(); }
            Fill(rect, packDrag == pack.PackId ? Raised : Surface);
            Text(100, y + 1, 320, $"≡    {pack.Label}", include ? Ink : Muted);
            Cell(y + 3, ChapterColumns, 1, pack.Boxes?.ToString() ?? "?", Muted);
            Cell(y + 3, ChapterColumns, 2, pack.Monsters?.ToString() ?? "?", Muted);
            y += step;
        }
        if (packDrag != 0)
        {
            int from = packs.FindIndex(p => p.PackId == packDrag);
            float local = e.mousePosition.y - scroll.y;
            int drop = local >= 0 && local < View ? DropTarget(from, packs.Count, firstRow) : -1;
            if (e.rawType == EventType.MouseUp && e.button == 0)
            {
                if (drop >= 0)
                {
                    ListReorder.Move(packs, from, drop);
                    s.PackOrder = packs.Select(p => p.PackId).Union(s.PackOrder).ToArray();
                    settingsChanged = true;
                }
                packDrag = 0;
                e.Use();
            }
            else if (e.type == EventType.MouseDrag) e.Use();
            else if (from < 0 || e.type == EventType.Repaint && !Input.GetMouseButton(0)) packDrag = 0;
        }
        if (!disabled.SetEquals(s.DisabledPacks))
        {
            s.DisabledPacks = disabled.ToArray();
            settingsChanged = true;
        }
    }

    private bool Switch(ref float y, string title, bool value, bool persist = true)
    {
        Text(2, y, 463, title, Ink);
        if (Button(481, y, 129, value ? "开启" : "关闭", value))
        {
            value = !value;
            if (persist) settingsChanged = true;
        }
        y += 38;
        return value;
    }
}
