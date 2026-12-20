using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private sealed class NumberEdit(string title, int value, NumberRange range, Action<AppSettings, int> set)
    {
        public readonly string Title = title;
        public readonly int Original = value;
        public readonly NumberRange Range = range;
        public readonly Action<AppSettings, int> Set = set;
        public string Text = range.Format(value);
        public int Control;
    }

    private NumberEdit? number;
    private GUIStyle? numberStyle;
    private int releaseNumberControl;

    private void FinishNumber(bool cancel = false)
    {
        if (number is not { } edit) return;
        number = null;
        // 游戏失焦也会提交编辑，键盘焦点只能在绘制控制台时释放。
        releaseNumberControl = edit.Control;
        if (cancel) return;
        var range = edit.Range;
        if (!range.TryRead(edit.Text, out var value))
        {
            var format = range.Tenths ? "数值，最多一位小数" : "整数";
            ShowFeedback($"{edit.Title} · 请输入 {range.Format(range.Min)}～{range.Format(range.Max)} 的{format}");
            return;
        }
        if (value == edit.Original) return;
        edit.Set(draft, value);
        settingsChanged = true;
    }

    private void Number(ref float y, string title, int value, Action<AppSettings, int> set,
        int min = 0, int max = int.MaxValue, int step = 1, bool tenths = false)
    {
        Text(2, y, 365, title, Ink);
        var range = new NumberRange(min, max, tenths);
        var e = Event.current;
        int delta = e.control ? 1 : e.shift ? step * 10 : step;
        int next = value;
        if (Button(371, y, 48, "−")) next = Math.Max(min, value - delta);
        if (Button(562, y, 48, "+")) next = (int)Math.Min(max, (long)value + delta);
        if (next != value)
        {
            set(draft, next);
            settingsChanged = true;
        }

        var rect = new Rect(425, y, 131, 30);
        if (number?.Set == set)
        {
            if (e.type == EventType.KeyDown && e.keyCode is KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Tab or KeyCode.Escape)
            {
                FinishNumber(e.keyCode == KeyCode.Escape);
                e.Use();
            }
            else if (e.rawType == EventType.MouseDown && !rect.Contains(e.mousePosition))
                FinishNumber();
        }

        // 每次绘制都保留一个控件，点击下一行时按下和抬起的控件编号保持一致。
        if (number is { } edit && edit.Set == set)
        {
            numberStyle ??= new GUIStyle(GUI.skin.textField)
            {
                font = font, fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = false
            };
            GUI.SetNextControlName("Bd2Vacuum.Number");
            edit.Text = GUI.TextField(rect, edit.Text, numberStyle);
            if (edit.Control == 0)
            {
                GUI.FocusControl("Bd2Vacuum.Number");
                edit.Control = GUIUtility.keyboardControl;
                if (edit.Control != 0)
                    ((TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), edit.Control)).SelectAll();
            }
            else if (e.type == EventType.Repaint && GUIUtility.keyboardControl != edit.Control)
                FinishNumber();
        }
        else
        {
            Fill(rect, rect.Contains(e.mousePosition) ? Raised : Surface);
            Text(rect.x, y, rect.width, range.Format(value), Accent, 16, true);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                recording = Shortcut.None;
                number = new(title, value, range, set);
            }
        }
        y += 38;
    }
}
