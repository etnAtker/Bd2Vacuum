using Proto.Design.common;
using UnityEngine;
using gamfs;
using Side = ὭὯὩὬὩὥὤὩὨὡὯ;

namespace Bd2Vacuum.Game;

internal sealed partial class GameReader
{
    private static string TacticsText(int id) => ὧὩὯὫὢὡὡὤὭὢὦ.ὤὩὬὫὠὥὪὮὯὡὦ(id);
    internal static string CostumeName(int id) =>
        TacticsText(ὢὠὥὠὫὩὨὬὤὬὥ.ὫὣὪὧὪὦὠὡὨὨὨ(id).CostumeNameTextId);

    // 攻略按上、中、下三行从后向前排格。客户端按前排到后排，每排三格。
    internal static int GuideCell(int index) => index % 3 * 4 + 3 - index / 3;
    internal static string CharacterName(int id) => TacticsText(ὡὡὠὠὤὡὧὭὧὨὮ.ὦὭὨὮὢὨὨὨὨὠὫ(id).CharNameTextId);
    internal static int GridIndex(int cell) => (3 - cell % 4) * 3 + cell / 4;

    private TacticsState? ReadTactics(BattleState? battle, bool useOnlyCostume)
    {
        var bpm = BattlePlayManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        var board = Visible<TarosTacticsBingoUI>();
        var popup = Visible<TarosTacticsBingoBattleInfoPopupUI>();
        bool fighting = bpm != null && bpm.IsTarosTactics() && (battle?.Playing == true || battle?.WinVisible == true || battle?.LoseVisible == true);
        if (board == null && popup == null && !fighting) return null;
        var table = fighting ? bpm!.ὩὥὧὠὫὣὢὡὪὪὯ : popup == null ? null :
            Field(popup, "ὨὡὮὧὣὭὡὨὠὭὭ") as TacticsBingoTable;
        var grid = board == null ? null : board.GetComponentInChildren<TacticsBingoGridBoard>();
        var item = grid == null ? null : grid.GetComponentInChildren<TacticsBingoGridItem>();
        var binding = item == null ? null : Field(item, "ὧὢὮὪὧὨὣὢὨὮὩ") as TacticsBingoTable;
        if (table == null && binding == null || (fighting || popup != null) && table == null) return null;
        var state = new TacticsState
        {
            Group = (table ?? binding!).GroupId, Stage = table?.Id ?? 0,
            Board = !fighting && binding != null, Popup = !fighting && popup != null,
            Cleared = ὬὫὮὤὯὧὫὡὫὫὭ.ὪὩὠὭὭὮὮὩὧὩὠ.ToArray()
        };
        if (!fighting || battle!.Ended || bpm == null || Field(bpm, "_battleUI") is not BattleUI_TarosTactics ui || ui == null) return state;
        return ReadFormation(state, battle, bpm, ui, useOnlyCostume);
    }

    private TacticsState? ReadSolverBattle(BattleState? battle, bool allowTactics)
    {
        var bpm = BattlePlayManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (battle is not { Playing: true, Ended: false } || bpm == null ||
            Field(bpm, "_battleUI") is not BattleUIBase ui || ui == null) return null;
        var state = new TacticsState { FieldId = ui.GetInstanceID() };
        if (ui is BattleUI_TarosTactics)
        {
            if (!allowTactics || !bpm.IsTarosTactics() || bpm.ὩὥὧὠὫὣὢὡὪὪὯ is not { GroupId: > 0, Id: > 0 } table)
                return null;
            state.Group = table.GroupId;
            state.Stage = table.Id;
        }
        else if (ui is not BattleUI_FieldBattle) return null;
        ReadFormation(state, battle, bpm, ui, false);
        if (!state.Ready) return state;
        state.RedSp = bpm.GetPlayData(Side.TT_RED).ὥὭὮὦὡὥὩὠὢὬὫ;
        state.Fighters = new[] { Side.TT_BLUE, Side.TT_RED }.SelectMany(side =>
            bpm.GetTeamBattleCharList(side).Where(c => c.ὨὮὠὢὧὣὯὫὨὢὭ != 0 && !c.ὧὭὩὪὦὯὯὣὡὠὭ())
                .Select(c => new FieldUnit(side == Side.TT_BLUE, c.ὨὮὠὢὧὣὯὫὨὢὭ, c.ὩὯὬὨὧὩὠὭὨὭὬ,
                    side == Side.TT_BLUE ? -1 : c.ὧὯὣὨὭὢὮὯὡὦὩ, c.ὭὮὪὦὩὥὯὡὯὫὭ(), BattleSnapshot.IsDestructible(c),
                    side == Side.TT_BLUE ? 0 : BattleSnapshot.Reservation(c),
                    side == Side.TT_BLUE && c.ὣὧὨὩὨὨὩὯὭὪὣ ? c.ὪὦὮὢὢὯὡὭὤὪὭ : 0))).ToArray();
        state.Capture = () =>
        {
            var snapshot = BattleSnapshot.Read(bpm);
            if (state.Group != 0)
            {
                snapshot["group"] = state.Group;
                snapshot["stage"] = state.Stage;
            }
            return snapshot;
        };
        return state;
    }

