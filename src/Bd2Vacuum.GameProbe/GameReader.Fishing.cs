using System;
using Bd2Vacuum.Protocol;
using gamfs;
using gamfs.Fishing;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using FishingPhase = ὠὡὥὠὨὩὥὩὫὭὩ.ὤὢὯὦὠὬὮὯὩὣὣ;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    // 收线的耐力更新不显示加载遮罩，回调完成后请求才出队。只读队列是否非空。
    private static bool FishingRequestPending()
    {
        var network = Singleton<BDNetwork.NetworkManager>.m_Instance;
        return network == null || network.ὫὪὯὫὠὫὮὦὡὧὧ;
    }

    private FishingState? ReadFishing()
    {
        var ui = Visible<FishingGameFieldDefaultUI>();
        var result = Visible<AvatarFishingGetPopupUI>();
        if (ui == null && result == null && Visible<AvatarFishingLevelUpPopupUI>() == null &&
            Visible<AvatarFishingShopUI>() == null && Visible<AvatarFishingInventoryManageUI>() == null &&
            Visible<AvatarFishingSellConfirmPopupUI>() == null) return null;
        var manager = Singleton<FishingManager>.m_Instance;
        if (manager == null || manager.ὫὥὠὧὤὤὠὠὤὬὧ == null) return null;
        var state = new FishingState
        {
            Phase = manager.ὤὡὮὭὢὨὠὪὮὡὮ.ToString(),
            AreaId = manager.ὡὣὮὭὤὪὭὯὭὦὥ, Busy = manager.ὦὤὫὣὣὧὭὯὡὨὩ,
            RequestPending = manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.None && FishingRequestPending(),
            StaminaError = StaminaPopup() != null,
            Count = ὣὪὯὪὦὧὣὥὩὭὢ.ὭὬὠὥὣὥὭὬὢὫὯ().Count,
            Capacity = ὪὮὣὫὮὮὣὩὥὯὠ.ὪὨὪὩὮὨὧὮὩὦὧ.FishingFishInvenSlot
        };
        if (result != null)
        {
            state.CatchName = ((TMP_Text)Field(result, "_textName")!).text;
            var outcome = (ὠὡὥὠὨὩὥὩὫὭὩ.ὪὬὨὯὠὦὦὤὮὨὮ)Field(result, "ὫὭὣὩὫὨὫὫὪὥὡ")!;
            state.LevelUp = outcome.ὫὪὮὭὯὨὣὭὫὠὪ;
        }
        if (manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.None) state.Sale = ReadFishingSale();
        if (ui == null) return state;
        var charger = (FishingCastingCharger)Field(ui, "_castingCharger")!;
        state.CanCast = charger.ὦὮὢὪὫὯὬὩὩὡὨ && !charger.ὮὯὪὥὢὭὡὣὨὤὮ;
        if (manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.None)
        {
            state.SupportsCastKey = ui.GetComponent<HoldInputBinder>() != null;
            state.SupportsWeakAim = true;
        }
        if (manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.Casting) state.Charge = charger.GetNormalizeValue();
        if (manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.BiteDetected) state.HookProgress = ReadHookProgress(ui);
        if (manager.ὤὡὮὭὢὨὠὪὮὡὮ != FishingPhase.Fighting) return state;

        var normal = (RectTransform)Field(ui, "_rectHitzoneNormal")!;
        var weak = (RectTransform)Field(ui, "_rectHitzoneWeak")!;
        var hp = (FishingHPController)Field(ui, "_hpController")!;
        var skills = (FishingSkillCaster)Field(ui, "_skillCaster")!;
        state.Distance = ((TMP_Text)Field(hp, "_textFishHP")!).text;
        state.Seconds = ((TMP_Text)Field(hp, "_textLimitTime")!).text;
        state.NormalLocked = skills.IsActiveBlock();
        state.BarWidth = ui.GetTotalHitzoneWidth();
        state.ShrinkSpeed = manager.ὫὥὠὧὤὤὠὠὤὬὧ.NormalHitzoneDecreaseSpeed;
        state.Needle = ui.ὨὡὡὩὫὬὡὡὤὡὧ.GetNeedlePosition().x;
        state.NeedleSpeed = ui.ὨὡὡὩὫὬὡὡὤὡὧ.ὧὥὤὫὢὢὮὧὠὬὯ;
        state.NormalCenter = normal.anchoredPosition.x;
        state.NormalWidth = normal.rect.width;
        state.WeakCenter = weak.anchoredPosition.x;
        state.WeakWidth = weak.rect.width;
        state.Zone = FishingZone(ui, out _);
        return state;
    }

    // 按游戏判定顺序读取实际指针和技能碰撞区。碰撞查询不触发技能或命中回调。
    private string FishingZone(FishingGameFieldDefaultUI ui, out RectTransform? region)
    {
        region = null;
        var skills = (FishingSkillCaster)Field(ui, "_skillCaster")!;
        if (!skills.IsSatisfied()) return "freeze";
        var picker = ui.ὣὡὥὭὩὢὠὧὧὢὡ;
        var root = (RectTransform)Field(ui, "_skillItemParent")!;
        bool Overlaps<T>(out RectTransform? area) where T : Component
        {
            foreach (var item in root.GetComponentsInChildren<T>())
            {
                area = (RectTransform)Field(item, "_rectCollider")!;
                if (item.gameObject.activeInHierarchy && picker.Overlaps(area)) return true;
            }
            area = null;
            return false;
        }
        if (skills.IsActiveTeeth() && Overlaps<FishingSkillTeethItem>(out region)) return "teeth";
        if (skills.IsActiveRecovery() && Overlaps<FishingSkillRecoveryItem>(out region)) return "recovery";
        if (skills.IsActiveTrap() && Overlaps<FishingSkillTrapItem>(out _)) return "trap";
        if (skills.IsActiveShellShield() && Overlaps<FishingSkillShellShieldItem>(out _)) return "shell";
        if (skills.IsOverlapHold()) return "hold";
        if (!picker.TryPickHitzone(out var normal, out var weak)) return "outside";
        if (normal && skills.IsActiveBlock() && picker.Overlaps(skills.GetRectBlock())) return "blocked";
        region = (RectTransform)Field(ui, weak ? "_rectHitzoneWeak" : "_rectHitzoneNormal")!;
        return weak ? "weak" : "normal";
    }

    private MessagePopupUI? StaminaPopup()
    {
        var popup = Visible<MessagePopupUI>();
        if (popup == null || !FishingState.IsStaminaError(popup.gameObject.name,
            ((TMP_Text)Field(popup, "_textMessage")!).text)) return null;
        return popup;
    }

    private GameObject? ResolveFishing(string id)
    {
        if (id.StartsWith("fishing.sale.", StringComparison.Ordinal)) return ResolveFishingSale(id);
        if (id == "fishing.stamina")
        {
            var popup = StaminaPopup();
            return popup == null ? null : GameObjectOf(Field(popup, "_buttonOK") as Button);
        }
        UIBase? ui = id switch
        {
            "fishing.result" => Visible<AvatarFishingGetPopupUI>(),
            "fishing.level" => Visible<AvatarFishingLevelUpPopupUI>(),
            _ => Visible<FishingGameFieldDefaultUI>()
        };
        var field = id switch
        {
            "fishing.cast" => "_goBtnCast",
            "fishing.hook" => "_goBtnHook",
            "fishing.fight" => "_goBtnFight",
            "fishing.result" or "fishing.level" => "_objBackButton",
            _ => throw new InvalidOperationException("未知钓鱼控件：" + id)
        };
        return ui == null ? null : Field(ui, field) as GameObject;
    }

    private float? ReadHookProgress(FishingGameFieldDefaultUI ui)
    {
        var waiter = Field(ui, "_hookWaiter")!;
        if (!IsVisible(Field(waiter, "_goGuage") as GameObject)) return null;
        // FishingHookWaiter 从满格倒数，提竿成功和计时结束都会隐藏并重置进度条。
        return 1f - ((Slider)Field(waiter, "_sliderGauge")!).normalizedValue;
    }

    private bool FishingReady(string id, InputCommand? command)
    {
        var manager = Singleton<FishingManager>.m_Instance;
        if (manager == null || manager.ὦὤὫὣὣὧὭὯὡὨὩ || !AccountDataReady() ||
            Singleton<AppManager>.m_Instance.IsActiveUILoading()) return false;
        // 背景可以接收点击时，弹窗可能仍在播放入场或退场动画。只查询游戏的关闭条件。
        if (id == "fishing.stamina")
            return manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.None && Visible<FishingGameFieldDefaultUI>() != null &&
                StaminaPopup()?.CanCloseUI() == true;
        if (Visible<MessagePopupUI>() != null) return false;
        if (id == "fishing.level") return Visible<AvatarFishingLevelUpPopupUI>()?.CanCloseUI() == true;
        if (id == "fishing.result") return Visible<AvatarFishingLevelUpPopupUI>() == null &&
            Visible<AvatarFishingGetPopupUI>()?.CanCloseUI() == true;
        if (id.StartsWith("fishing.sale.", StringComparison.Ordinal))
            return manager.ὤὡὮὭὢὨὠὪὮὡὮ == FishingPhase.None && !FishingRequestPending() &&
                Visible<AvatarFishingLevelUpPopupUI>() == null && Visible<AvatarFishingGetPopupUI>() == null &&
                FishingSaleReady(id, command);
        if (Visible<AvatarFishingShopUI>() != null || Visible<AvatarFishingInventoryManageUI>() != null ||
            Visible<AvatarFishingSellConfirmPopupUI>() != null) return false;
        var ui = Visible<FishingGameFieldDefaultUI>();
        if (ui == null || ui.IsOnMainChatInput() || Visible<AvatarFishingLevelUpPopupUI>() != null ||
            Visible<AvatarFishingGetPopupUI>() != null) return false;
        var phase = manager.ὤὡὮὭὢὨὠὪὮὡὮ;
        if (id == "fishing.hook") return phase == FishingPhase.BiteDetected && FishingState.HookReady(ReadHookProgress(ui));
        if (id == "fishing.fight") return phase == FishingPhase.Fighting;
        var charger = (FishingCastingCharger)Field(ui, "_castingCharger")!;
        return phase == FishingPhase.None && !FishingRequestPending() &&
            charger.ὦὮὢὪὫὯὬὩὩὡὨ && !charger.ὮὯὪὥὢὭὡὣὨὤὮ &&
            ὣὪὯὪὦὧὣὥὩὭὢ.ὭὬὠὥὣὥὭὬὢὫὯ().Count < ὪὮὣὫὮὮὣὩὥὯὠ.ὪὨὪὩὮὨὧὮὩὦὧ.FishingFishInvenSlot;
    }

    internal bool IsCastBinder(HoldInputBinder binder) =>
        Visible<FishingGameFieldDefaultUI>()?.GetComponent<HoldInputBinder>() == binder;

    internal bool FishingKeyReady(InputCommand command)
    {
        var id = command.Target!;
        var target = Resolve(id);
        return target != null && command.Width == Screen.width && command.Height == Screen.height &&
            Point(id, target) is { } point && Ready(id, target, point, command);
    }

    internal bool FishingKeyMatches(InputCommand command, ref Vector3? previous, out string zone, out float? ratio)
    {
        zone = "";
        ratio = null;
        if (!FishingKeyReady(command)) return false;
        var ui = Visible<FishingGameFieldDefaultUI>();
        if (ui == null) return false;
        zone = FishingZone(ui, out var region);
        if (zone == "freeze") return Array.IndexOf(command.PressOn!, zone) >= 0;
        var needle = ui.ὨὡὡὩὫὬὡὡὤὡὧ.ὨὮὭὤὤὯὫὧὤὠὬ;
        if (needle == null) return false;
        var center = needle.TransformPoint(needle.rect.center);
        var last = previous ?? center;
        previous = center;
        if (region == null || region.rect.width <= 0 || Array.IndexOf(command.PressOn!, zone) < 0) return false;
        // 指针与技能区域可能使用不同的父节点。以本帧实际判定区的左缘和宽度为准。
        var x = region.InverseTransformPoint(center).x;
        var delta = (x - region.InverseTransformPoint(last).x) / region.rect.width;
        ratio = (x - region.rect.xMin) / region.rect.width;
        return command.AimReached(zone, ratio.Value, delta);
    }

    internal float? ReadCharge(out bool interrupted)
    {
        var ui = Visible<FishingGameFieldDefaultUI>();
        interrupted = ui == null || IsBlocked() || ui.IsOnMainChatInput() || Visible<MessagePopupUI>() != null;
        if (ui == null || interrupted) return null;
        var charger = (FishingCastingCharger)Field(ui, "_castingCharger")!;
        return charger.ὮὯὪὥὢὭὡὣὨὤὮ ? charger.GetNormalizeValue() : null;
    }

    private Vector2? PopupPoint(GameObject target)
    {
        var rect = target.transform as RectTransform;
        var canvas = target.GetComponentInParent<Canvas>();
        var receiver = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
        if (rect == null || canvas == null || receiver == null) return null;
        foreach (var y in new[] { 0.15f, 0.85f, 0.5f })
        {
            var point = RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,
                rect.TransformPoint(Rect.NormalizedToPoint(rect.rect, new Vector2(0.5f, y))));
            var hit = TopHit(point);
            if (hit != null && hit.transform.IsChildOf(target.transform) && ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit) == receiver)
                return point;
        }
        return null;
    }
}
