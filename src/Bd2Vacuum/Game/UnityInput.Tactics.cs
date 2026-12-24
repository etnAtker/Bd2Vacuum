using HarmonyLib;
using UnityEngine;

namespace Bd2Vacuum.Game;

internal sealed partial class UnityInput
{
    private bool gridBound, sequenceBound;
    private int pressFrame;
    private static readonly string[] AutoKeys = ["is_auto_battle", "is_auto_skill_battle", "is_auto_burst_battle"];
    private int?[]? autoSettings;

    internal void ManualBattle()
    {
        // 客户端进入准备阶段时就会读取偏好并启动自动倒计时。跨关保留首次快照。
        autoSettings ??= AutoKeys.Select(key => PlayerPrefs.HasKey(key) ? (int?)PlayerPrefs.GetInt(key) : null).ToArray();
        foreach (var key in AutoKeys) PlayerPrefs.SetInt(key, 0);
    }

    private void PrepareTactics(GameAction command)
    {
        if (command.Target == "tactics.enter") ManualBattle();
        if (GameReader.IsCell(command.Target!) && !gridBound)
        {
            var method = AccessTools.DeclaredMethod(typeof(BattleGridTouchManager), "Update")
                ?? throw new MissingMethodException("未找到战场指针读取点");
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindGrid)));
            gridBound = true;
        }
        if (command.Target!.StartsWith("tactics.slot:", StringComparison.Ordinal) && !sequenceBound)
        {
            var method = AccessTools.DeclaredMethod(typeof(BattleUISequenceChange), "ὡὢὤὨὩὣὨὬὬὢὠ")
                ?? throw new MissingMethodException("未找到出手顺序指针读取点");
            harmony.Patch(method, transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindOrder)));
            sequenceBound = true;
        }
    }

    private void RestoreTactics()
    {
        if (autoSettings == null) return;
        for (int i = 0; i < AutoKeys.Length; i++)
            if (autoSettings[i] is int value) PlayerPrefs.SetInt(AutoKeys[i], value);
            else PlayerPrefs.DeleteKey(AutoKeys[i]);
        PlayerPrefs.Save();
        autoSettings = null;
    }

    private static IEnumerable<CodeInstruction> BindGrid(IEnumerable<CodeInstruction> code) =>
        ReplaceMouse(ReplaceMouse(ReplaceMouse(ReplaceMouse(code, "get_mousePosition", nameof(GridMouse)),
            nameof(Input.GetMouseButtonDown), nameof(GridDown)), nameof(Input.GetMouseButtonUp), nameof(GridUp)),
            nameof(Input.GetMouseButton), nameof(GridHold));

    private static IEnumerable<CodeInstruction> BindOrder(IEnumerable<CodeInstruction> code) =>
        ReplaceMouse(code, "get_mousePosition", nameof(OrderMouse));

    private static IEnumerable<CodeInstruction> ReplaceMouse(IEnumerable<CodeInstruction> code, string from, string to)
    {
        var original = AccessTools.DeclaredMethod(typeof(Input), from, from == "get_mousePosition" ? Type.EmptyTypes : [typeof(int)]);
        var replacement = AccessTools.DeclaredMethod(typeof(UnityInput), to);
        int count = 0;
        foreach (var instruction in code)
        {
            if (instruction.Calls(original)) { instruction.operand = replacement; count++; }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException($"战斗输入读取点 {from} 数量异常：{count}");
    }

    private static GameInputBridge? GridBridge => Module?.inputOverride is GameInputBridge bridge &&
        bridge.Owner.pending is { Tactics: not null, Target: { } id } && GameReader.IsCell(id) ? bridge : null;
    private static readonly GridPointer Grid = new();

    // BattleGridTouchManager.Update 依次读取按下、按住、抬起和坐标。
    private static bool GridDown(int button)
    {
        var bridge = GridBridge;
        bool down = bridge?.GetMouseButtonDown(button) ?? Input.GetMouseButtonDown(button);
        Grid.Sample(bridge?.Owner.pending, down, bridge?.GetMouseButtonUp(button) == true);
        return !Grid.Cancelled && down;
    }
    private static bool GridUp(int button) => Grid.Cancelled || (GridBridge?.GetMouseButtonUp(button) ?? Input.GetMouseButtonUp(button));
    private static bool GridHold(int button) => !Grid.Cancelled && (GridBridge?.GetMouseButton(button) ?? Input.GetMouseButton(button));
    private static Vector3 GridMouse() => Grid.Cancelled ? new Vector3(-100, -100) :
        GridBridge is { } bridge ? (Vector3)bridge.mousePosition : Input.mousePosition;
    private static Vector3 OrderMouse() => Module?.inputOverride is GameInputBridge bridge &&
        bridge.Owner.pending is { Kind: "battleDrag", Tactics.Sorting: true } ? (Vector3)bridge.mousePosition : Input.mousePosition;
}
