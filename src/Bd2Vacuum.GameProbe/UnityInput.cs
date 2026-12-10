using System;
using System.Linq;
using HarmonyLib;
using Bd2Vacuum.Protocol;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Bd2Vacuum.GameProbe;

internal sealed class UnityInput : IDisposable
{
    private readonly GameReader reader;
    private readonly Action<long, bool, string?, bool> result;
    private readonly Action<InputRecord> record;
    private Mouse? mouse;
    private Keyboard? keyboard;
    private Mouse? previousMouse;
    private Keyboard? previousKeyboard;
    private StandaloneInputModule? attachedModule;
    private BaseInput? previousInput;
    private ProbeBaseInput? bridge;
    private readonly Harmony harmony = new Harmony(ProbePlugin.PluginId + ".unity-input");
    private Packet? pending;
    private Vector2 position;
    private Vector2 dragStart, dragEnd;
    private float dragSince;
    private float nextStep;
    private int phase;
    private bool releaseObserved, clickInterrupted;
    private bool runInBackground;
    private InputSettings.BackgroundBehavior backgroundBehavior;
    public bool Active { get; private set; }
    public bool MouseBound => bridge != null && Module != null && Module.inputOverride == bridge;
    public bool KeyboardBound => keyboard != null && InputSystem.ListEnabledActions()
        .Any(action => action.controls.Any(control => control.device == keyboard));
    private static StandaloneInputModule? Module
    {
        get
        {
            var events = EventSystem.current;
            return events == null ? null : events.currentInputModule as StandaloneInputModule;
        }
    }

