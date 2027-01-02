using UnityEngine;

namespace Bd2Vacuum;

public sealed partial class Plugin
{
    private bool arrangeOnly;

    private const int SolverGap = 12;
    private const int SolverStep = (Body + SolverGap) / 3;
    private const int SolverWidth = SolverStep - SolverGap;

    private bool SolverOption(int column, float y, string label, bool value, bool enabled)
    {
        int x = column * SolverStep;
        var rect = new Rect(x, y, SolverWidth, 32);
        bool hover = enabled && rect.Contains(Event.current.mousePosition);
        Fill(rect, hover ? Raised : Surface);
        Fill(new(x + 10, y + 7, 18, 18), enabled && (value || hover) ? Accent : Muted);
        Fill(new(x + 12, y + 9, 14, 14), Background);
        if (value) Fill(new(x + 15, y + 12, 8, 8), enabled ? Accent : Muted);
        Text(x + 38, y + 1, SolverWidth - 44, label, enabled ? Ink : Muted, 15);
        return enabled && GUI.Button(rect, GUIContent.none, GUIStyle.none);
    }

    private void SolverPanel(ref float y, BattleSolverRoutine solver, GameFrame frame)
    {
        var state = frame.Tactics;
        bool idle = !runner.Running && !testing;
        string? previewError = idle ? solver.CheckStart(frame, SolverMode.Search) : null;
        bool blocked = frame.Loading || frame.Blocked;
        if (blocked)
            Text(120, y, Body - 120, frame.Loading ? "游戏加载中" : "游戏界面暂不可操作", Muted, 15);
        else if (state is { Ready: true })
        {
            int enemies = state.Fighters.Count(u => !u.Ally && !u.Destructible);
            int objects = state.Fighters.Count(u => !u.Ally && u.Destructible);
            string stage = state.Group > 0 ? $"教材 {state.Group}-{state.Stage}    " : "";
            string extra = objects == 0 ? "" : $"    可破坏物 {objects}";
            Text(120, y, Body - 120, $"{stage}第 {state.Turn} 回合    我方 {state.Units.Length}    敌方 {enemies}{extra}    SP {state.Sp}", Ink, 15);
        }
        else if (previewError != null) Text(120, y, Body - 120, previewError, Muted, 15);
        y += 36;
        var options = draft.Solver;
        if (SolverOption(0, y, "仅执行此回合", arrangeOnly, idle)) arrangeOnly = !arrangeOnly;
        if (SolverOption(1, y, "允许减员", options.AllowCasualties, idle))
        {
            options.AllowCasualties = !options.AllowCasualties;
            settingsChanged = true;
        }
        if (SolverOption(2, y, "考虑暴击", options.AllowCritical, idle))
        {
            options.AllowCritical = !options.AllowCritical;
            settingsChanged = true;
        }
        y += 38;
        bool preview = idle && previewError == null;
        bool execute = preview || idle && solver.CheckStart(frame, SolverMode.Execute) == null;
        string scope = runner.Running && !solver.Executing ? $"时限 {applied.Solver.Seconds} 秒" :
            arrangeOnly ? "布阵后手动提交" : "自动提交整场";
        Text(10, y + 2, SolverWidth - 10, scope, execute && !arrangeOnly ? Alert : Muted, 15);
        if (Button(SolverStep, y, SolverWidth, "仅求解", false, preview, 34))
            request = () => { solver.Mode = SolverMode.Search; StartTask(); };
        string label = shortcuts.Solve == KeyCode.None ? "求解并执行" : $"求解并执行    {KeyName(settings.SolveKey)}";
        if (Button(2 * SolverStep, y, SolverWidth, label, execute, execute, 34))
            request = SolveAndExecute;
        y += 42;
        if (!blocked && state is { Ready: true } && previewError != null)
            Line(ref y, previewError, Muted, 15);
        if (solver.Plan == null) return;
        bool stale = idle && solver.Moves.Length > 0 && (state == null || !solver.Current(state));
        if (stale) Line(ref y, "上次方案 · 需重新求解", Muted, 15);
        foreach (var notice in solver.Plan.Notices) Line(ref y, notice, stale ? Muted : Ink, 14);
        for (int i = 0; i < solver.Moves.Length; i++)
        {
            if (i > 0) y += 8;
            Header(ref y, TurnColumns, $"第 {solver.FirstTurn + i * 2} 回合");
            for (int j = 0; j < solver.Moves[i].Length; j++)
            {
                var m = solver.Moves[i][j];
                string action = m.Action switch { "damage" => "普攻", "repel" => "击退", _ => m.Costume ?? "召唤物技能" };
                TurnRow(ref y, j, m.Name, m.Cell, action, m.Burst);
            }
        }
    }
}
