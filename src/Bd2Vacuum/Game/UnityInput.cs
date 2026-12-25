using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Bd2Vacuum.Game;

internal sealed partial class UnityInput : IDisposable
{
    private readonly GameReader reader;
    private readonly Action<bool, string?, bool> result;
    private readonly Action<string> log;
    private readonly Func<Vector2, bool> overPanel;
    private readonly Func<bool> editingNumber;
    internal bool KeyboardBlocked => !Application.isFocused || editingNumber();
    internal bool OverPanel(Vector2 point) => overPanel(point);
    internal Keyboard VirtualKeyboard => keyboard!;
    internal Mouse VirtualMouse => mouse!;
    public bool Pending => pending != null;
    public bool CanReload => !Active && !Pending && !CancelPointer && heldCast == null;
    public bool HoldingMouse => Application.isFocused && Input.GetMouseButton(0) && !OverPanel(Input.mousePosition);
    internal bool VirtualPointer => pending?.Kind is "click" or "drag" or "battleDrag";
    internal bool CancelPointer { get; private set; }
    internal bool VirtualButton(string name) => pending?.Kind == "key" && attachedModule != null &&
        (name == attachedModule.submitButton && keyboard!.enterKey.wasPressedThisFrame ||
         name == attachedModule.cancelButton && keyboard!.escapeKey.wasPressedThisFrame);
    private Mouse? mouse;
    private Keyboard? keyboard;
    private Mouse? previousMouse;
    private Keyboard? previousKeyboard;
    private StandaloneInputModule? attachedModule;
    private BaseInput? previousInput;
    private GameInputBridge? bridge;
    private readonly Harmony harmony = new Harmony("io.github.bd2vacuum.unity-input." + Guid.NewGuid().ToString("N"));
    private GameAction? pending;
    private Vector2 position;
    private Vector2 dragStart, dragEnd;
    private GameObject? dragTarget, dragReceiver;
    private float dragSince;
    private float nextStep;
    private int phase;
    private bool releaseObserved, pointerInterrupted;
    private bool runInBackground;
    private bool physicalHeld;
    private Vector2? physicalPoint;
    private readonly PointerGate physicalGate = new();
    private InputSettings.BackgroundBehavior backgroundBehavior;
    public bool Active { get; private set; }
    public bool MouseBound => bridge != null && Module != null && Module.inputOverride == bridge;
    public bool DirectionKeys => keyboard != null && InputSystem.ListEnabledActions().Any(action =>
        action.name == "Move" && action.actionMap?.name == "Player" &&
        action.controls.Contains(keyboard.wKey) && action.controls.Contains(keyboard.aKey) &&
        action.controls.Contains(keyboard.sKey) && action.controls.Contains(keyboard.dKey));
    private static StandaloneInputModule? Module
    {
        get
        {
            var events = EventSystem.current;
            return events == null ? null : events.currentInputModule as StandaloneInputModule;
        }
    }

    public UnityInput(GameReader reader, Action<bool, string?, bool> result, Action<string> log,
        Func<Vector2, bool> overPanel, Func<bool> editingNumber)
    {
        this.reader = reader; this.result = result; this.log = log; this.overPanel = overPanel;
        this.editingNumber = editingNumber;
        var focusCheck = AccessTools.DeclaredMethod(typeof(StandaloneInputModule), "ShouldIgnoreEventsOnNoFocus")
            ?? throw new MissingMethodException(typeof(StandaloneInputModule).FullName, "ShouldIgnoreEventsOnNoFocus");
        var mousePress = AccessTools.DeclaredMethod(typeof(StandaloneInputModule), "ProcessMousePress")
            ?? throw new MissingMethodException(typeof(StandaloneInputModule).FullName, "ProcessMousePress");
        try
        {
            harmony.Patch(focusCheck, prefix: new HarmonyMethod(typeof(UnityInput), nameof(CheckFocus)));
            harmony.Patch(mousePress, prefix: new HarmonyMethod(typeof(UnityInput), nameof(ObservePointer)));
            BindPointerReaders();
            InputSystem.onEvent += Filter;
        }
        catch { harmony.UnpatchSelf(); throw; }
    }

