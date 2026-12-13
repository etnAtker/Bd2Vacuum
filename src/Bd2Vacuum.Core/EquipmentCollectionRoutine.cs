using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed class EquipmentCollectionRoutine : IRoutine
{
    private readonly EquipmentCollectionSettings settings;
    public EquipmentCollectionRoutine(EquipmentCollectionSettings? settings = null) => this.settings = (settings ?? new()) with { };
    public string Name => "珍藏集装备补缺";
    public Watch Watch { get; } = new()
    {
        Topics = ["equipmentCollection", "equipmentCrafting"],
        Targets = ["craft.recipes", "craft.list", "craft.back", "craft.make", "craft.minimum", "craft.plus", "craft.minus", "craft.ten", "craft.result.close"]
    };

    public string? CheckStart(Observation observation)
    {
        if (observation.EquipmentCollection is not { Entries.Length: > 0 } || observation.EquipmentCrafting is not { } craft)
            return "等待装备收藏和制造数据，请确认探针已更新";
        if (!craft.SelectVisible && !craft.DetailVisible) return "请先打开装备制造列表或制造详情";
        if (craft.Busy) return "请等待当前制造结束";
        if (craft.CharacterId == null) return "未读取到制造角色";
        return null;
    }

    public IRoutineSession CreateSession(Observation initial, ExecutionSettings settings)
    {
        if (CheckStart(initial) is { } error) throw new InvalidOperationException(error);
        this.settings.Validate(); settings.Validate();
        return new Session(initial.EquipmentCrafting!.CharacterId!.Value, settings with { }, this.settings with { });
    }

    private sealed class Session(int characterId, ExecutionSettings settings, EquipmentCollectionSettings taskSettings) : IRoutineSession
    {
        private sealed record ActionStep(string Key, InputCommand Command, Func<Observation, bool> Confirm, string Message,
            long? TimeoutMs = null, int EquipmentCountBefore = -1);
        private readonly EquipmentBatchPolicy batchPolicy = new(taskSettings.AllowedExtraCraftPercent);
        private ActionStep? pending;
        private bool inFlight;
        private long lastSequence = -1, waitingSince, pendingSince;
        private string stableKey = "";
        private int stableCount, completedCrafts;
        private int? currentRecipeId;
        private bool awaitingResult;
        public RoutineStatus Status { get; private set; } = new("equipment", "running", "读取装备收藏缺口");
        public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";

        public InputCommand? Advance(long now, Observation observation)
        {
            if (Finished || inFlight) return null;
            if (waitingSince == 0) waitingSince = now;
            var timeout = pending?.TimeoutMs ?? (awaitingResult ? taskSettings.ResultTimeoutSeconds * 1000L : settings.ConfirmationTimeoutMs);
            if (now - (pending == null ? waitingSince : pendingSince) >= timeout)
            { Fail(pending == null ? "制造界面等待超时，请检查游戏画面" : "动作结果确认超时，请检查游戏画面后重新开始"); return null; }
            if (lastSequence >= observation.Sequence) return null;
            lastSequence = observation.Sequence;
            if (observation.EquipmentCrafting?.CharacterId is { } current && current != characterId)
            { Fail("制造角色已变化"); return null; }
            if (pending != null)
            {
                if (!Stable("confirm", !observation.Loading && !observation.Blocked && pending.Confirm(observation))) return null;
                if (pending.EquipmentCountBefore >= 0)
                { completedCrafts += observation.EquipmentCrafting!.EquipmentCount - pending.EquipmentCountBefore; awaitingResult = true; }
                pending = null; waitingSince = now; ResetObservations();
                return null;
            }
            if (observation.Loading || observation.Blocked || observation.EquipmentCollection == null ||
                observation.EquipmentCrafting is not { } craft || craft.Busy)
            { ResetObservations(); return null; }

            ActionStep? next = null;
            if (observation.Ui.ContainsKey("craft.result.close"))
                next = Click("craft.result.close", state => !state.Ui.ContainsKey("craft.result.close"), "关闭制造结果");
            else if (observation.VisibleUi.Contains("ItemGetPopupUI"))
            { SetStatus("running", "等待制造结果关闭控件"); ResetObservations(); return null; }
            else
            {
                var plan = EquipmentCollectionPlanner.Create(observation.EquipmentCollection, craft, taskSettings);
                if (plan.Complete)
                {
                    if (Stable("complete", true)) SetStatus("completed", $"所选范围的 {plan.Total} 个品质收藏已点亮，本次制造 {completedCrafts} 件");
                    return null;
                }
                if (!craft.SelectVisible && !craft.DetailVisible) { ResetObservations(); return null; }
                if (awaitingResult) { awaitingResult = false; waitingSince = now; }
                if (taskSettings.MaxCrafts > 0 && completedCrafts >= taskSettings.MaxCrafts)
                { SetStatus("stopped", $"已达到本次制造上限（{completedCrafts} 件）"); return null; }
                if (craft.EquipmentCount >= craft.EquipmentCapacity) { Fail("装备栏已满，请整理装备后继续"); return null; }
                var recipe = EquipmentCollectionPlanner.ChooseRecipe(plan, craft);
                if (recipe == null)
                {
                    Fail(plan.CandidateRecipes.Count == 0 ? "剩余收藏没有对应制造配方" : "剩余配方的等级、材料或天赋药不足"); return null;
                }
                currentRecipeId = recipe.Id;
                var name = $"{recipe.Name} · 本次已制造 {completedCrafts} 件";
                if (craft.DetailVisible)
                {
                    if (craft.SelectedRecipeId != recipe.Id)
                        next = Click("craft.back", state => state.EquipmentCrafting?.SelectVisible == true, "返回制造列表");
                    else
                    {
                        var count = BatchCount(plan, recipe, craft);
                        if (count < 1) { Fail("当前配方可制造数量不足，请检查制造界面"); return null; }
                        if (craft.Quantity != count) next = ChangeQuantity(craft, recipe.Id, count);
                        else
                        {
                            var before = craft.EquipmentCount;
                            next = new($"make:{recipe.Id}:{before}:{count}", new() { Kind = "click", Target = "craft.make" },
                                state => state.EquipmentCrafting is { Busy: false } result && result.EquipmentCount >= before + count,
                                $"制造 {count} 件 · {name}", taskSettings.ResultTimeoutSeconds * 1000L, before);
                        }
                    }
                }
                else if (!craft.ListedRecipeIds.Contains(recipe.Id))
                { Fail("目标配方被筛选条件隐藏，请清除制造列表筛选后继续"); return null; }
                else
                {
                    var target = "craft.recipe:" + recipe.Id;
                    if (RoutineMachine.CanClick(target, observation))
                        next = Click(target, state => state.EquipmentCrafting is { DetailVisible: true } detail && detail.SelectedRecipeId == recipe.Id,
                            "选择 " + name);
                    else if (observation.Ui.TryGetValue(target, out var slot) && observation.Ui.TryGetValue("craft.list", out var list))
                    {
                        var grip = observation.Ui.Where(pair => pair.Key.StartsWith("craft.recipe:", StringComparison.Ordinal) && pair.Value.CanDrag())
                            .OrderBy(pair => Math.Abs(pair.Value.Y - list.Y) + Math.Abs(pair.Value.X - list.X)).FirstOrDefault();
                        if (grip.Value == null) { ResetObservations(); return null; }
                        var y = slot.Y;
                        var distance = Math.Clamp(grip.Value.Y - y, -observation.Height / 4f, observation.Height / 4f);
                        if (Math.Abs(distance) < 40) { ResetObservations(); return null; }
                        next = new("drag:" + recipe.Id, new() { Kind = "drag", Target = grip.Key, DragY = distance },
                            state => state.Ui.TryGetValue(target, out var moved) && (moved.Clickable || Math.Abs(moved.Y - y) > 1), "定位 " + name);
                    }
                }
            }
            if (next == null || !(next.Command.Kind == "drag" ? RoutineMachine.CanDrag(next.Command.Target!, observation) :
                RoutineMachine.CanClick(next.Command.Target!, observation))) { ResetObservations(); return null; }
            SetStatus("running", next.Message);
            if (!Stable(next.Key, true)) return null;
            pending = next; inFlight = true; pendingSince = now; ResetObservations();
            SetStatus("confirming", next.Message);
            return next.Command;
        }

        private static ActionStep Click(string target, Func<Observation, bool> confirm, string message) =>
            new(target, new() { Kind = "click", Target = target }, confirm, message);

        private int BatchCount(EquipmentCollectionPlan plan, EquipmentCraftRecipe recipe, EquipmentCraftingState craft)
        {
            var count = batchPolicy.BatchSize(EquipmentCollectionPlanner.MissingQualities(plan, recipe));
            count = Math.Min(count, Math.Min(craft.MaxQuantity, craft.EquipmentCapacity - craft.EquipmentCount));
            if (taskSettings.MaxCrafts > 0) count = Math.Min(count, taskSettings.MaxCrafts - completedCrafts);
            if (recipe.CatalystCost is > 0) count = (int)Math.Min(count, craft.Catalyst / recipe.CatalystCost.Value);
            foreach (var material in recipe.Materials.Where(material => material.Required > 0))
                count = Math.Min(count, material.Owned / material.Required);
            return count;
        }

        private static ActionStep ChangeQuantity(EquipmentCraftingState craft, int recipeId, int desired)
        {
            string target; int quantity;
            if (craft.Quantity > desired)
            {
                var reset = desired == 1 || craft.Quantity - desired > desired;
                target = reset ? "craft.minimum" : "craft.minus";
                quantity = reset ? 1 : craft.Quantity - 1;
            }
            else
            {
                var ten = Math.Min(10, craft.MaxQuantity);
                var jump = craft.Quantity == 1 && 1 + Math.Abs(ten - desired) < desired - craft.Quantity;
                target = jump ? "craft.ten" : "craft.plus";
                quantity = jump ? ten : craft.Quantity + 1;
            }
            return Click(target, state => state.EquipmentCrafting is { DetailVisible: true } detail &&
                detail.SelectedRecipeId == recipeId && detail.Quantity == quantity, $"调整制造数量至 {quantity} 件 · 目标 {desired} 件");
        }
        private bool Stable(string key, bool satisfied)
        {
            if (stableKey != key || !satisfied) { stableKey = key; stableCount = 0; }
            if (satisfied) stableCount++;
            return stableCount >= settings.StableFrames;
        }
        public void ActionCompleted(long afterSequence, bool interrupted)
        {
            inFlight = false; lastSequence = Math.Max(lastSequence, afterSequence); ResetObservations();
            if (interrupted) Fail("输入被打断，请检查游戏画面后重新开始");
        }
        public void ResetObservations() { stableKey = ""; stableCount = 0; }
        private void SetStatus(string phase, string message) => Status = new(currentRecipeId is { } id ? "recipe:" + id : "equipment", phase, message);
        public void Fail(string message) { inFlight = false; SetStatus("faulted", message); }
        public void Stop() => SetStatus("stopped", "已停止");
    }
}
