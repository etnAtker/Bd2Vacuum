using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Bd2Vacuum.Game;

internal sealed partial class UnityInput
{
    // 这些组件绕过 EventSystem，直接轮询旧输入。仅替换游戏侧的读取，保留 IMGUI 和真实输入。
    private void BindPointerReaders()
    {
        void Bind(Type type, params string[] names)
        {
            foreach (var name in names)
            {
                var method = AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.FullName, name);
                if (method.ReturnType == typeof(System.Collections.IEnumerator))
                    method = AccessTools.EnumeratorMoveNext(method) ?? throw new MissingMethodException(type.FullName, name + ".MoveNext");
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindPhysical)));
            }
        }
        harmony.Patch(AccessTools.DeclaredMethod(typeof(BattleGridTouchManager), "Update"),
            transpiler: new HarmonyMethod(typeof(UnityInput), nameof(BindGrid)));
        Bind(typeof(BattleGridTouchManager), "ὩὠὨὨὫὠὨὤὢὡὨ");
        Bind(typeof(BattlePlayManager), "ὫὯὫὣὯὦὨὢὤὧὭ");
        Bind(typeof(BattleUIComponent_CharInfoList), "Update");
        Bind(typeof(FieldSelector), "ὤὯὫὢὪὢὤὩὠὯὣ", "ὠὥὢὪὭὯὨὤὬὯὦ", "ὠὬὤὫὭὧὫὣὩὠὮ");
        Bind(typeof(WorldMapUI), "ὨὧὡὤὡὣὣὡὪὥὠ");
        Bind(typeof(PinchableScrollRect), "Update");
        Bind(typeof(FishingCameraController), "Update", "ὪὮὬὡὡὡὩὮὢὣὤ");
        Bind(typeof(gamfs.Fishing.Aquarium.AquariumFieldVirtualCameraController), "ὦὬὧὧὢὨὮὩὦὤὢ");
        Bind(typeof(AvatarLifeEstateEditUI), "ὦὢὡὧὠὥὭὮὫὩὬ", "ὮὨὨὨὤὭὩὪὯὮὤ");
        Bind(typeof(AvatarLifeHousingEditUI), "ὦὢὡὧὠὥὭὮὫὩὬ", "ὩὩὪὪὢὡὠὥὡὣὬ", "ὮὨὨὨὤὭὩὪὯὮὤ");
        Bind(typeof(AvatarZoomMode), "Update");
        Bind(typeof(CafeteriaManager), "ὥὫὦὦὣὦὩὠὬὠὠ", "ὡὦὣὨὬὮὡὪὤὨὮ");
        Bind(typeof(MyRoomRenderCamera), "ὬὠὥὡὬὦὥὬὫὣὡ");
        Bind(typeof(IBDragManager), "Update", "ὩὫὣὫὧὠὦὯὬὡὫ", "ὯὮὩὬὨὣὧὡὧὢὧ", "ὥὯὡὫὨὬὨὦὪὢὦ");
        Bind(typeof(IBDeckAreaInputHandler), "ὪὢὠὤὯὮὩὦὮὠὩ");
        Bind(typeof(IBStorageAreaInputHandler), "ὪὢὠὤὯὮὩὦὮὠὩ");
        Bind(typeof(MiniGameDefenseManager), "ὥὫὦὦὣὦὩὠὬὠὠ");
        Bind(typeof(DropZoneTouchRouter), "ὣὤὠὦὯὩὯὡὨὪὣ");
        Bind(typeof(OverheadManageUI), "ὡὤὫὠὧὯὮὫὭὡὧ");
    }

    private static IEnumerable<CodeInstruction> BindPhysical(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        bool found = false;
        foreach (var instruction in instructions)
        {
            if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(Input))
            {
                var replacement = method.Name switch
                {
                    nameof(Input.GetMouseButtonDown) => nameof(PhysicalDown),
                    nameof(Input.GetMouseButtonUp) => nameof(PhysicalUp),
                    nameof(Input.GetMouseButton) => nameof(PhysicalHold),
                    nameof(Input.GetAxis) => nameof(PhysicalAxis),
                    "get_mouseScrollDelta" => nameof(PhysicalWheel),
                    _ => null
                };
                if (replacement != null)
                {
                    instruction.operand = AccessTools.DeclaredMethod(typeof(UnityInput), replacement);
                    found = true;
                }
            }
            yield return instruction;
        }
        if (!found) throw new MissingMethodException($"未找到鼠标读取点 {__originalMethod.DeclaringType}.{__originalMethod.Name}");
    }

    private static bool IgnoreButton => Module?.inputOverride is GameInputBridge b && (b.Owner.VirtualPointer || b.Blocked);
    private static bool IgnoreWheel => Module?.inputOverride is GameInputBridge b && b.WheelBlocked;
    private static bool PhysicalDown(int button) => !IgnoreButton && Input.GetMouseButtonDown(button);
    private static bool PhysicalUp(int button) => !IgnoreButton && Input.GetMouseButtonUp(button);
    private static bool PhysicalHold(int button) => !IgnoreButton && Input.GetMouseButton(button);
    private static float PhysicalAxis(string name) => name == "Mouse ScrollWheel" && IgnoreWheel ? 0 : Input.GetAxis(name);
    private static Vector2 PhysicalWheel() => IgnoreWheel ? Vector2.zero : Input.mouseScrollDelta;
}
