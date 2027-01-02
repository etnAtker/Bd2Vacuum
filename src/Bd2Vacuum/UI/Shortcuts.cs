using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private enum Shortcut { None, Solve, Toggle, Pause, Stop }
    private Shortcut recording;
    private (KeyCode Solve, KeyCode Toggle, KeyCode Pause, KeyCode Stop) shortcuts;

    private static bool CanBind(KeyCode key) =>
        key is KeyCode.Backspace or KeyCode.Tab or KeyCode.Return or KeyCode.Delete ||
        key >= KeyCode.Space && key <= KeyCode.Z || key >= KeyCode.Keypad0 && key <= KeyCode.F15;

    private static (KeyCode, KeyCode, KeyCode, KeyCode) ReadShortcuts(AppSettings value)
    {
        static KeyCode Parse(string name)
        {
            if (Enum.TryParse<KeyCode>(name, true, out var key) && CanBind(key) &&
                key.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)) return key;
            throw new InvalidDataException($"不支持的快捷键 · {name}");
        }
        return (value.SolveKey == "None" ? KeyCode.None : Parse(value.SolveKey),
            Parse(value.ToggleKey), Parse(value.PauseKey), Parse(value.StopKey));
    }

    // 录入和执行都读取 Unity 的真实按键，录入这一帧不触发原快捷键。
    private void RecordShortcut()
    {
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0))
        {
            recording = Shortcut.None;
            return;
        }
        if (!Input.anyKeyDown) return;
        foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
        {
            if (!CanBind(key) || !Input.GetKeyDown(key)) continue;
            switch (recording)
            {
                case Shortcut.Solve: draft.SolveKey = key.ToString(); break;
                case Shortcut.Toggle: draft.ToggleKey = key.ToString(); break;
                case Shortcut.Pause: draft.PauseKey = key.ToString(); break;
                case Shortcut.Stop: draft.StopKey = key.ToString(); break;
            }
            settingsChanged = true;
            recording = Shortcut.None;
            break;
        }
    }

    private static string KeyName(string name) => name switch
    {
        "None" => "未绑定",
        "Space" => "空格", "Backspace" => "退格", "Return" => "回车",
        "LeftArrow" => "←", "RightArrow" => "→", "UpArrow" => "↑", "DownArrow" => "↓",
        "KeypadMultiply" => "Num *", "KeypadDivide" => "Num /", "KeypadPlus" => "Num +",
        "KeypadMinus" => "Num -", "KeypadPeriod" => "Num .", "KeypadEquals" => "Num =",
        "KeypadEnter" => "Num ↵",
        _ => name.Replace("Alpha", "").Replace("Keypad", "Num ")
    };

    private void ShortcutSettings(ref float y)
    {
        Line(ref y, "快捷键", Accent, 15);
        if (Button(481, y - 32, 129, "恢复默认键"))
        {
            var defaults = new AppSettings();
            draft.SolveKey = defaults.SolveKey;
            draft.ToggleKey = defaults.ToggleKey;
            draft.PauseKey = defaults.PauseKey;
            draft.StopKey = defaults.StopKey;
            settingsChanged = true;
        }
        void Edit(float x, float top, Shortcut action, string caption, string name)
        {
            bool waiting = recording == action;
            if (Button(x, top, 301, waiting ? "请按新键…" : $"{caption}    {KeyName(name)}", waiting))
                recording = action;
        }
        Edit(0, y, Shortcut.Solve, "求解并执行", draft.SolveKey);
        Edit(309, y, Shortcut.Toggle, "面板", draft.ToggleKey);
        y += 38;
        Edit(0, y, Shortcut.Pause, "暂停 / 继续", draft.PauseKey);
        Edit(309, y, Shortcut.Stop, "停止", draft.StopKey);
        y += 38;
    }
}