    public void Bind(bool panelVisible)
    {
        if (Active && !MouseBound) throw new InvalidOperationException("游戏输入模块已变化，任务已停止");
        if (MouseBound && (panelVisible || Active || CancelPointer)) return;
        Detach();
        var module = Module;
        if (!panelVisible || module == null) return;
        attachedModule = module;
        previousInput = module.inputOverride;
        bridge = module.gameObject.AddComponent<GameInputBridge>();
        bridge.Original = previousInput;
        bridge.Owner = this;
        module.inputOverride = bridge;
    }

    private void Detach()
    {
        if (attachedModule != null && attachedModule.inputOverride == bridge) attachedModule.inputOverride = previousInput;
        if (bridge != null) UnityEngine.Object.Destroy(bridge);
        bridge = null; attachedModule = null; previousInput = null; CancelPointer = false;
        physicalPoint = null;
        physicalHeld = false;
    }
    public void Begin()
    {
        if (Active) return;
        Bind(true);
        if (!MouseBound) throw new InvalidOperationException("当前界面没有可用的 StandaloneInputModule");
        previousMouse = Mouse.current; previousKeyboard = Keyboard.current;
        runInBackground = Application.runInBackground;
        backgroundBehavior = InputSystem.settings.backgroundBehavior;
        Active = true;
        try
        {
            if (mouse == null) mouse = InputSystem.AddDevice<Mouse>("Bd2VacuumMouse");
            InputSystem.EnableDevice(mouse);
            EnableKeyboard();
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        }
        catch { Release(); throw; }
    }

    private Keyboard EnableKeyboard()
    {
        keyboard ??= InputSystem.AddDevice<Keyboard>("Bd2VacuumKeyboard");
        InputSystem.EnableDevice(keyboard);
        return keyboard;
    }

    public void RightClickBack()
    {
        if (!Input.GetMouseButtonDown(1) || OverPanel(Input.mousePosition) || Input.GetKey(KeyCode.Escape)) return;
        var current = Keyboard.current;
        try
        {
            var keys = Active ? VirtualKeyboard : EnableKeyboard();
            if (keys.escapeKey.isPressed) return;
            // 保留任务正在按住的键，在同一帧完成一次 Esc 按下和抬起。
            keys.CopyState(out KeyboardState original);
            var pressed = original;
            pressed.Press(Key.Escape);
            try { InputState.Change(keys, pressed); }
            finally { InputState.Change(keys, original); }
        }
        finally
        {
            if (!Active && keyboard != null) InputSystem.DisableDevice(keyboard);
            if (current != null && current.added && current != Keyboard.current) current.MakeCurrent();
        }
    }