    private static int TacticsKey(ὦὦὮὢὬὦὤὫὦὩὤ? unit) => unit == null ? 0 :
        unit.ὣὧὨὩὨὨὩὯὭὪὣ && unit.ὪὦὮὢὢὯὡὭὤὪὭ > 0 ? -unit.ὪὦὮὢὢὯὡὭὤὪὭ : unit.ὨὮὠὢὧὣὯὫὨὢὭ;

    private static TacticsState ReadFormation(TacticsState state, BattleState battle, BattlePlayManager bpm,
        BattleUIBase ui, bool useOnlyCostume)
    {
        state.Auto = battle.Auto;
        state.AutoSkill = PlayerPrefs.GetInt("is_auto_skill_battle") != 0;
        state.AutoBurst = PlayerPrefs.GetInt("is_auto_burst_battle") != 0;
        state.Turn = bpm.GetBattleTurn();
        state.Ready = bpm.ὡὤὦὦὪὩὤὤὨὢὯ && bpm.IsBlueTurn() && !ui.ὩὦὧὣὭὧὣὮὩὦὭ && ui.CanTouchUICondition();
        if (!state.Ready) return state;
        state.Sorting = ui.ὢὬὩὢὪὣὡὦὦὫὣ;
        state.Selected = TacticsKey(ui.GetActionSelectCharData());
        state.Sp = bpm.GetPlayData(ὭὯὩὬὩὥὤὩὨὡὯ.TT_BLUE).ὥὭὮὦὡὥὩὠὢὬὫ;
        state.Units = bpm.GetTeamBattleCharSequenceList(ὭὯὩὬὩὥὤὩὨὡὯ.TT_BLUE)
            .Where(c => c.ὨὮὠὢὧὣὯὫὨὢὭ != 0 && !c.ὧὭὩὪὦὯὯὣὡὠὭ()).Select(c =>
            {
                int id = c.ὨὮὠὢὧὣὯὫὨὢὭ, action = c.ὥὡὨὡὪὠὨὨὬὠὩ ? -1 : c.ὯὪὦὢὨὦὯὠὪὧὮ, index = c.ὧὯὣὨὭὢὮὯὡὦὩ;
                var name = CharacterName(id);
                bool pet = c.ὣὧὨὩὨὨὩὯὭὪὣ;
                // 按完整行动列表判断服装数量，冷却、沉默和滚动裁剪都不能让多套服装变成单套。
                var only = useOnlyCostume && !pet && c.ὪὮὪὤὨὢὪὡὢὮὭ is { } actions
                    ? TacticsCostume.Only(actions.Where(a => a.ὢὦὩὧὪὤὯὮὫὩὦ == ὡὥὦὮὬὧὬὬὣὥὮ.BCA_SKILL)
                        .Select(a => a.ὭὮὠὯὬὩὣὡὡὤὤ), CostumeName) : null;
                string? costume = action <= 0 || pet ? null : only?.Id == action ? only.Name : CostumeName(action);
                return new TacticsUnit(id, name, GuideCell(index), action, costume,
                    action > 0 ? c.ὬὯὩὪὩὨὥὫὫὤὫ(action) : 0, pet, only, pet ? c.ὪὦὮὢὢὯὡὭὤὪὭ : 0);
            }).ToArray();
        return state;
    }

