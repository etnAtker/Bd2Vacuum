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
        var field = GameFieldManager.ὥὤὫὥὫὦὩὮὬὬὬ;
        var timer = Singleton<TimerManager>.m_Instance;
        var packId = pack.ὦὧὠὣὭὩὧὨὡὨὣ;
        if (packId <= 0 || pack.ὯὪὡὭὤὫὯὥὫὧὪ?.Id != packId || ὩὣὦὮὡὬὦὮὦὭὢ.ὦὪὦὠὭὣὦὯὩὬὩ(packId) == null ||
            timer == null || !timer.m_bInitialized || field == null || field.ὡὧὬὡὢὩὤὧὤὥὦ == null ||
            field.ὡὧὬὡὢὩὤὧὤὥὦ.PackId != packId || field.ὨὢὧὩὧὥὣὯὮὣὭ == null) return null;
        var now = MapServerMilliseconds(timer);
        if (now <= 0) return null;
        var state = new MapResourceState
        {
            PackId = packId, MapId = field.ὡὧὬὡὢὩὤὧὤὥὦ.Id,
            FieldVisible = Visible<GameFieldDefaultUI>() != null,
            SummaryReady = ὮὭὦὡὫὬὪὣὧὠὤ.ὡὥὢὥὨὭὮὩὫὯὬ
        };
        var packs = new List<MapResourcePack>();
        foreach (var row in ὣὡὣὦὢὧὠὩὩὮὨ.ὤὠὪὣὥὭὡὨὢὠὣ)
        {
            if (row.PackHide == 1 || ὩὣὦὮὡὬὦὮὦὭὢ.ὦὪὦὠὭὣὦὯὩὬὩ(row.Id) == null) continue;
            var tab = (Define_PackType)row.PackType switch
            {
                Define_PackType.PackStory => PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.Story,
                Define_PackType.PackMasterStory => PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.MasterStory,
                Define_PackType.PackChar => PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.Character,
                // 游戏比较整秒截止时间。直接读活动日程，避免触发 TimerManager.Now 的校时回调。
                Define_PackType.PackEvent when row.UseSchedule != 1 ||
                    ὣὧὥὨὪὨὤὥὦὤὨ.ὬὪὩὥὩὪὠὣὢὥὣ(Define_EventType.EventPack, row.Id)?.EndDate / 1000 * 1000 >= now
                    => PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.Event,
                _ => PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.Recently
            };
            if (tab == PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ.Recently) continue;
            var item = new MapResourcePack
            {
                PackId = row.Id, DisplayNumber = row.PackDisplayNumber, Tab = (int)tab,
                Name = row.PackNameTextId > 0 ? ὨὧὣὮὢὬὣὩὯὦὩ.ὩὠὢὩὣὡὡὢὭὯὪ(row.PackNameTextId) : ""
            };
            // 周奖励页的怪物汇总不等于可以召集的奖励怪数量。
            if (state.SummaryReady && ὮὭὦὡὫὬὪὣὧὠὤ.ὯὩὩὢὦὥὠὯὩὪὭ(row.Id, out var summary))
            {
                item.Boxes = summary.ὥὭὮὩὦὧὫὩὧὥὤ.ὨὦὦὮὧὠὠὣὧὠὧ;
                item.Monsters = summary.ὨὬὦὤὪὡὦὣὨὩὦ.ὡὬὪὯὫὪὦὩὧὯὮ;
            }
            packs.Add(item);
        }
        state.Packs = packs.ToArray();
        var list = Visible<PackListUI>();
        if (list != null)
        {
            state.PackTab = (int)(PackListUI.ὩὮὨὡὯὢὩὯὩὪὡ)Field(list, "ὣὪὠὬὦὡὮὡὮὮὡ")!;
            var data = (PackListScrollGroupData)Field(list, "_packListScrollGroupData")!;
            state.ListedPacks = data.GetPackListData()?.Select(row => row.Id).ToArray() ?? Array.Empty<int>();
            state.PacksHorizontal = ((LoopScrollRect)Field(list, "_scrollRect")!).ὥὡὭὨὤὮὦὩὤὪὯ;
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
            if (Field(info, "ὫὤὩὪὣὤὤὥὢὦὢ") is PackTable pack && Field(info, "ὯὫὪὡὯὡὮὤὮὨὤ") is List<ItemDBInfo> rewards &&
                rewards.Count > 0 && Field(info, "_objPackTouchRewardButton") is GameObject reward && IsVisible(reward))
                yield return new KeyValuePair<string, GameObject>($"map.dock:{pack.Id}:{rewards.Count}", reward);
            yield break;
        }
        var list = Visible<PackListUI>();
        if (list != null)
        {
            var tabs = (IndexedToggleTabGroupComponent)Field(list, "_tabGroupComponent")!;
            foreach (var tab in tabs.ὡὧὥὤὥὫὮὭὥὫὢ)
                if (tab != null && tab.gameObject.activeInHierarchy)
                    yield return new KeyValuePair<string, GameObject>("map.tab:" + tab.ὧὦὩὨὮὡὢὣὣὣὢ, tab.gameObject);
            var tabScroll = tabs.ὦὤὭὩὯὢὮὫὤὨὥ;
            if (tabScroll != null && tabScroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.tabs", tabScroll.gameObject);
            var scroll = (LoopScrollRect)Field(list, "_scrollRect")!;
            if (scroll != null && scroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.list", scroll.gameObject);
            foreach (var slot in list.GetComponentsInChildren<PackListLoopScrollItem>())
            {
                var row = slot.ὥὦὩὪὮὡὨὮὪὥὪ;
                if (row == null || Field(slot, "_objPackIcon") is not GameObject icon || !IsVisible(icon) ||
                    ὩὣὦὮὡὬὦὮὦὭὢ.ὦὪὦὠὭὣὦὯὩὬὩ(row.Id) == null) continue;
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