    public void Execute(GameAction command)
    {
        if (!Active) throw new InvalidOperationException("请先取得输入控制");
        if (!MouseBound) throw new InvalidOperationException("UI 输入模块已变化，请重新开始任务");
        if (CancelPointer) throw new InvalidOperationException("等待游戏释放上一次指针");
        if (pending != null) throw new InvalidOperationException("上一条输入尚未完成");
        dragTarget = dragReceiver = null;
        if (command.Tactics != null) PrepareTactics(command);
        if (command.HoldMs < 30 || command.HoldMs > 2000) throw new ArgumentOutOfRangeException(nameof(command.HoldMs), "按住时间须在 30 至 2000 毫秒之间");
        if (command.SellCount != null && command.Target != "fishing.sale.confirm")
            throw new InvalidOperationException("仅卖鱼确认可指定出售数量");
        if (command.Target?.StartsWith("fishing.", StringComparison.Ordinal) == true)
            PrepareFishingInput(command);
        else if (IsFishingKey(command) || command.AimRatio != null || command.WeakAim != null)
            throw new InvalidOperationException("目标不支持条件输入");
        if (command.Kind is "click" or "drag" or "battleDrag")
        {
            if (command.Kind == "drag")
            {
                var horizontal = command.DragX != 0;
                var distance = Math.Abs(horizontal ? command.DragX : command.DragY);
                if (horizontal && command.DragY != 0 || float.IsNaN(distance) || distance < 40 ||
                    distance > (horizontal ? Screen.width : Screen.height) / 3f)
                    throw new InvalidOperationException("拖动限单轴，距离须至少 40 像素且不超过对应画面尺寸的三分之一");
                if (distance <= EventSystem.current.pixelDragThreshold + 1)
                    throw new InvalidOperationException("拖动距离不足以触发当前界面的拖动事件");
            }
            if (command.Width != Screen.width || command.Height != Screen.height) throw new InvalidOperationException("画面尺寸已变化，请使用新观测");
            var target = reader.Resolve(command.Target!);
            if (command.Kind == "drag")
            {
                var delta = new Vector2(command.DragX, -command.DragY);
                if (target == null || !reader.FindDragStart(command.Target!, target, delta, out position, out dragReceiver))
                { result(false, "没有可用的拖动起点，请等待新的观测", true); return; }
                dragTarget = target;
                dragStart = position;
                dragEnd = position + delta;
            }
            else
            {
                if (target == null || reader.Point(command.Target!, target) is not { } point || !reader.Ready(command.Target!, target, point, command))
                { result(false, "目标暂时不可点击，请等待新的观测", true); return; }
                position = point;
                if (command.Destination != null)
                {
                    dragTarget = target;
                    dragStart = point;
                    var end = reader.Resolve(command.Destination);
                    dragEnd = end != null && reader.Point(command.Destination, end) is { } dest && reader.Ready(command.Destination, end, dest)
                        ? dest : throw new InvalidOperationException("战斗拖动终点已变化");
                }
            }
            InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
        }
        else if (command.Kind == "key")
        {
            if (IsStep(command))
            {
                if (!DirectionKeys || !reader.StepReady(command, true))
                { result(false, "出口或移动方向已变化", true); return; }
            }
            else _ = ParseKey(command.Key);
        }
        else throw new InvalidOperationException("未知输入动作：" + command.Kind);
        pending = command; phase = 0; releaseObserved = false; pointerInterrupted = false;
        nextStep = Time.realtimeSinceStartup + (IsFishingKey(command) ? 0 : 0.08f);
    }
    public void Update()
    {
        if (pending == null) return;
        var command = pending;
        if (Time.realtimeSinceStartup < nextStep && !(phase == 1 &&
            (IsStep(command) && !reader.StepReady(command, false) || FishingInputEnded(command)))) return;
        if (phase == 0)
        {
            // 移动后重新核对命中，防止布局或遮挡在按下前发生变化。
            if (command.Kind is "click" or "drag" or "battleDrag")
            {
                var target = reader.Resolve(command.Target!);
                if (target == null || command.Width != Screen.width || command.Height != Screen.height ||
                    command.Destination is { } end && (target != dragTarget || reader.Resolve(end) is not { } dest ||
                        !reader.Ready(end, dest, dragEnd)) ||
                    (command.Kind == "drag"
                        ? target != dragTarget || dragReceiver == null || reader.DragReceiver(command.Target!, target, position) != dragReceiver
                        : !reader.Ready(command.Target!, target, position, command)))
                { pending = null; result(false, "按下前目标已不可操作", true); return; }
                InputSystem.QueueStateEvent(mouse!, new MouseState { position = position }.WithButton(MouseButton.Left));
            }
            else if (IsStep(command))
            {
                if (!DirectionKeys || !reader.StepReady(command, true))
                { pending = null; result(false, "按下前出口或移动方向已变化", true); return; }
                InputSystem.QueueStateEvent(keyboard!, new KeyboardState(command.Key!.Select(c => c switch
                {
                    'W' => Key.W, 'A' => Key.A, 'S' => Key.S, 'D' => Key.D,
                    _ => throw new InvalidOperationException("未知方向键")
                }).ToArray()));
            }
            else
            {
                if (IsFishingKey(command) && !reader.FishingKeyReady(command))
                { pending = null; result(false, "钓鱼界面已变化", true); return; }
                InputSystem.QueueStateEvent(keyboard!, new KeyboardState(ParseKey(command.Key)));
            }
            phase = command.Kind is "drag" or "battleDrag" ? 3 : 1;
            if (command.Kind == "battleDrag") pressFrame = Time.frameCount;
            nextStep = Time.realtimeSinceStartup + (command.Kind == "drag" ? 0.05f : command.HoldMs / 1000f);
        }
        else if (phase is 3 or 4)
        {
            var target = reader.Resolve(command.Target!);
            if (target == null || target != dragTarget || !target.activeInHierarchy || reader.IsBlocked() ||
                command.Width != Screen.width || command.Height != Screen.height)
            {
                InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
                CancelPointer = true;
                pending = null; result(false, "拖动期间目标或画面已变化", true); return;
            }
            if (command.Kind == "battleDrag" && Time.frameCount - pressFrame < 9) return;
            if (phase == 3)
            {
                // ScrollRect 在 BeginDrag 时才记下起点。先单独越过阈值，避免低帧率下一步到终点却没有位移。
                dragStart = Vector2.MoveTowards(dragStart, dragEnd, EventSystem.current.pixelDragThreshold + 1);
                dragSince = Time.realtimeSinceStartup;
                phase = 4;
            }
            var progress = Mathf.Clamp01((Time.realtimeSinceStartup - dragSince) / 0.3f);
            position = Vector2.Lerp(dragStart, dragEnd, progress);
            InputSystem.QueueStateEvent(mouse!, new MouseState { position = position }.WithButton(MouseButton.Left));
            if (progress >= 1)
            {
                phase = 1;
                nextStep = Time.realtimeSinceStartup + Math.Max(0.3f, command.HoldMs / 1000f);
            }
            else nextStep = Time.realtimeSinceStartup + 0.02f;
        }
        else if (phase == 1)
        {
            if (command.Tactics != null && (command.Width != Screen.width || command.Height != Screen.height || reader.IsBlocked()))
            {
                InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
                CancelPointer = true;
                pending = null; result(false, "战斗操作期间画面已变化", true); return;
            }
            if (command.Kind is "click" or "drag" or "battleDrag") InputSystem.QueueStateEvent(mouse!, new MouseState { position = position });
            else InputSystem.QueueStateEvent(keyboard!, new KeyboardState());
            phase = 2; nextStep = Time.realtimeSinceStartup + (IsFishingKey(command) ? 0.03f : 0.08f);
        }
        else
        {
            pending = null;
            dragTarget = dragReceiver = null;
            if (IsFishingKey(command) && !keyPolled && reader.FishingKeyReady(command))
                result(false, "未检测到游戏读取钓鱼按键，请检查插件与游戏版本", false);
            else if (command.ReleaseAt != null && !keyDelivered)
                result(false, "抛竿按键中断，等待确认钓场状态", true);
            else if (command.PressOn != null && !keyDelivered)
                result(false, "本次等待结束，未触发收线按键，等待新观测", true);
            else if (command.Kind == "key") result(true, null, false);
            else if (!releaseObserved) result(false, "UI 未处理鼠标抬起，无法确认输入", false);
            else if (pointerInterrupted) result(false, command.Kind == "drag" ?
                "UI 未向预期目标分发拖动" : "抬起时的点击接收者已变化或点击已取消", true);
            else result(true, null, false);
        }
    }
    private static bool IsStep(GameAction command) => command.Kind == "key" &&
        command.Target?.StartsWith("map.step:", StringComparison.Ordinal) == true;