    internal bool TacticsClickReady(GameAction command, Vector2 point)
    {
        var target = Resolve(command.Target!);
        return target != null && Screen.width == command.Width && Screen.height == command.Height &&
            Ready(command.Target!, target, point, command);
    }

    private bool TacticsCurrent(TacticsState expected)
    {
        var battle = ReadBattle(Visible<BattleResultUI>());
        var state = expected.FieldId != 0 ? ReadSolverBattle(battle, allowTactics: expected.Group != 0) :
            ReadTactics(battle, expected.Units.Any(u => u.OnlyCostume != null));
        return state != null && state.BattleKey == expected.BattleKey && state.Fighters.SequenceEqual(expected.Fighters) &&
            state.RedSp == expected.RedSp &&
            state.Turn == expected.Turn && state.Ready == expected.Ready && state.Popup == expected.Popup &&
            state.Board == expected.Board && state.Selected == expected.Selected && state.Sorting == expected.Sorting &&
            state.Auto == expected.Auto && state.AutoSkill == expected.AutoSkill && state.AutoBurst == expected.AutoBurst &&
            state.Sp == expected.Sp && state.Cleared.SequenceEqual(expected.Cleared) && state.Units.SequenceEqual(expected.Units);
    }

    private GameObject? ResolveTactics(string id)
    {
        var parts = id.Substring(8).Split(':');
        var key = parts[0];
        int arg = parts.Length > 1 ? int.Parse(parts[1]) : 0;
        if (key == "stage")
        {
            var board = Visible<TarosTacticsBingoUI>();
            if (board == null) return null;
            var cell = board.GetComponentsInChildren<TacticsBingoGridItem>().FirstOrDefault(item =>
                Field(item, "ὧὢὮὪὧὨὣὢὨὮὩ") is TacticsBingoTable row && row.Id == arg);
            return cell == null ? null : GameObjectOf(Field(cell, "_btnTouchArea") as Component);
        }
        if (key == "enter") return Child(GameObjectOf(Visible<TarosTacticsBingoBattleInfoPopupUI>()), "Button - Start");
        if (key == "exit")
        {
            var result = Visible<BattleResultUI>();
            return result == null ? null : Field(result, "_goWinSafeArea") as GameObject;
        }
        var bpm = BattlePlayManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        if (bpm == null || Field(bpm, "_battleUI") is not BattleUIBase ui || ui == null ||
            ui is not (BattleUI_TarosTactics or BattleUI_FieldBattle)) return null;
        if (key == "retry")
        {
            var pause = Visible<BattlePauseUI>();
            return pause == null ? null : GameObjectOf(Field(pause, "_RetryButton") as Component);
        }
        if (key is "previous" or "restart")
        {
            var popup = Visible<BattlePopupUI>();
            if (popup == null || Field(popup, "ὤὦὨὮὣὢὯὣὩὡὩ")?.ToString() != "BPT_RETRY") return null;
            return Field(popup, key == "previous" ? "_objRetryPreviousButton" : "_objRetryButton") as GameObject;
        }
        if (key == "cell") return GameObjectOf(bpm.GetGridItemTransform(ὭὯὩὬὩὥὤὩὨὡὯ.TT_BLUE, GridIndex(arg)));
        if (key == "slot")
        {
            var sequence = Field(ui, "ὧὪὩὩὤὮὧὣὤὧὩ") as BattleUISequenceChange;
            return sequence == null ? null : GameObjectOf(sequence.GetComponentsInChildren<BattleUICharInfoItem>()
                .FirstOrDefault(c => TacticsKey(c.ὦὦὮὢὬὦὤὫὦὩὤ) == arg));
        }
        if (key is "pause" or "auto" or "skill" or "burst" or "order" or "start")
        {
            var button = key switch
            {
                "pause" => Field(ui.ὯὤὩὠὬὥὯὨὠὤὠ, "_objPauseBtn"),
                "auto" => Field(ui.ὯὤὩὠὬὥὯὨὠὤὠ, "_objAutoBattleBtn"),
                "skill" => Field(ui.ὯὤὩὠὬὥὯὨὠὤὠ, "_objAutoSkillBtn"),
                "burst" => Field(ui.ὯὤὩὠὬὥὯὨὠὤὠ, "_objAutoBurstBtn"),
                "order" => Field(ui.ὪὪὥὧὭὪὧὫὮὪὪ, "_objCharSequenceChangeBtn"),
                _ => Field(ui, "_objBattleStartBtn")
            } as BattleUIButton;
            if (button == null || !button.ὠὮὦὧὯὤὢὯὠὪὮ || key != "order" && !button.ὧὥὯὣὫὣὩὫὦὮὠ) return null;
            return Field(button, "_objClickArea") as GameObject;
        }
        var unit = ui.GetActionSelectCharData();
        if (unit == null || TacticsKey(unit) != arg) return null;
        var select = (BattleUIComponent_CharActionSelect)Field(ui, "_charActionSelect")!;
        foreach (var card in select.GetComponentsInChildren<BattleUIComponent_CharActionSelectItem>())
        {
            var data = card.ὢὣὣὠὥὪὨὯὪὡὢ;
            var kind = data.ὢὦὩὧὪὤὯὮὫὩὦ;
            if (key == "repel" && kind == ὡὥὦὮὬὧὬὬὣὥὮ.BCA_KNOCKBACK ||
                key == "damage" && kind == ὡὥὦὮὬὧὬὬὣὥὮ.BCA_ATTACK) return card.gameObject;
            if (kind != ὡὥὦὮὬὧὬὬὣὥὮ.BCA_SKILL || IsVisible(Field(card, "_objCoolTime") as GameObject) ||
                IsVisible(Field(card, "_objInterrupt") as GameObject) || IsVisible(Field(card, "_objSilence") as GameObject)) continue;
            if (key == "skillId" && data.ὭὮὠὯὬὩὣὡὡὤὤ == int.Parse(parts[2]) &&
                !IsVisible(Field(card, "_objDisable") as GameObject)) return card.gameObject;
            if (key == "skills" && (unit.ὣὧὨὩὨὨὩὯὭὪὣ || CostumeName(data.ὭὮὠὯὬὩὣὡὡὤὤ) == parts[2])) return card.gameObject;
            if (key is not ("plus" or "minus") || unit.ὯὪὦὢὨὦὯὠὪὧὮ != data.ὭὮὠὯὬὩὣὡὡὤὤ) continue;
            var burst = card.GetComponentInChildren<BattleUIComponent_CharActionSelectItem_BurstUI>();
            return burst == null ? null : GameObjectOf(Field(burst, key == "plus" ? "_btnRight" : "_btnLeft") as Component);
        }
        return null;
    }

    internal static bool IsCell(string id) => id.StartsWith("tactics.cell:", StringComparison.Ordinal);
    private static Camera? GridCamera()
    {
        var manager = GameCameraManager.ὮὢὬὢὡὠὯὠὬὥὧ;
        return manager == null ? null : manager.ὡὠὧὪὨὡὪὬὨὫὡ;
    }

    private Vector2? GridPoint(GameObject target)
    {
        var camera = GridCamera();
        var collider = target.GetComponent<Collider>();
        if (camera == null || collider == null) return null;
        Vector2 p = camera.WorldToScreenPoint(collider.bounds.center);
        return GridHit(target, p) ? p : null;
    }

    private bool GridHit(GameObject target, Vector2 point)
    {
        var camera = GridCamera();
        var hit = TopHit(point);
        return camera != null && OnScreen(point) && (hit == null || hit.layer != LayerMask.NameToLayer("UI")) &&
            Physics.Raycast(camera.ScreenPointToRay(point), out var cell, float.PositiveInfinity, 1 << LayerMask.NameToLayer("BattleGridItem")) &&
            cell.collider.gameObject == target;
    }
}
