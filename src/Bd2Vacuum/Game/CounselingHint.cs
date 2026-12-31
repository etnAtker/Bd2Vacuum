using HarmonyLib;
using UnityEngine;

namespace Bd2Vacuum.Game;

internal static class CounselingHint
{
    private static readonly Harmony harmony = new("io.github.bd2vacuum.counseling." + Guid.NewGuid().ToString("N"));
    private static readonly List<(GameObjectOnOffComponent Marker, int Index)> choices = new();
    private static Action<Exception>? report;
    private static bool enabled;

    public static void Bind(bool show, Action<Exception> error)
    {
        var state = AccessTools.Inner(typeof(VisualNovelSelectChoiceItem), "StateUI")
            ?? throw new MissingMemberException("未找到谈心选项状态");
        var render = AccessTools.DeclaredMethod(state, "ὢὣὫὩὦὣὣὯὩὦὪ", [typeof(ὡὯὡὣὭὣὨὪὨὧὪ)])
            ?? throw new MissingMethodException("未找到谈心选项刷新方法");
        report = error;
        enabled = show;
        harmony.Patch(render, postfix: new HarmonyMethod(typeof(CounselingHint), nameof(OnChoice)));
    }

    private static void OnChoice(ὡὯὡὣὭὣὨὪὨὧὪ __0, GameObject ____root,
        GameObjectOnOffComponent ____friendshipCounselingCorrect)
    {
        var marker = ____friendshipCounselingCorrect;
        if (marker == null || ____root == null || !____root.activeSelf) return;
        // 控件会复用。回放时游戏已显示标记，保留其原生状态。
        choices.RemoveAll(choice => choice.Marker == null || choice.Marker == marker);
        if (__0.ὫὯὡὠὨὯὩὮὯὮὬ != StoryPopupUI.ὭὦὬὬὦὥὢὤὯὫὢ.VisualNovelTimelineOfFriendshipCounseling ||
            marker.gameObject.activeSelf) return;
        int index = __0.ὦὧὨὡὬὬὢὡὨὤὦ;
        choices.Add((marker, index));
        if (enabled) Show(marker, index);
    }

    private static void Show(GameObjectOnOffComponent marker, int index)
    {
        try
        {
            // 谈心选项随机排列，判定使用打乱前的对话索引。
            marker.Set(index == ὠὤὦὪὤὬὬὡὫὦὨ.ὥὢὩὩὬὧὨὠὢὪὨ.CorrectSelectDialogIndex);
        }
        catch (Exception error)
        {
            marker.gameObject.SetActive(false);
            report?.Invoke(error);
        }
    }

    public static void SetEnabled(bool show)
    {
        if (enabled == show) return;
        enabled = show;
        foreach (var (marker, index) in choices)
        {
            if (marker == null) continue;
            if (show) Show(marker, index);
            else marker.gameObject.SetActive(false);
        }
    }

    public static void Unbind()
    {
        harmony.UnpatchSelf();
        SetEnabled(false);
        choices.Clear();
        report = null;
    }
}