    private static Key ParseKey(string? key) => key switch
    {
        "Escape" => Key.Escape, "Enter" => Key.Enter, "Space" => Key.Space, "Tab" => Key.Tab,
        _ => throw new InvalidOperationException("不支持的按键：" + key)
    };
    private static bool CheckFocus(StandaloneInputModule __instance, ref bool __result)
    {
        if (__instance.inputOverride is not GameInputBridge input || !input.Owner.Active) return true;
        __result = false; return false;
    }
    private static void ObservePointer(StandaloneInputModule __instance, PointerInputModule.MouseButtonEventData __0)
    {
        if (__instance.inputOverride is GameInputBridge adapter) adapter.Owner.ObserveRelease(__0);
    }
    private void ObserveRelease(PointerInputModule.MouseButtonEventData data)
    {
        if (CancelPointer && data.buttonData.button == PointerEventData.InputButton.Left && data.ReleasedThisFrame())
        {
            data.buttonData.eligibleForClick = false;
            CancelPointer = false;
            return;
        }
        if (pending?.Kind is not ("click" or "drag" or "battleDrag") || data.buttonData.button != PointerEventData.InputButton.Left) return;
        var pointer = data.buttonData;
        if (!data.ReleasedThisFrame()) return;
        if ((pending.Target is "fishing.hook" or "fishing.stamina" or "fishing.result" or "fishing.level" ||
            pending.Target?.StartsWith("fishing.sale.", StringComparison.Ordinal) == true) &&
            !FishingClickStillReady(pending))
            pointer.eligibleForClick = false;
        releaseObserved = true;
        if (pending.Tactics != null)
        {
            if (pending.Kind == "battleDrag" || GameReader.IsCell(pending.Target!))
            {
                pointer.eligibleForClick = false;
                return;
            }
            if (!reader.TacticsClickReady(pending, pointer.position)) pointer.eligibleForClick = false;
        }
        // 拖动按按下时捕获的接收者分发，移动后光标下的条目通常已经变化。
        var dragging = pending.Kind == "drag";
        var hit = dragging ? pointer.pointerDrag : pointer.pointerCurrentRaycast.gameObject;
        if (dragging) pointerInterrupted = !pointer.dragging || hit == null || hit != dragReceiver;
        else
        {
            var receiver = hit == null ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
            pointerInterrupted = pointer.pointerClick == null || receiver != pointer.pointerClick || !pointer.eligibleForClick;
        }
    }

