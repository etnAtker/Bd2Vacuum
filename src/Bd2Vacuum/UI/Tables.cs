using UnityEngine;
using Columns = (int X, string Title)[];

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private const int RowHeight = 26;
    private static readonly Columns LocationColumns = [(0, "当前章节"), (244, "所在地图"), (474, "天赋药")];
    private static readonly Columns TalentColumns = [(0, "天赋"), (244, "剩余"), (336, "上限"), (428, "可用角色 ID")];
    private static readonly Columns ResourceColumns = [(0, "本章剩余资源"), (244, "普通"), (336, "隐藏"), (428, "制伏"), (520, "召集")];
    private static readonly Columns ChapterColumns = [(0, "章节优先级"), (428, "资源剩余"), (520, "怪物剩余")];
    private static readonly Columns QuestColumns = [(0, "章节 ID"), (110, "难度"), (200, "当前任务"), (332, "任务状态"), (496, "页面选中")];
    private static readonly Columns BattleColumns = [(0, "战斗状态"), (204, "战斗方式"), (408, "结算结果")];
    private static readonly Columns TurnColumns = [(0, "出手顺序"), (204, "站位"), (348, "行动")];
    private static readonly Columns CollectionColumns = [(0, "已点亮"), (204, "缺少"), (408, "装备栏")];
    private static readonly Columns EstimateColumns = [(0, "制造预估"), (204, "件数"), (408, "批次")];
    private static readonly Columns MaterialColumns = [(0, "材料名称"), (228, "期望"), (356, "分位"), (484, "持有")];
    private static readonly Columns EquipmentColumns = [(0, "装备"), (244, "普通"), (336, "高级"), (428, "顶级"), (520, "传说")];
    private static readonly Columns FishingColumns = [(0, "钓场"), (204, "阶段"), (408, "鱼篓")];
    private static readonly Columns CatchColumns = [(0, "已抛竿"), (204, "钓获"), (408, "售出")];
    private static readonly Columns FishColumns = [(0, "最近渔获"), (268, "距离"), (440, "剩余时间")];
    private static readonly Columns AimColumns = [(0, "抛竿蓄力"), (306, "暴击区")];

    private bool RowVisible(float y) => Event.current.type == EventType.Repaint && y + RowHeight > scroll.y && y < scroll.y + View;

    private void Cell(float y, Columns columns, int index, string? value, Color color, int size = 15)
    {
        int left = columns[index].X, right = index + 1 < columns.Length ? columns[index + 1].X : Body;
        Text(left + 9, y + (RowHeight - 30) / 2f, right - left - 18,
            string.IsNullOrEmpty(value) ? "—" : value, color, size, index > 0);
    }

    private void Header(ref float y, Columns columns, string? firstTitle = null)
    {
        if (RowVisible(y))
        {
            Fill(new(0, y, Body, RowHeight), Raised);
            for (int i = 0; i < columns.Length; i++)
                Cell(y, columns, i, i == 0 ? firstTitle ?? columns[i].Title : columns[i].Title, i == 0 ? Accent : Ink, 14);
        }
        y += RowHeight;
    }

    private void TurnRow(ref float y, int index, string name, int cell, string action, int burst)
    {
        if (!RowVisible(y)) { y += RowHeight; return; }
        if (burst > 0) action += $" · 爆发 {burst}";
        Row(ref y, TurnColumns, Ink, $"{index + 1}    {name}", $"第 {cell / 4 + 1} 行 {cell % 4 + 1} 列", action);
    }

    private void Row(ref float y, Columns columns, Color color, params string?[] values)
    {
        if (RowVisible(y))
        {
            Fill(new(0, y, Body, RowHeight - 1), Surface);
            if (color == Accent) Fill(new(0, y, 3, RowHeight - 1), Accent);
            for (int i = 0; i < columns.Length; i++) Cell(y, columns, i, values[i], color);
        }
        y += RowHeight;
    }
}
