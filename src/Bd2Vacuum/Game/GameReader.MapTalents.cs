using gamfs;
using gamfs.Thread;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;
using UnityEngine.UI;
using TalentKind = ὪὠὤὥὤὫὪὮὨὣὦ;
using TalentData = ὮὤὢὡὫὠὪὢὤὣὡ;
using TalentUsage = ὯὨὡὨὪὢὥὠὪὪὣ;
using PlayerData = ὡὦὥὮὣὦὦὢὥὠὣ;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private readonly Dictionary<int, (CharTable Row, TalentTable? Talent)> mapTalentRows = new Dictionary<int, (CharTable, TalentTable?)>();

    // TimerManager.Now() 会触发校时回调。仅取最近一次同步的时间和游戏计算的经过时长。
    private long MapServerMilliseconds(TimerManager timer)
    {
        var synced = (DateTime)Field(timer, "ὫὩὧὣὧὭὮὩὦὨὯ")!;
        return (synced - timer.UnixTimeStampToDateTime(0)).Ticks / TimeSpan.TicksPerMillisecond +
            (long)timer.LastServerUpdateTime();
    }

    private static bool IsMapTalent(TalentKind kind) => kind is TalentKind.FieldRewardResearch or
        TalentKind.FieldRewardAbsorb or TalentKind.FieldMonsterSummon or TalentKind.Overwhelm or TalentKind.Stealth;

    // 剩余秒数的访问器会调用 TimerManager.Now()，只读效果截止点。
    private static long StealthRemaining(TalentSkillManager manager, long now) =>
        manager.TryGetTalentSkillDurationData(TalentKind.Stealth, out var stealth)
            ? Math.Max(0, stealth.ὢὪὣὭὧὪὪὧὨὮὡ - now) : 0;

    // TalentExp 是累计值。快捷菜单用扣除较低等阶所需经验后的余额判断本阶是否已满。
    private static (int Exp, int NeedExp) ReadTalentExperience(int talentId, CharDBInfo character)
    {
        var level = character.TalentLevel;
        var exp = character.TalentExp;
        int? needExp = null;
        foreach (var growth in TalentData.ὠὩὨὠὢὫὨὨὭὣὩ(talentId))
        {
            if (growth.Id == level) needExp = growth.NeedExp;
            else if (level > 1 && growth.Id < level) exp -= growth.NeedExp;
        }
        return (exp, needExp ?? throw new InvalidOperationException($"缺少天赋 {talentId} 第 {level} 阶的成长数据"));
    }

    // 快捷菜单也用于 NPC 互动和快捷栏编辑，这些页面不能作为技能施放入口。
    private static bool IsSelfTalentMenu(QuickMenuUI menu) => menu.ὦὦὨὮὩὪὩὮὪὤὫ &&
        !menu.ὥὭὮὯὯὮὪὦὥὥὭ && menu.ὯὫὧὡὤὦὢὯὪὮὬ == null && menu.ὮὯὨὪὪὮὩὭὮὭὬ == null;

    private void ReadTalents(MapResourceState state, long now)
    {
        var characters = PlayerData.ὯὧὧὩὨὥὣὥὭὬὩ();
        var menu = Visible<QuickMenuUI>();
        if (menu != null && IsSelfTalentMenu(menu))
        {
            state.SkillsOpen = true;
            state.Busy |= menu.ὡὯὤὭὠὦὨὨὦὪὧ || menu.ὨὣὯὦὮὠὠὩὭὤὯ;
            var scroll = Field(menu, "_talentSkillScroll") as LoopScrollRectBase;
            state.SkillsHorizontal = scroll != null && scroll.ὦὪὨὤὤὧὡὢὨὤὢ;
            state.ListedCharacters = menu.TalentSkills.Select(item =>
                characters.TryGetValue(item.ὭὫὤὥὤὮὣὦὯὧὣ, out var character) ? character.Id : 0).ToArray();
        }

        var manager = TalentSkillManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        var field = GameFieldManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        var pack = Singleton<PackManager>.m_Instance;
        if (manager == null || field == null || field.ὥὥὬὫὪὫὫὭὮὭὤ == null ||
            pack == null || pack.ὮὤὯὡὯὤὥὤὧὯὤ == null || PlayerData.ὮὨὤὩὫὩὨὤὡὥὮ == null)
        {
            state.Busy = true;
            return;
        }

        var animation = field.ὥὥὬὫὪὫὫὭὮὭὤ.ὬὬὥὮὯὫὫὪὢὯὬ;
        state.Busy |= manager.IsPlayingTalentAnim() || manager.IsOverwhelmActive() ||
            manager.ὣὡὣὡὨὠὯὪὢὬὢ || manager._isAlreadyTalentSkillAttempted ||
            TalentUsage.ὪὡὪὠὦὠὡὣὮὤὥ || manager.IsHavedTargetObjectIds() ||
            (animation != null && animation.ὫὬὢὭὡὤὥὩὧὭὠ);
        state.Catalyst = PlayerData.ὮὨὤὩὫὩὨὤὡὥὮ.Catalyst;
        state.ResearchActive = manager.IsTalentSkillReseaching(TalentKind.FieldRewardResearch);
        state.StealthMs = StealthRemaining(manager, now);
        var skills = new List<MapTalent>();
        foreach (var character in characters.Values)
        {
            // 仅缓存静态行。临时角色的章节限制、天赋等阶、经验和使用次数均按当前观测读取。
            if (!mapTalentRows.TryGetValue(character.Id, out var rows))
            {
                var definition = ὡὡὠὠὤὡὧὭὧὨὮ.ὮὢὬὩὩὡὭὮὥὢὫ(character.Id);
                if (definition == null) continue;
                rows = (definition, definition.TalentId > 0 ? TalentData.ὢὠὩὩὧὫὠὮὠὭὦ(definition.TalentId) : null);
                mapTalentRows.Add(character.Id, rows);
            }
            var (row, talent) = rows;
            if (row.Type == 1 && row.UsePackTemporary != state.PackId) continue;
            if (talent == null || !IsMapTalent((TalentKind)talent.ClassType)) continue;
            var skill = TalentData.ὩὣὫὤὮὦὩὬὨὮὧ(talent.TalentSkillGroupId, character.TalentLevel);
            if (skill == null || skill.TargetType != (int)Define_TalentSkillTargetType.TstSelf) continue;
            var kind = (TalentKind)skill.ClassType;
            var limited = kind is TalentKind.FieldRewardAbsorb or TalentKind.FieldMonsterSummon or TalentKind.Overwhelm;
            var (exp, needExp) = limited && row.Type != 1 && character.TalentLevel < talent.MaxLevel
                ? ReadTalentExperience(row.TalentId, character) : (0, 0);
            var until = kind is TalentKind.FieldRewardResearch or TalentKind.Stealth
                ? TalentUsage.ὧὪὫὪὣὨὢὪὩὪὡ(skill.GroupId) : 0L;
            var available = character.Hp > 0 && !ὡὡὠὠὤὡὧὭὧὨὮ.ὯὣὭὩὩὧὪὩὣὭὪ(character) &&
                !talent.BanPackId.Contains(pack.ὮὤὯὡὯὤὥὤὧὯὤ.Id) &&
                (!ὫὥὦὮὬὠὩὬὮὮὦ.ὣὪὪὠὬὪὠὥὪὯὬ() || ὤὭὢὥὯὬὣὦὭὦὬ.ὬὧὨὤὣὭὩὢὡὩὬ.Contains(skill.ClassType)) &&
                !manager.IsDurationingSkill(skill.GroupId) &&
                (until <= 0 || until <= now) &&
                (kind != TalentKind.Stealth || state.StealthMs == 0 && !manager.IsTalentSkillDurationing(kind)) &&
                (kind != TalentKind.FieldRewardResearch || !state.ResearchActive);
            skills.Add(new MapTalent
            {
                CharacterId = character.Id, GroupId = skill.GroupId, Kind = skill.ClassType,
                Level = character.TalentLevel, Exp = exp, NeedExp = needExp,
                Used = limited ? TalentUsage.ὪὫὨὦὣὫὢὯὦὦὯ(skill.GroupId) : 0,
                Limit = limited ? (int)skill.ValueList[0] : 0, Cost = skill.CatalystValue,
                Available = available
            });
        }
        state.Skills = skills.ToArray();
    }

    private IEnumerable<KeyValuePair<string, GameObject>> TalentControls()
    {
        var menu = Visible<QuickMenuUI>();
        if (menu == null)
        {
            var hud = Visible<GameFieldDefaultUI>();
            if (hud == null) yield break;
            var actions = Singleton<FieldActionManager>.m_Instance;
            var group = Field(hud, "_hideObjectCanvasGroup") as CanvasGroup;
            if ((group != null && group.alpha < 1f) || (actions != null && actions.IsInActionWithFieldItem())) yield break;
            var open = GameObjectOf(Field(hud, "_buttonFieldSkill") as Component);
            if (open != null) yield return new("map.skills", open);
            yield break;
        }
        if (!IsSelfTalentMenu(menu) || menu.ὡὯὤὭὠὦὨὨὦὪὧ || menu.ὨὣὯὦὮὠὠὩὭὤὯ) yield break;
        var close = Field(menu, "_objBackButton") as GameObject;
        if (!IsVisible(close)) close = GameObjectOf(Field(menu, "_buttonClose") as Component);
        if (close != null) yield return new("map.skills.close", close);
        var scroll = Field(menu, "_talentSkillScroll") as LoopScrollRectBase;
        if (scroll == null || !scroll.isActiveAndEnabled) yield break;
        yield return new("map.skills.list", scroll.gameObject);
        var characters = PlayerData.ὯὧὧὩὨὥὣὥὭὬὩ();
        foreach (var slot in scroll.GetComponentsInChildren<QuickMenuTalentSkillLoopScrollItem>())
        {
            if (slot == null || !slot.isActiveAndEnabled) continue;
            // 列表复用单元格，按当前绑定的角色库存索引和列表顺序双重核对。
            var index = slot.ὭὢὠὤὤὯὯὧὭὦὮ;
            if (index < 0 || index >= menu.TalentSkills.Count ||
                menu.TalentSkills[index].ὭὫὤὥὤὮὣὦὯὧὣ != slot.ὯὢὪὨὮὥὡὯὤὨὣ) continue;
            if (!characters.TryGetValue(slot.ὯὢὪὨὮὥὡὯὤὨὣ, out var character)) continue;
            var button = GameObjectOf(Field(slot, "_multiPlatformInputBinder") as Component) ??
                Child(slot.gameObject, "Button - TalentSkill");
            if (button == null) continue;
            var prefix = IsMapTalent(slot.ὣὣὫὥὨὢὮὪὯὣὭ) ? "map.skill:" : "map.slot:";
            yield return new(prefix + character.Id, button);
        }
    }
}