    // 仅保护当前动作涉及的设备或按键，保留真实设备其余事件。
    private void Filter(InputEventPtr evt, InputDevice device)
    {
        if (device == mouse || device == keyboard || !(evt.IsA<StateEvent>() || evt.IsA<DeltaStateEvent>())) return;
        if (device is not Mouse && device is not Keyboard) return;
        if (device is Keyboard physicalKeys && editingNumber())
        {
            // IMGUI 独立接收文本。只屏蔽编辑时新按下的键，保留原先按住的键及抬起事件。
            foreach (var key in physicalKeys.allKeys)
                if (key.ReadValueFromEvent(evt, out var pressed) && pressed > 0 && !key.isPressed)
                    key.WriteValueIntoEvent(0f, evt);
            return;
        }
        if (!Active && bridge == null) return;
        if (Active && !Application.isFocused) { evt.handled = true; return; }
        if (device is Mouse physical)
        {
            if (physical.position.ReadValueFromEvent(evt, out var value)) physicalPoint = value;
            var point = physicalPoint ?? physical.position.ReadValue();
            bool Down(UnityEngine.InputSystem.Controls.ButtonControl button) =>
                button.ReadValueFromEvent(evt, out var pressed) ? pressed > 0 : button.isPressed;
            bool held = Down(physical.leftButton) || Down(physical.rightButton) || Down(physical.middleButton);
            bool captured = physicalGate.Block(VirtualPointer || OverPanel(point), !physicalHeld && held, held, physicalHeld && !held);
            physicalHeld = held;
            if (VirtualPointer || captured) evt.handled = true;
            else if (OverPanel(point) && physical.scroll.ReadValueFromEvent(evt, out _))
                physical.scroll.WriteValueIntoEvent(Vector2.zero, evt);
        }
        else if (device is Keyboard keys && pending is { Kind: "key" } action)
        {
            if (IsStep(action))
            {
                keys.wKey.WriteValueIntoEvent(0f, evt);
                keys.aKey.WriteValueIntoEvent(0f, evt);
                keys.sKey.WriteValueIntoEvent(0f, evt);
                keys.dKey.WriteValueIntoEvent(0f, evt);
            }
            else keys[ParseKey(action.Key)].WriteValueIntoEvent(0f, evt);
        }
    }

    public void Release()
    {
        if (VirtualPointer && phase != 0 && !releaseObserved) CancelPointer = true;
        dragTarget = dragReceiver = null;
        pending = null;
        if (!Active) return;
        Active = false;
        try
        {
            if (mouse != null) { InputSystem.ResetDevice(mouse); InputSystem.DisableDevice(mouse); }
            if (keyboard != null) { InputSystem.ResetDevice(keyboard); InputSystem.DisableDevice(keyboard); }
        }
        finally
        {
            InputSystem.settings.backgroundBehavior = backgroundBehavior;
            Application.runInBackground = runInBackground;
            if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
            if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            RestoreTactics();
        }
    }
    public void Dispose()
    {
        Release(); Detach(); InputSystem.onEvent -= Filter;
        harmony.UnpatchSelf();
        heldCast = null;
        if (mouse != null) InputSystem.RemoveDevice(mouse);
        if (keyboard != null) InputSystem.RemoveDevice(keyboard);
    }
}
