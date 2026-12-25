using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private static readonly Color Background = new Color32(21, 25, 34, 249);
    private static readonly Color Surface = new Color32(33, 40, 53, 255);
    private static readonly Color Raised = new Color32(48, 59, 77, 255);
    private static readonly Color Ink = new Color32(239, 243, 249, 255);
    private static readonly Color Muted = new Color32(166, 182, 201, 255);
    private static readonly Color Accent = new Color32(112, 225, 192, 255);
    private static readonly Color Alert = new Color32(255, 162, 127, 255);
    private static string TaskName(TaskKind task) => task switch
    {
        TaskKind.MapResource => "地图资源",
        TaskKind.Fishing => "自动钓鱼",
        TaskKind.Tactics => "战术教材",
        TaskKind.BattleSolver => "战斗求解",
        TaskKind.MainStory => "主线探索",
        TaskKind.EquipmentCollection => "装备补缺",
        _ => throw new ArgumentOutOfRangeException(nameof(task))
    };

    private static readonly string[] Tabs = ["任务看板", "任务设置", "通用配置", "运行日志", "调试工具"];
    private const int Width = 844, Height = 548, Body = 612, BarWidth = 530;
    private int View => tab == 3 ? 338 : 378;
    private Font? font;
    private GUIStyle label = null!;
    private bool expanded, dragging, hidden;
    private int tab, taskDrag = -1;
    private Rect panel = new(0, 0, Width, Height), bar = new(18, 18, BarWidth, 40);
    private float scale = 1, contentHeight;
    private Vector2 scroll, taskScroll, offset;
    private const int TaskStep = 41, TaskView = TaskStep * 6;
    private string feedback = "", mapBarText = "";
    private float feedbackUntil;

    private void ShowFeedback(string text)
    {
        feedback = text;
        feedbackUntil = Time.realtimeSinceStartup + 2.5f;
    }

    private bool OverlayVisible => expanded || !hidden && (runner.Running || dragging || Time.realtimeSinceStartup < feedbackUntil);
    private Vector2 GuiPoint(Vector2 point) => new Vector2(point.x, Screen.height - point.y) / scale;
    private bool OverPanel(Vector2 point) => OverlayVisible && scale > 0 &&
        (dragging || taskDrag >= 0 || (expanded ? panel : bar).Contains(GuiPoint(point)));

    private void FinishWindowDrag()
    {
        if (!dragging) return;
        dragging = false;
        if (expanded) draft.PanelPosition = new(panel.x, panel.y);
        else draft.BarPosition = new(bar.x, bar.y);
        settingsChanged = true;
    }

    private void DragWindow(ref Rect window, float handleWidth, float handleHeight)
    {
        var e = Event.current;
        var pointer = GuiPoint(Input.mousePosition);
        float maxX = Screen.width / scale - window.width, maxY = Screen.height / scale - window.height;
        if (dragging && (!Application.isFocused || !Input.GetMouseButton(0))) FinishWindowDrag();
        if (!dragging)
        {
            // 分辨率或状态条宽度变化只影响绘制位置，保留用户拖动的落点。
            (window.x, window.y) = WindowPosition.Fit(expanded ? draft.PanelPosition : draft.BarPosition, maxX, maxY);
        }
        if (e.type == EventType.MouseDown && e.button == 0 && Application.isFocused &&
            new Rect(window.x, window.y, handleWidth, handleHeight).Contains(pointer))
        {
            dragging = true;
            offset = pointer - window.position;
            e.Use();
        }
        if (dragging)
        {
            window.x = Mathf.Clamp(pointer.x - offset.x, 0, maxX);
            window.y = Mathf.Clamp(pointer.y - offset.y, 0, maxY);
            if (e.type == EventType.MouseDrag) e.Use();
        }
    }

    private void AdjustZoom(int delta)
    {
        draft.WindowZoom = Math.Clamp(draft.WindowZoom + delta, AppSettings.MinZoom, AppSettings.MaxZoom);
        settingsChanged = true;
    }

    private void TogglePanel()
    {
        FinishWindowDrag();
        FinishNumber();
        expanded = !expanded;
        recording = Shortcut.None;
        packDrag = 0;
        taskDrag = -1;
        nextRead = 0;
        if (!expanded) estimate.Dispose();
    }

    public void Draw()
    {
        if (input == null || !OverlayVisible) return;
#if BATTLE_PROBE
        long drawStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var matrix = GUI.matrix;
        var color = GUI.color;
        var depth = GUI.depth;
        try
        {
            if (releaseNumberControl != 0)
            {
                if (GUIUtility.keyboardControl == releaseNumberControl) GUIUtility.keyboardControl = 0;
                releaseNumberControl = 0;
            }
            if (font == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 16);
                if (font == null) throw new InvalidOperationException("无法创建中文字体");
                label = new GUIStyle { font = font, clipping = TextClipping.Clip, richText = false };
            }
            GUI.depth = -10000;
            scale = Mathf.Min(draft.WindowZoom / 100f, (Screen.width - 8f) / Width, (Screen.height - 8f) / Height);
            if (scale <= 0) return;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            GUI.color = new Color(1, 1, 1, draft.WindowOpacity / 100f);
            if (!expanded)
            {
                const int buttonWidth = 68;
                bool showMap = runner.Running && selected == TaskKind.MapResource;
                bar.width = showMap ? 610 : BarWidth;
                DragWindow(ref bar, bar.width - buttonWidth - 6, bar.height);
                Fill(bar, Background);
                Fill(new(bar.x, bar.y, 4, bar.height), Accent);
                float buttonX = bar.xMax - buttonWidth - 6;
                var detail = runner.Status switch
                {
                    FishingStatus fishing => fishing.StatusBarText(),
                    _ when showMap => mapBarText,
                    var status => status?.Message
                };
                Text(bar.x + 16, bar.y + 5, buttonX - bar.x - 24,
                    runner.Running ? $"{TaskName(selected)}  /  {StateLabel}    {detail}" : feedback, Ink);
                if (Button(buttonX, bar.y + 5, buttonWidth, "控制台", true)) TogglePanel();
                return;
            }
            DragWindow(ref panel, host.AvailableVersion == null ? 650 : 527, 54);
            GUI.BeginGroup(panel);
            try { DrawWindow(); } finally { GUI.EndGroup(); }
        }
        catch (ExitGUIException) { throw; }
        catch (Exception error)
        {
            FinishNumber(cancel: true);
            expanded = false; dragging = false; hidden = true; taskDrag = -1; recording = Shortcut.None;
            request = () => Stop("控制台绘制失败 · " + error.Message);
            host.Error(error);
        }
        finally
        {
            GUI.matrix = matrix; GUI.color = color; GUI.depth = depth;
            var e = Event.current;
            if ((e.isMouse || e.type == EventType.ScrollWheel) && OverPanel(Input.mousePosition)) e.Use();
#if BATTLE_PROBE
            drawTicks += System.Diagnostics.Stopwatch.GetTimestamp() - drawStart;
#endif
        }
    }

    private string StateLabel => testing ? "测试中" : pausing ? "正在暂停" : runner.Paused ? "已暂停" :
        runner.Running ? "执行中" : runner.Status?.Phase switch
        {
            "completed" => "已完成", "faulted" => "需要处理", "stopped" => "已停止", _ => "待机"
        };

    private static int DropTarget(int from, int count, Rect firstRow)
    {
        var pointer = Event.current.mousePosition;
        if (pointer.x < firstRow.x || pointer.x >= firstRow.xMax) return -1;
        var (target, gap) = ListReorder.Locate(from, count, pointer.y - firstRow.y, firstRow.height);
        if (gap >= 0) Fill(new(firstRow.x, firstRow.y + gap * firstRow.height - 1, firstRow.width, 2), Accent);
        return target;
    }

    private void TaskList()
    {
        var e = Event.current;
        var order = settings.TaskOrder;
        if (!Application.isFocused || e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            taskDrag = -1;

        var view = new Rect(12, 66, 152, TaskView);
        int height = TaskStep * order.Length;
        float width = view.width - (height > TaskView ? 20 : 0);
        bool inside = view.Contains(e.mousePosition);
        if (taskDrag >= 0 && inside && e.type == EventType.Repaint)
            taskScroll.y = ListReorder.DragScroll(taskScroll.y, e.mousePosition.y - view.y, TaskView, height);
        taskScroll = GUI.BeginScrollView(view, taskScroll, new Rect(0, 0, width, height));
        try { TaskRows(order, width, inside); }
        finally { GUI.EndScrollView(); }
    }

    private void TaskRows(TaskKind[] order, float width, bool inside)
    {
        var e = Event.current;
        for (int i = 0; i < order.Length; i++)
        {
            var task = order[i];
            int y = 2 + TaskStep * i;
            var handle = new Rect(0, y, 30, 37);
            bool hover = inside && handle.Contains(e.mousePosition);
            if (hover && e.type == EventType.MouseDown && e.button == 0)
            {
                taskDrag = i;
                e.Use();
            }
            Fill(handle, taskDrag == i ? Accent : Raised);
            Text(handle.x, y + 4, handle.width, "≡", taskDrag == i ? Background : hover ? Ink : Muted, 20, true);
            if (Button(32, y, width - 32, TaskName(task), selected == task, !runner.Running && !testing && taskDrag < 0, 37))
                request = () => { SelectTask(task); tab = 0; };
        }
        if (taskDrag < 0) return;
        int drop = inside ? DropTarget(taskDrag, order.Length, new(0, 0, width, TaskStep)) : -1;
        if (e.rawType == EventType.MouseUp && e.button == 0)
        {
            int from = taskDrag;
            taskDrag = -1;
            if (drop >= 0) request = () => MoveTask(from, drop);
            e.Use();
        }
        else if (e.type == EventType.MouseDrag) e.Use();
        else if (e.type == EventType.Repaint && !Input.GetMouseButton(0)) taskDrag = -1;
    }

    private void DrawWindow()
    {
        Fill(new(0, 0, Width, Height), Background);
        Fill(new(0, 0, Width, 3), Accent);
        Text(22, 12, 148, "棕色吸尘器", Ink, 20);
        Text(148, 13, 158, host.Development ? host.VersionLabel : $"Bd2Vacuum   {host.VersionLabel}", Muted, 14);
        var keyWidth = host.AvailableVersion == null ? 113 : 80;
        var keyX = host.AvailableVersion == null ? 309 : 285;
        Text(keyX, 13, keyWidth, $"{KeyName(settings.ToggleKey)}  面板", Muted, 14, true);
        Text(keyX + keyWidth, 13, keyWidth, $"{KeyName(settings.PauseKey)}  暂停", Muted, 14, true);
        Text(keyX + 2 * keyWidth, 13, keyWidth, $"{KeyName(settings.StopKey)}  停止", Muted, 14, true);
        if (host.AvailableVersion is { } update)
        {
            if (Button(535, 11, 113, $"更新至 {update}", true)) host.Download();
        }
        if (Button(659, 11, 36, "−")) AdjustZoom(-10);
        if (Button(699, 11, 36, "+")) AdjustZoom(10);
        if (Button(745, 11, 78, "收起")) TogglePanel();
        Fill(new(0, 54, 176, Height - 54), Surface);
        TaskList();
        Fill(new(12, 314, 152, 1), Raised);
        Text(22, 332, 140, StateLabel, runner.Status?.Phase == "faulted" ? Alert : Accent, 18);
        Text(22, 365, 140, $"用时  {runner.Elapsed:hh\\:mm\\:ss}", Muted);
        if ((runner.Running || selected != TaskKind.BattleSolver) &&
            Button(12, 408, 152, runner.Running ? runner.Paused ? "继续执行" : "暂停" : "开始执行",
            true, !testing && !pausing, 44)) request = runner.Running ? Pause : StartTask;
        if ((selected != TaskKind.BattleSolver || runner.Running || testing) &&
            Button(12, 464, 152, runner.Running && runner.Status?.State == "solver" ? "取消" : "停止",
            false, runner.Running || testing, 42)) request = () => Stop();
        for (int i = 0; i < Tabs.Length; i++)
        {
            if (!Button(196 + i * 126, 64, 120, Tabs[i], tab == i, true, 36)) continue;
            FinishNumber();
            confirmTest = null;
            tab = i; scroll = Vector2.zero; contentHeight = 0; packDrag = 0; nextRead = 0;
        }
        var view = new Rect(198, 116, Body + 20, View);
        if (packDrag != 0 && Event.current.type == EventType.Repaint)
            scroll.y = ListReorder.DragScroll(scroll.y, Event.current.mousePosition.y - view.y, View, contentHeight);
        scroll = GUI.BeginScrollView(view, scroll, new Rect(0, 0, Body, Mathf.Max(contentHeight, View)));
        try
        {
            float y = 0;
            switch (tab)
            {
                case 0: Dashboard(ref y); break;
                case 1: TaskSettings(ref y); break;
                case 2: CommonSettings(ref y); break;
                case 3:
                    foreach (var item in history.Reverse()) Line(ref y, item, Ink, 14);
                    if (history.Count == 0) Line(ref y, "暂无记录", Muted);
                    break;
                case 4: Diagnostics(ref y); break;
            }
            contentHeight = y;
        }
        finally { GUI.EndScrollView(); }
        if (tab == 3)
        {
            Text(198, 462, 460, $"{history.Count} 条  ·  文件日志{(settings.WriteLog ? "已开启" : "已关闭")}", Muted);
            if (Button(704, 462, 110, "清空列表")) history.Clear();
        }
        Fill(new(176, 502, Width - 176, 46), Surface);
        var status = runner.Status?.Message;
        if (status == null && tab == 0 && selected != TaskKind.BattleSolver && latest is { Loading: false, Blocked: false })
            status = startHint.Length == 0 ? "准备就绪" : startHint;
        Text(198, 510, 628, Time.realtimeSinceStartup < feedbackUntil ? feedback : status ?? "", Ink, 14);
    }

    private static void Fill(Rect rect, Color color)
    {
        if (Event.current.type != EventType.Repaint) return;
        var tint = GUI.color;
        color.a = Mathf.Clamp01(color.a) * tint.a;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = tint;
    }

    private void Text(float x, float y, float w, string text, Color color, int size = 16, bool center = false)
    {
        if (Event.current.type != EventType.Repaint) return;
        label.fontSize = size;
        label.normal.textColor = color;
        label.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        GUI.Label(new Rect(x, y, w, 30), text, label);
    }

    private bool Button(float x, float y, float w, string caption, bool active = false, bool enabled = true, float h = 30)
    {
        Rect r = new(x, y, w, h);
        Fill(r, active ? Accent : enabled && r.Contains(Event.current.mousePosition) ? Raised * 1.3f : Raised);
        Text(x, y + (h - 30) / 2, w, caption, active ? Background : enabled ? Ink : Muted, 15, true);
        return enabled && GUI.Button(r, GUIContent.none, GUIStyle.none);
    }

    private void Line(ref float y, string text, Color color, int size = 16)
    {
        Text(2, y, Body - 5, text, color, size);
        y += 32;
    }
}