    public UnityInput(GameReader reader, Action<long, bool, string?, bool> result, Action<InputRecord> record)
    {
        this.reader = reader; this.result = result; this.record = record;
        var focusCheck = AccessTools.DeclaredMethod(typeof(StandaloneInputModule), "ShouldIgnoreEventsOnNoFocus")
            ?? throw new MissingMethodException(typeof(StandaloneInputModule).FullName, "ShouldIgnoreEventsOnNoFocus");
        harmony.Patch(focusCheck, prefix: new HarmonyMethod(typeof(UnityInput), nameof(CheckFocus)));
        var mousePress = AccessTools.DeclaredMethod(typeof(StandaloneInputModule), "ProcessMousePress")
            ?? throw new MissingMethodException(typeof(StandaloneInputModule).FullName, "ProcessMousePress");
        harmony.Patch(mousePress, prefix: new HarmonyMethod(typeof(UnityInput), nameof(ObservePointer)));
        InputSystem.onEvent += Filter;
        InputSystem.onAfterUpdate += Record;
    }
    public void Begin()
    {
        if (Active) return;
        var module = Module ?? throw new InvalidOperationException("当前 UI 输入模块不是 StandaloneInputModule，请查看观测报文");
        previousMouse = Mouse.current; previousKeyboard = Keyboard.current;
        runInBackground = Application.runInBackground;
        backgroundBehavior = InputSystem.settings.backgroundBehavior;
        Active = true;
        try
        {
            if (mouse == null) mouse = InputSystem.AddDevice<Mouse>("Bd2VacuumMouse");
            if (keyboard == null) keyboard = InputSystem.AddDevice<Keyboard>("Bd2VacuumKeyboard");
            InputSystem.EnableDevice(mouse); InputSystem.EnableDevice(keyboard);
            attachedModule = module; previousInput = module.inputOverride;
            bridge = module.gameObject.AddComponent<ProbeBaseInput>();
            bridge.Owner = this;
            bridge.Mouse = mouse; bridge.Keyboard = keyboard;
            bridge.Submit = module.submitButton; bridge.Cancel = module.cancelButton;
            module.inputOverride = bridge;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            foreach (var device in InputSystem.devices)
                if (device != mouse && device != keyboard && (device is Mouse || device is Keyboard)) InputSystem.ResetDevice(device);
            mouse.MakeCurrent(); keyboard.MakeCurrent();
        }
        catch { Release(); throw; }
    }
    public void Execute(Packet packet)
    {
        if (!Active) throw new InvalidOperationException("请先取得输入控制");
        if (!MouseBound) throw new InvalidOperationException("UI 输入模块已变化，请重新开始任务");
        if (pending != null) throw new InvalidOperationException("上一条输入尚未完成");
        var command = packet.Command!;
        if (command.HoldMs < 30 || command.HoldMs > 2000) throw new ArgumentOutOfRangeException(nameof(command.HoldMs), "按住时间须在 30 至 2000 毫秒之间");
        if (command.Kind == "click" || command.Kind == "drag")
        {
            if (command.Kind == "drag" && (float.IsNaN(command.DragY) || float.IsInfinity(command.DragY) ||
                Math.Abs(command.DragY) < 40 || Math.Abs(command.DragY) > Screen.height / 3f))
                throw new ArgumentOutOfRangeException(nameof(command.DragY), "拖动距离须至少 40 像素，且不超过画面高度的三分之一");
            if (command.Width != Screen.width || command.Height != Screen.height) throw new InvalidOperationException("画面尺寸已变化，请使用新观测");
            var target = reader.Resolve(command.Target!);
            var point = target == null ? null : reader.Point(command.Target!, target);
            if (target == null || point == null || !reader.Ready(command.Target!, target, point.Value, command.Kind == "drag"))
            { result(packet.Id, false, "目标暂时不可点击，请等待新的观测", true); return; }
            position = point.Value;
            if (command.Kind == "drag")
            {
                dragStart = position; dragEnd = position - new Vector2(0, command.DragY);
                if (dragEnd.y < 0 || dragEnd.y >= Screen.height) throw new InvalidOperationException("拖动终点超出画面");
            }
            InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
        }
        else if (command.Kind == "key")
        {
            _ = ParseKey(command.Key);
        }
        else throw new InvalidOperationException("未知输入动作：" + command.Kind);
        pending = packet; phase = 0; releaseObserved = false; clickInterrupted = false;
        nextStep = Time.realtimeSinceStartup + 0.08f;
    }
    public void Update()
    {
        if (pending == null || Time.realtimeSinceStartup < nextStep) return;
        var command = pending.Command!;
        if (phase == 0)
        {
            // 移动后重新核对命中，防止布局或遮挡在按下前发生变化。
            if (command.Kind == "click" || command.Kind == "drag")
            {
                var target = reader.Resolve(command.Target!);
                if (target == null || command.Width != Screen.width || command.Height != Screen.height ||
                    !reader.Ready(command.Target!, target, position, command.Kind == "drag"))
                { var id = pending.Id; pending = null; result(id, false, "按下前目标已不可操作", true); return; }
                InputSystem.QueueStateEvent(mouse!, new MouseState { position = position }.WithButton(MouseButton.Left));
            }
            else InputSystem.QueueStateEvent(keyboard!, new KeyboardState(ParseKey(command.Key)));
            phase = command.Kind == "drag" ? 3 : 1;
            dragSince = Time.realtimeSinceStartup;
            nextStep = Time.realtimeSinceStartup + (command.Kind == "drag" ? 0.05f : command.HoldMs / 1000f);
        }
        else if (phase == 3)
        {
            var target = reader.Resolve(command.Target!);
            if (target == null || !target.activeInHierarchy || reader.IsBlocked() ||
                command.Width != Screen.width || command.Height != Screen.height)
            {
                InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
                var id = pending.Id; pending = null; result(id, false, "拖动期间目标或画面已变化", true); return;
            }
            var progress = Mathf.Clamp01((Time.realtimeSinceStartup - dragSince) / 0.3f);
            position = Vector2.Lerp(dragStart, dragEnd, progress);
            InputSystem.QueueStateEvent(mouse!, new MouseState { position = position }.WithButton(MouseButton.Left));
            if (progress >= 1)
            {
                phase = 1;
                nextStep = Time.realtimeSinceStartup + Math.Max(0.3f, command.HoldMs / 1000f);
                record(new InputRecord { Source = "automation", Kind = "drag", Target = command.Target,
                    CommandId = pending.Id, X = position.x, Y = Screen.height - position.y });
            }
            else nextStep = Time.realtimeSinceStartup + 0.02f;
        }
        else if (phase == 1)
        {
            if (command.Kind == "click" || command.Kind == "drag") InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
            else InputSystem.QueueStateEvent(keyboard!, new KeyboardState());
            phase = 2; nextStep = Time.realtimeSinceStartup + 0.08f;
        }
        else
        {
            var id = pending.Id; pending = null;
            if (command.Kind != "click") result(id, true, null, false);
            else if (!releaseObserved) result(id, false, "UI 未处理鼠标抬起，无法确认点击", false);
            else result(id, !clickInterrupted, clickInterrupted ? "抬起时的点击接收者已变化或点击已取消" : null, clickInterrupted);
        }
    }
    private static Key ParseKey(string? key) => key switch
    {
        "Escape" => Key.Escape, "Enter" => Key.Enter, "Space" => Key.Space, "Tab" => Key.Tab,
        _ => throw new InvalidOperationException("不支持的按键：" + key)
    };
    private static bool CheckFocus(StandaloneInputModule __instance, ref bool __result)
    {
        if (!(__instance.inputOverride is ProbeBaseInput)) return true;
        __result = false; return false;
    }
    private static void ObservePointer(StandaloneInputModule __instance, PointerInputModule.MouseButtonEventData __0)
    {
        if (__instance.inputOverride is ProbeBaseInput adapter) adapter.Owner.ObserveRelease(__0);
    }
    private void ObserveRelease(PointerInputModule.MouseButtonEventData data)
    {
        if (pending?.Command?.Kind != "click" || data.buttonData.button != PointerEventData.InputButton.Left || !data.ReleasedThisFrame()) return;
        var pointer = data.buttonData;
        var hit = pointer.pointerCurrentRaycast.gameObject;
        var receiver = hit == null ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
        releaseObserved = true;
        // 与原 UI 模块分发点击的条件一致；这里只观测，不调用业务回调。
        clickInterrupted = pointer.pointerClick == null || receiver != pointer.pointerClick || !pointer.eligibleForClick;
        record(new InputRecord { Source = "automation", Kind = clickInterrupted ? "click-interrupted" : "ui-click",
            Target = hit == null ? null : GameReader.Path(hit.transform), CommandId = pending.Id,
            X = pointer.position.x, Y = Screen.height - pointer.position.y });
    }
    private void Filter(InputEventPtr eventPtr, InputDevice device)
    {
        if (Active && device != mouse && device != keyboard && (device is Mouse || device is Keyboard) &&
            (eventPtr.IsA<StateEvent>() || eventPtr.IsA<DeltaStateEvent>())) eventPtr.handled = true;
    }
    private void Record()
    {
        foreach (var device in InputSystem.devices)
        {
            if (device is Mouse pointer && (pointer.leftButton.wasPressedThisFrame || pointer.leftButton.wasReleasedThisFrame))
            {
                var point = pointer.position.ReadValue();
                record(new InputRecord { Source = pointer == mouse ? "automation" : "physical",
                    Kind = pointer.leftButton.wasPressedThisFrame ? "pointer-down" : "pointer-up",
                    X = point.x, Y = Screen.height - point.y, Target = reader.Hit(point), CommandId = pointer == mouse ? pending?.Id ?? 0 : 0 });
            }
            if (device is Keyboard keys)
            {
                var events = EventSystem.current;
                var selected = events == null ? null : events.currentSelectedGameObject;
                if (selected != null && (selected.GetComponent<UnityEngine.UI.InputField>() != null || selected.GetComponent<TMPro.TMP_InputField>() != null)) continue;
                foreach (var key in new[] { Key.Escape, Key.Enter, Key.Space, Key.Tab })
                    if (keys[key].wasPressedThisFrame || keys[key].wasReleasedThisFrame)
                        record(new InputRecord { Source = keys == keyboard ? "automation" : "physical",
                            Kind = keys[key].wasPressedThisFrame ? "key-down" : "key-up", Target = key.ToString(),
                            CommandId = keys == keyboard ? pending?.Id ?? 0 : 0 });
            }
        }
    }
    public void Release()
    {
        if (pending != null) { result(pending.Id, false, "输入已释放", false); pending = null; }
        if (!Active) return;
        if (mouse != null) { InputSystem.ResetDevice(mouse); InputSystem.DisableDevice(mouse); }
        if (keyboard != null) { InputSystem.ResetDevice(keyboard); InputSystem.DisableDevice(keyboard); }
        if (attachedModule != null && attachedModule.inputOverride == bridge) attachedModule.inputOverride = previousInput;
        if (bridge != null) UnityEngine.Object.Destroy(bridge);
        bridge = null; attachedModule = null; previousInput = null;
        InputSystem.settings.backgroundBehavior = backgroundBehavior;
        Application.runInBackground = runInBackground; Active = false;
        foreach (var device in InputSystem.devices)
            if (device != mouse && device != keyboard && (device is Mouse || device is Keyboard)) InputSystem.TrySyncDevice(device);
        if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
    }
    public void Dispose()
    {
        Release(); InputSystem.onEvent -= Filter; InputSystem.onAfterUpdate -= Record;
        harmony.UnpatchSelf();
        if (mouse != null) InputSystem.RemoveDevice(mouse);
        if (keyboard != null) InputSystem.RemoveDevice(keyboard);
    }
}
