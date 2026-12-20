using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Bd2Vacuum.Protocol;
using gamfs;
using HarmonyLib;
using UnityEngine;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class UnityInput
{
    private bool castBound, spaceBound, keyDelivered, keyPolled;
    private Vector3? previousNeedle;
    private float? previousCharge;
    // 即使暂停或断连已拆下输入适配器，也要在原组件下次读键时交付一次抬起。
    private static HoldInputBinder? heldCast;

    private static bool IsFishingKey(InputCommand command) => command.ReleaseAt != null || command.PressOn != null;

    private void PrepareFishingInput(InputCommand command)
    {
        if (command.Target is not ("fishing.cast" or "fishing.fight"))
        {
            if (command.Kind != "click" || IsFishingKey(command) || command.AimRatio != null || command.WeakAim != null)
                throw new InvalidOperationException("钓鱼点击参数无效");
            return;
        }
        if (!command.ValidFishingKey()) throw new InvalidOperationException("钓鱼按键参数无效");
        keyDelivered = keyPolled = false;
        previousCharge = null;
        previousNeedle = null;
        // 在游戏为本轮收线注册 Update 委托前接入虚拟键盘。
        BindFishingSpace();
        if (command.ReleaseAt == null || castBound) return;
        var poll = AccessTools.DeclaredMethod(typeof(HoldInputBinder), "Update")
            ?? throw new MissingMethodException("未找到抛竿长按输入读取方法");
        harmony.Patch(poll, transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindCast)));
        castBound = true;
    }

    private void BindFishingSpace()
    {
        if (spaceBound) return;
        var poll = AccessTools.DeclaredMethod(typeof(FishingGameFieldDefaultUI), "ὧὦὮὬὤὪὬὫὭὯὤ", new[] { typeof(float) })
            ?? throw new MissingMethodException("未找到钓鱼空格键读取方法");
        harmony.Patch(poll, transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindSpace)));
        spaceBound = true;
    }

    private static IEnumerable<CodeInstruction> BindCast(IEnumerable<CodeInstruction> instructions) =>
        BindInput(BindInput(instructions, nameof(Input.GetKeyDown), nameof(ReadCastDown), true),
            nameof(Input.GetKeyUp), nameof(ReadCastUp), true);

    private static IEnumerable<CodeInstruction> BindSpace(IEnumerable<CodeInstruction> instructions) =>
        BindInput(instructions, nameof(Input.GetKeyDown), nameof(ReadKeyDown));

    private static IEnumerable<CodeInstruction> BindInput(IEnumerable<CodeInstruction> instructions, string original,
        string name, bool passBinder = false)
    {
        var poll = AccessTools.Method(typeof(Input), original, new[] { typeof(KeyCode) });
        var replacement = AccessTools.DeclaredMethod(typeof(UnityInput), name);
        var count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(poll))
            {
                if (passBinder)
                {
                    // 保留读取点原有的跳转标签，传入调用 Update 的长按组件实例。
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, replacement);
                    count++;
                    continue;
                }
                instruction.operand = replacement;
                count++;
            }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException($"输入读取点 {original} 数量异常：{count}");
    }

    private static bool ReadCastDown(KeyCode key, HoldInputBinder binder)
    {
        if (key != KeyCode.Space) return Input.GetKeyDown(key);
        if (heldCast == binder) return false;
        if (Module?.inputOverride is not ProbeBaseInput input ||
            input.Owner.pending?.Command is not { ReleaseAt: not null } command ||
            !input.Owner.reader.IsCastBinder(binder)) return Input.GetKeyDown(key);
        var owner = input.Owner;
        if (owner.phase != 1 || owner.keyPolled || !input.Keyboard.spaceKey.isPressed ||
            Time.realtimeSinceStartup >= owner.nextStep || !owner.reader.FishingKeyReady(command)) return false;
        owner.keyPolled = true;
        heldCast = binder;
        return true;
    }

    private static bool ReadCastUp(KeyCode key, HoldInputBinder binder)
    {
        if (key != KeyCode.Space || heldCast != binder) return Input.GetKeyUp(key);
        if (Module?.inputOverride is ProbeBaseInput input && input.Owner.pending?.Command is { ReleaseAt: { } target } command &&
            input.Owner.keyPolled && input.Owner.phase == 1 && Time.realtimeSinceStartup < input.Owner.nextStep &&
            command.Width == Screen.width && command.Height == Screen.height && input.Owner.reader.IsCastBinder(binder))
        {
            var owner = input.Owner;
            var charge = owner.reader.ReadCharge(out var interrupted);
            if (!interrupted)
            {
                // 长按开始到蓄力条启动之间游戏会先等待一段时间。
                if (!charge.HasValue) return false;
                var release = FishingState.ReleaseCharge(charge.Value, owner.previousCharge, target);
                owner.previousCharge = charge;
                if (!release) return false;
                owner.keyDelivered = true;
                owner.record(new InputRecord { Source = "automation", Kind = "fishing-release", Target = command.Target,
                    Charge = charge, CommandId = owner.pending!.Id });
            }
        }
        heldCast = null;
        return true;
    }

    private static bool ReadKeyDown(KeyCode key)
    {
        if (key != KeyCode.Space || Module?.inputOverride is not ProbeBaseInput input ||
            input.Owner.pending?.Command is not { PressOn: not null } command) return Input.GetKeyDown(key);
        var owner = input.Owner;
        owner.keyPolled = true;
        // 游戏读取按键的这一帧才核对桌面端指定的区域，每次按住只报告一次按下沿。
        if (owner.phase != 1 || owner.keyDelivered || !input.Keyboard.spaceKey.isPressed ||
            Time.realtimeSinceStartup >= owner.nextStep ||
            !owner.reader.FishingKeyMatches(command, ref owner.previousNeedle, out var zone, out var ratio)) return false;
        owner.keyDelivered = true;
        owner.record(new InputRecord { Source = "automation", Kind = "fishing-press", Target = zone,
            ZoneRatio = ratio, CommandId = owner.pending!.Id });
        return true;
    }

    private bool FishingInputEnded(InputCommand command)
    {
        if (!IsFishingKey(command)) return false;
        if (command.Width != Screen.width || command.Height != Screen.height || !MouseBound || keyDelivered) return true;
        // 抛竿按下后待机按钮会失效，改为等同一个长按组件读取松键。
        if (command.ReleaseAt != null && keyPolled) return heldCast == null;
        return !reader.FishingKeyReady(command);
    }

    private bool FishingClickStillReady(InputCommand command)
    {
        var target = reader.Resolve(command.Target!);
        return target != null && command.Width == Screen.width && command.Height == Screen.height &&
            reader.Ready(command.Target!, target, position, command);
    }
}
