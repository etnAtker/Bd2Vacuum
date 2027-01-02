using gamfs;
using gamfs.Thread;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;
using UnityEngine.UI;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private MapResourceState? ReadMapResource()
    {
        var pack = Singleton<PackManager>.m_Instance;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        var timer = Singleton<TimerManager>.m_Instance;
        var packId = pack.ὯὠὪὩὥὨὣὫὫὫὩ;
        if (packId <= 0 || pack.ὮὤὯὡὯὤὥὤὧὯὤ?.Id != packId || ὡὦὥὮὣὦὦὢὥὠὣ.ὮὡὠὫὮὣὢὭὤὪὭ(packId) == null ||
            timer == null || !timer.m_bInitialized || field == null || field.ὧὠὡὣὤὯὤὯὧὨὭ == null ||
            field.ὧὠὡὣὤὯὤὯὧὨὭ.PackId != packId || field.ὥὥὬὫὪὫὫὭὮὭὤ == null) return null;
        var now = MapServerMilliseconds(timer);
        if (now <= 0) return null;
        var state = new MapResourceState
        {
            PackId = packId, MapId = field.ὧὠὡὣὤὯὤὯὧὨὭ.Id,
            FieldVisible = Visible<GameFieldDefaultUI>() != null,
            Expelling = Singleton<FieldEncountManager>.m_Instance?.ὯὭὩὥὯὥὥὠὡὡὪ == true,
            SummaryReady = ὪὫὭὩὮὢὦὨὬὣὢ.ὮὥὮὧὢὥὫὬὬὭὢ
        };
        var packs = new List<MapResourcePack>();
        foreach (var row in ὥὫὥὧὣὮὭὠὤὢὮ.ὥὩὭὥὫὫὧὭὩὢὮ)
        {
            if (row.PackHide == 1 || ὡὦὥὮὣὦὦὢὥὠὣ.ὮὡὠὫὮὣὢὭὤὪὭ(row.Id) == null) continue;
            var tab = (Define_PackType)row.PackType switch
            {
                Define_PackType.PackStory => PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.Story,
                Define_PackType.PackMasterStory => PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.MasterStory,
                Define_PackType.PackChar => PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.Character,
                // 游戏比较整秒截止时间。直接读活动日程，避免触发 TimerManager.Now 的校时回调。
                Define_PackType.PackEvent when row.UseSchedule != 1 ||
                    ὥὭὢὮὮὢὧὩὪὠὣ.ὯὦὯὡὪὦὩὣὤὯὫ(Define_EventType.EventPack, row.Id)?.EndDate / 1000 * 1000 >= now
                    => PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.Event,
                _ => PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.Recently
            };
            if (tab == PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ.Recently) continue;
            var item = new MapResourcePack
            {
                PackId = row.Id, DisplayNumber = row.PackDisplayNumber, Tab = (int)tab,
                Name = row.PackNameTextId > 0 ? ὧὩὯὫὢὡὡὤὭὢὦ.ὤὩὬὫὠὥὪὮὯὡὦ(row.PackNameTextId) : ""
            };
            // 周奖励页的怪物汇总不等于可以召集的奖励怪数量。
            if (state.SummaryReady && ὪὫὭὩὮὢὦὨὬὣὢ.ὡὢὯὡὩὭὬὭὢὯὩ(row.Id, out var summary))
            {
                item.Boxes = summary.ὮὬὤὥὫὬὡὫὥὦὨ.ὡὩὤὧὧὯὤὧὪὢὢ;
                item.Monsters = summary.ὡὦὯὣὯὪὯὭὡὨὬ.ὯὭὩὪὦὩὣὦὯὣὯ;
            }
            packs.Add(item);
        }
        state.Packs = packs.ToArray();
        var list = Visible<PackListUI>();
        if (list != null)
        {
            state.PackTab = (int)(PackListUI.ὤὬὣὫὪὭὦὭὬὠὣ)Field(list, "ὠὨὠὪὨὩὯὮὭὪὧ")!;
            var data = (PackListScrollGroupData)Field(list, "_packListScrollGroupData")!;
            state.ListedPacks = data.GetPackListData()?.Select(row => row.Id).ToArray() ?? Array.Empty<int>();
            state.PacksHorizontal = ((LoopScrollRect)Field(list, "_scrollRect")!).ὦὪὨὤὤὧὡὢὨὤὢ;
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
            if (Field(info, "ὧὣὧὠὠὤὭὢὢὦὩ") is PackTable pack && Field(info, "ὠὬὫὦὧὠὠὡὣὭὭ") is List<ItemDBInfo> rewards &&
                rewards.Count > 0 && Field(info, "_objPackTouchRewardButton") is GameObject reward && IsVisible(reward))
                yield return new KeyValuePair<string, GameObject>($"map.dock:{pack.Id}:{rewards.Count}", reward);
            yield break;
        }
        var list = Visible<PackListUI>();
        if (list != null)
        {
            var tabs = (IndexedToggleTabGroupComponent)Field(list, "_tabGroupComponent")!;
            foreach (var tab in tabs.ὫὯὮὨὦὧὦὯὧὦὠ)
                if (tab != null && tab.gameObject.activeInHierarchy)
                    yield return new KeyValuePair<string, GameObject>("map.tab:" + tab.ὭὢὠὤὤὯὯὧὭὦὮ, tab.gameObject);
            var tabScroll = tabs.ὥὨὮὨὢὯὤὭὩὯὨ;
            if (tabScroll != null && tabScroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.tabs", tabScroll.gameObject);
            var scroll = (LoopScrollRect)Field(list, "_scrollRect")!;
            if (scroll != null && scroll.isActiveAndEnabled)
                yield return new KeyValuePair<string, GameObject>("map.packs.list", scroll.gameObject);
            foreach (var slot in list.GetComponentsInChildren<PackListLoopScrollItem>())
            {
                var row = slot.ὡὩὫὫὭὫὧὩὤὭὭ;
                if (row == null || Field(slot, "_objPackIcon") is not GameObject icon || !IsVisible(icon) ||
                    ὡὦὥὮὣὦὦὢὥὠὣ.ὮὡὠὫὮὣὢὭὤὪὭ(row.Id) == null) continue;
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
