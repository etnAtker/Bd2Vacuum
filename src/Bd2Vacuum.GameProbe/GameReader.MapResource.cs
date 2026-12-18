using System;
using System.Collections.Generic;
using System.Linq;
using Bd2Vacuum.Protocol;
using gamfs;
using gamfs.Thread;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;
using UnityEngine.UI;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private MapResourceState? ReadMapResource()
    {
        var pack = Singleton<PackManager>.m_Instance;
        var field = GameFieldManager.ὯὥὣὭὮὡὯὠὨὭὦ;
        var timer = Singleton<TimerManager>.m_Instance;
        var packId = pack.ὬὣὧὪὥὡὨὮὣὫὬ;
        if (packId <= 0 || pack.ὣὨὦὠὪὪὧὣὯὮὥ?.Id != packId || ὪὮὣὫὮὮὣὩὥὯὠ.ὧὥὯὨὯὫὯὠὥὣὤ(packId) == null ||
            timer == null || !timer.m_bInitialized || field == null || field.ὮὮὧὧὩὤὯὥὢὦὤ == null ||
            field.ὮὮὧὧὩὤὯὥὢὦὤ.PackId != packId || field.ὭὩὩὯὠὪὯὢὯὬὬ == null) return null;
        var now = MapServerMilliseconds(timer);
        if (now <= 0) return null;
        var state = new MapResourceState
        {
            PackId = packId, MapId = field.ὮὮὧὧὩὤὯὥὢὦὤ.Id,
            FieldVisible = Visible<GameFieldDefaultUI>() != null,
            SummaryReady = ὥὯὣὠὥὮὫὨὤὬὨ.ὫὫὨὥὨὣὦὤὬὧὫ
        };
        var packs = new List<MapResourcePack>();
        foreach (var row in ὤὪὬὫὩὤὬὮὦὧὠ.ὫὫὭὥὧὢὧὫὩὭὫ)
        {
            if (row.PackHide == 1 || ὪὮὣὫὮὮὣὩὥὯὠ.ὧὥὯὨὯὫὯὠὥὣὤ(row.Id) == null) continue;
            var tab = (Define_PackType)row.PackType switch
            {
                Define_PackType.PackStory => PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.Story,
                Define_PackType.PackMasterStory => PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.MasterStory,
                Define_PackType.PackChar => PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.Character,
                // 游戏比较整秒截止时间。直接读活动日程，避免触发 TimerManager.Now 的校时回调。
                Define_PackType.PackEvent when row.UseSchedule != 1 ||
                    ὩὧὤὣὢὧὪὩὧὥὨ.ὨὥὪὭὮὢὤὧὯὤὭ(Define_EventType.EventPack, row.Id)?.EndDate / 1000 * 1000 >= now
                    => PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.Event,
                _ => PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.Recently
            };
            if (tab == PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ.Recently) continue;
            var item = new MapResourcePack
            {
                PackId = row.Id, DisplayNumber = row.PackDisplayNumber, Tab = (int)tab,
                Name = row.PackNameTextId > 0 ? ὢὦὢὥὣὭὤὩὯὬὨ.ὣὪὡὢὥὭὨὥὪὭὩ(row.PackNameTextId) : ""
            };
            // 周奖励页的怪物汇总不等于可以召集的奖励怪数量。
            if (state.SummaryReady && ὥὯὣὠὥὮὫὨὤὬὨ.ὧὨὠὩὠὩὠὬὡὪὠ(row.Id, out var summary))
            {
                item.Boxes = summary.ὮὮὬὠὥὧὯὦὯὦὬ.ὥὦὪὫὪὧὧὧὨὦὧ;
                item.Monsters = summary.ὦὮὣὠὡὭὥὥὢὦὮ.ὢὦὦὣὣὪὡὡὥὢὢ;
            }
            packs.Add(item);
        }
        state.Packs = packs.ToArray();
        var list = Visible<PackListUI>();
        if (list != null)
        {
            state.PackTab = (int)(PackListUI.ὯὭὣὡὧὡὬὥὦὨὯ)Field(list, "ὢὤὮὯὦὠὫὦὣὧὩ")!;
            var data = (PackListScrollGroupData)Field(list, "_packListScrollGroupData")!;
            state.ListedPacks = data.GetPackListData()?.Select(row => row.Id).ToArray() ?? Array.Empty<int>();
            state.PacksHorizontal = ((LoopScrollRect)Field(list, "_scrollRect")!).ὬὤὮὬὯὥὮὧὮὧὧ;
        }
        ReadTalents(state, now);
        ReadMapObjects(state, now);
        ReadTravel(state);
        return state;
    }

    private IEnumerable<KeyValuePair<string, GameObject>> MapControls()
    {
        var info = Visible<PackInfoUI>();
        if (info != null)
        {
            if (Field(info, "ὨὤὥὤὣὨὢὮὮὡὤ") is PackTable pack && Field(info, "ὧὢὤὯὬὢὨὫὡὢὢ") is List<ItemDBInfo> rewards &&
                rewards.Count > 0 && Field(info, "_objPackTouchRewardButton") is GameObject reward && IsVisible(reward))
                yield return new KeyValuePair<string, GameObject>($"map.dock:{pack.Id}:{rewards.Count}", reward);
            yield break;
        }
        var list = Visible<PackListUI>();
        if (list != null)
        {
            var tabs = (IndexedToggleTabGroupComponent)Field(list, "_tabGroupComponent")!;
            foreach (var tab in tabs.ὢὩὥὣὠὯὦὨὪὣὡ)
                if (tab != null && tab.gameObject.activeInHierarchy)
                    yield return new KeyValuePair<string, GameObject>("map.tab:" + tab.ὣὦὠὭὠὢὤὠὧὡὥ, tab.gameObject);
            var tabScroll = tabs.ὣὫὫὭὢὡὫὮὧὦὪ;
            if (tabScroll != null && tabScroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.tabs", tabScroll.gameObject);
            var scroll = (LoopScrollRect)Field(list, "_scrollRect")!;
            if (scroll != null && scroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.list", scroll.gameObject);
            foreach (var slot in list.GetComponentsInChildren<PackListLoopScrollItem>())
            {
                var row = slot.ὢὦὭὤὮὤὦὨὥὬὨ;
                if (row == null || Field(slot, "_objPackIcon") is not GameObject icon || !IsVisible(icon) ||
                    ὪὮὣὫὮὮὣὩὥὯὠ.ὧὥὯὨὯὫὯὠὥὣὤ(row.Id) == null) continue;
                yield return new KeyValuePair<string, GameObject>("map.pack:" + row.Id, icon);
            }
            if (Field(list, "_objBackButton") is GameObject close)
                yield return new KeyValuePair<string, GameObject>("map.packs.close", close);
            yield break;
        }
        var field = Visible<GameFieldDefaultUI>();
        if (field != null && Field(field, "_buttonPackList") is Button packs)
            yield return new KeyValuePair<string, GameObject>("map.packs", packs.gameObject);
        foreach (var pair in TravelControls()) yield return pair;
        foreach (var pair in TalentControls()) yield return pair;
    }
}
