using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed record FishingStatus(string State, string Phase, string Message, int Casts, int Catches, string? LastCatch, int Sold = 0)
    : RoutineStatus(State, Phase, Message);

public sealed class FishingRoutine(FishingSettings? options = null) : IRoutine
{
    private readonly FishingSettings settings = (options ?? new FishingSettings()) with { };
    public string Name => "自动钓鱼";
    public Watch Watch { get; } = new()
    {
        Topics = ["fishing"],
        Targets = ["fishing.cast", "fishing.hook", "fishing.fight", "fishing.result", "fishing.level", "fishing.stamina"]
    };

    public string? CheckStart(Observation observation) => StartIssue(observation, settings);

    public static string? StartIssue(Observation observation, FishingSettings settings)
    {
        if (observation.Fishing is not { AreaId: > 0, Capacity: > 0 } fish)
            return "请进入钓场，站在可抛竿的位置并面向水域";
        if (fish.Phase == "Auto") return "请先结束游戏内的自动钓鱼";
        if (fish.Phase != "None" || fish.Busy || fish.RequestPending) return "请等当前一竿结束并关闭结算";
        if (fish.StaminaError || observation.Ui.ContainsKey("fishing.stamina")) return "请先关闭鱼的耐力未耗尽提示，等待钓场界面恢复";
        if (fish.Count < 0 || fish.Count > fish.Capacity) return "鱼篓数量异常";
        if (fish.Sale is { InventoryOpen: true } or { ShopOpen: true } or { ConfirmOpen: true }) return "请先关闭背包、商店和卖出确认窗口";
        if (settings.AutoSell && fish.Sale == null) return "当前探针缺少鱼篓出售状态，请更新探针并重启游戏";
        var sell = settings.ShouldSell(fish);
        if (fish.Count >= fish.Capacity && !sell) return "鱼篓已满，请先整理鱼篓";
        if (!fish.CanCast && fish.Count < fish.Capacity) return "请在钓点面向水域，等抛竿按钮亮起";
        if (!fish.SupportsCastKey) return "当前探针不支持空格抛竿，请更新探针并重启游戏";
        if (settings.ValidationIssue() is { } issue) return issue;
        if (settings.CustomWeakAim && !fish.SupportsWeakAim) return "当前探针不支持自定义暴击区范围，请更新探针并重启游戏";
        if (sell) return RoutineMachine.CanClick("fishing.sale.open", observation) ? null : "请关闭弹窗并等待商店按钮可用";
        return RoutineMachine.CanClick("fishing.cast", observation) ? null : "请关闭弹窗并等待抛竿按钮可用";
    }

    public IRoutineSession CreateSession(Observation initial, ExecutionSettings execution)
    {
        if (CheckStart(initial) is { } reason) throw new InvalidOperationException(reason);
        execution.Validate();
        var fish = initial.Fishing!;
        return new Session(fish.AreaId, fish.Count, settings, execution with { });
    }

    private sealed class Session(int areaId, int initialCount, FishingSettings options, ExecutionSettings execution) : IRoutineSession
    {
        private const int SettleMs = 1000;
        private float? castTarget;
        private long sequence = -1, deadline, waveStart;
        private long? idleSince, missingSince, retrySince;
        private float hookAt;
        private float? aimRatio;
        private FishingAim? weakAim;
        private int casts, catches, stable, attempts, sold, saleCount;
        private int inventoryCount = initialCount, lastRemainder = -1;
        private string? lastCatch, stage, pending;
        private bool inFlight, waitingLevel, awaitingOutcome;
        public RoutineStatus Status { get; private set; } = new FishingStatus("None", "running", "检查钓点", 0, 0, null);
        public bool Finished => Status.Phase is "completed" or "faulted" or "stopped";

        public InputCommand? Advance(long now, Observation observation)
        {
            if (Finished || inFlight) return null;
            if (deadline == 0) deadline = now + execution.ConfirmationTimeoutMs;
            if (now >= deadline)
            {
                if (missingSince != null) MissingControls();
                else Fail($"等待超时 · {Status.Message}，请检查游戏画面");
                return null;
            }
            if (observation.Sequence <= sequence) return null;
            sequence = observation.Sequence;
            if (observation.Loading || observation.Blocked || observation.Fishing is not { } fish || fish.Busy)
            { ResetObservations(); return null; }
            if (fish.AreaId != areaId) { Fail("钓场已变化"); return null; }
            if (fish.Phase == "Auto") { Fail("游戏内自动钓鱼已开启"); return null; }
            if (fish.Capacity <= 0 || fish.Count < 0 || fish.Count > fish.Capacity)
            { Fail("鱼篓数量或容量异常"); return null; }

            // 动画期间关闭背景可以先于弹窗消失，不能以按钮消失确认窗口已关闭。
            var result = observation.Ui.ContainsKey("fishing.result") || observation.VisibleUi.Contains("AvatarFishingGetPopupUI");
            var level = observation.Ui.ContainsKey("fishing.level") || observation.VisibleUi.Contains("AvatarFishingLevelUpPopupUI");
            var stamina = fish.StaminaError || observation.Ui.ContainsKey("fishing.stamina");
            if (stamina && !awaitingOutcome) { Fail("请先处理当前钓鱼提示"); return null; }
            if (!stamina && observation.VisibleUi.Contains("MessagePopupUI"))
            { Fail("出现其他游戏提示，请手动确认"); return null; }
            if (stage == "selling")
            {
                if (result || level || stamina || fish.Phase != "None")
                { Fail("卖鱼期间钓场状态已变化，请检查当前窗口"); return null; }
                return AdvanceSale(now, observation, fish);
            }
            if (fish.Sale is { InventoryOpen: true } or { ShopOpen: true } or { ConfirmOpen: true })
            { Fail("背包、商店或出售窗口意外打开，请手动确认"); return null; }
            if (fish.Count < inventoryCount) { Fail("渔获已被移出鱼篓"); return null; }
            if (pending == "fishing.cast" && !stamina && !result && !level)
            {
                // 上一竿的延迟结算也可能进入 Caught，只有入水、咬钩或收线能确认新的一竿。
                if (fish.Phase is not ("WaitingForBite" or "BiteDetected" or "Fighting" or "Pause"))
                {
                    Set("confirming", "等待浮漂入水");
                    return null;
                }
                castTarget = null;
                casts++;
                awaitingOutcome = true;
            }
            if ((result || level) && fish.Count > inventoryCount)
            {
                catches += fish.Count - inventoryCount;
                inventoryCount = fish.Count;
                lastCatch = fish.CatchName;
            }
            // 渔获弹窗关闭后，钓场可能先恢复待机，升级弹窗随后才加载。
            if (result || level) awaitingOutcome = false;
            if (result && fish.LevelUp) waitingLevel = true;
            if (level) waitingLevel = false;
            var next = fish.Phase switch
            {
                _ when stamina => "stamina",
                _ when level => "level",
                _ when result => "result",
                _ when waitingLevel => "waitingLevel",
                "None" when awaitingOutcome && fish.Count > inventoryCount => "Caught",
                "None" when awaitingOutcome => "settling",
                _ => fish.Phase
            };
            if (next != stage)
            {
                stage = next;
                pending = null;
                ResetObservations();
                attempts = 0;
                aimRatio = null;
                weakAim = null;
                if (stage == "BiteDetected")
                    hookAt = FishingState.MinHookProgress + Random.Shared.NextSingle() * (0.5f - FishingState.MinHookProgress);
                if (stage == "Fighting") waveStart = now;
                deadline = now + (stage switch
                {
                    "WaitingForBite" => 60000,
                    "Fighting" => 120000,
                    "Caught" => 30000,
                    "settling" => SettleMs + execution.ConfirmationTimeoutMs,
                    _ => execution.ConfirmationTimeoutMs
                });
            }
            switch (stage)
            {
                case "stamina":
                    return SendInput(now, observation, "fishing.stamina", "鱼的耐力未耗尽，确认本竿未钓获", 100);
                case "result":
                    return SendInput(now, observation, "fishing.result", "收下渔获", 100);
                case "waitingLevel": Set("running", "等待钓鱼升级弹窗"); break;
                case "level":
                    return SendInput(now, observation, "fishing.level", "确认钓鱼等级提升", 100);
                case "settling":
                case "None":
                    if (options.AutoSell && fish.Sale == null) { Fail("未收到鱼篓出售状态，请检查探针"); return null; }
                    var sell = fish.Count != lastRemainder && options.ShouldSell(fish);
                    var done = fish.Count >= fish.Capacity || options.MaxCasts > 0 && casts >= options.MaxCasts;
                    if (fish.RequestPending)
                    {
                        ResetObservations();
                        Set("running", "等待游戏处理请求");
                        return null;
                    }
                    if (casts > 0 && (!done || stage == "settling") && !observation.Ui.ContainsKey("fishing.cast"))
                    {
                        stable = 0;
                        idleSince = null;
                        missingSince ??= now;
                        Set("running", "等待钓场控件恢复");
                        if (now - missingSince >= 2000) MissingControls();
                        return null;
                    }
                    missingSince = null;
                    if (stage == "settling")
                    {
                        // 计时结束后可能先回到待机，最后一次收线的回执和提示随后才到。
                        if (!done && (!fish.CanCast || !RoutineMachine.CanClick("fishing.cast", observation)))
                        {
                            ResetObservations();
                            Set("running", "本竿未钓获，等待抛竿控件恢复");
                            return null;
                        }
                        idleSince ??= now;
                        if (now - idleSince < SettleMs)
                        {
                            Set("running", "等待本竿结算结束");
                            return null;
                        }
                    }
                    if (sell)
                    {
                        if (fish.Count != inventoryCount) { Fail("鱼篓数量变化尚未确认，已停止卖鱼"); return null; }
                        var open = SendInput(now, observation, "fishing.sale.open", $"鱼篓 {fish.Count}/{fish.Capacity}，打开钓场商店", 100);
                        if (open != null) stage = "selling";
                        return open;
                    }
                    if (done)
                    {
                        if (++stable >= execution.StableFrames)
                        {
                            var reason = fish.Count >= fish.Capacity ? "鱼篓已满" : "达到本轮竿数上限";
                            Set("completed", $"{reason} · 已抛 {casts} 竿，收获 {catches} 条");
                        }
                        return null;
                    }
                    if (!fish.CanCast) { stable = 0; Set("running", "等待钓点可抛竿"); return null; }
                    return SendInput(now, observation, "fishing.cast", $"蓄力抛竿 · 第 {casts + 1} 竿", 2000);
                case "Casting": Set("running", "等待浮漂入水"); break;
                case "WaitingForBite": Set("running", "等待咬钩"); break;
                case "BiteDetected":
                    if (!FishingState.HookReady(fish.HookProgress, hookAt))
                    {
                        retrySince = null;
                        if (pending == "fishing.hook") Set("confirming", "等待提竿生效");
                        else if (fish.HookProgress == null && RoutineMachine.CanClick("fishing.hook", observation))
                            Fail("缺少咬钩计时条进度，请更新探针并重启游戏");
                        else Set("running", $"等待咬钩进度达到 {hookAt:P0}");
                        return null;
                    }
                    return SendInput(now, observation, "fishing.hook", "鱼已咬钩，提竿", 50);
                case "Pause": Set("running", "等待下一轮收线"); break;
                case "Fighting":
                    if (!RoutineMachine.CanClick("fishing.fight", observation))
                    { Set("running", "等待收线控件"); return null; }
                    return Fight(now, fish);
                case "Caught": Set("running", "等待渔获结算"); break;
                default: Fail($"无法识别钓鱼阶段 {fish.Phase}"); break;
            }
            return null;
        }

        private InputCommand? AdvanceSale(long now, Observation observation, FishingState fish)
        {
            // 每一步只发一次，等界面状态确认后再推进。未确认库存减少时绝不重复提交。
            if (fish.Sale is not { } sale) { Fail("鱼篓出售状态缺失"); return null; }
            if (sale.InventoryOpen) { Fail("打开了背包，请返回钓场后重新开始卖鱼"); return null; }
            if (fish.RequestPending) { ResetObservations(); Set("confirming", "等待游戏处理出售请求"); return null; }
            if (pending is not ("fishing.sale.confirm" or "fishing.sale.close") &&
                (fish.Count != inventoryCount || !options.ShouldSell(fish)))
            { Fail("卖出前鱼篓数量或可售状态已变化"); return null; }
            if (sale.ConfirmOpen && pending is not ("fishing.sale.review" or "fishing.sale.confirm"))
            { Fail("出现非本次操作的卖出确认窗口"); return null; }

            InputCommand? Next(string id, string message)
            {
                attempts = 0;
                return SendInput(now, observation, id, message, 100);
            }
            switch (pending)
            {
                case "fishing.sale.open":
                    if (sale.ShopOpen && sale.SellTab && !sale.Batch)
                        return Next("fishing.sale.batch", "点击商店「一键出售」");
                    Set("confirming", sale.ShopOpen ? "等待钓场商店切到出售页" : "等待钓场商店打开");
                    break;
                case "fishing.sale.batch":
                    if (sale.ShopOpen && sale.SellTab && sale.Batch && !sale.AllSelected && sale.Selected == 0)
                        return Next("fishing.sale.all", "点击「全选」");
                    Set("confirming", "等待商店进入一键出售");
                    break;
                case "fishing.sale.all":
                    if (sale.ReadyToSell(fish.Count))
                    {
                        saleCount = sale.Selected;
                        return Next("fishing.sale.review", $"查看卖出确认 · 已全选 {saleCount} 条鱼");
                    }
                    Set("confirming", $"等待商店全选生效 · 已选 {sale.Selected} 条鱼");
                    break;
                case "fishing.sale.review":
                    if (!sale.ReadyToSell(fish.Count) || sale.Selected != saleCount)
                    { Fail("卖出清单变化，已停止确认"); return null; }
                    if (sale.ConfirmOpen)
                    {
                        var confirm = Next("fishing.sale.confirm", $"确认卖出 {saleCount} 条鱼");
                        if (confirm != null) confirm.SellCount = saleCount;
                        return confirm;
                    }
                    break;
                case "fishing.sale.confirm":
                    if (fish.Count == inventoryCount || sale.ConfirmOpen)
                    { Set("confirming", "等待卖出结果，核对鱼篓数量"); break; }
                    if (fish.Count != inventoryCount - saleCount)
                    { Fail("卖出后鱼篓数量与清单不符，请检查鱼篓"); return null; }
                    if (sale.ShopOpen && sale.SellTab && !sale.Batch)
                        return Next("fishing.sale.close", $"已卖出 {saleCount} 条鱼，返回钓场");
                    break;
                case "fishing.sale.close":
                    if (fish.Count != inventoryCount - saleCount) { Fail("返回钓场时鱼篓数量异常"); return null; }
                    if (!sale.ShopOpen && observation.Ui.ContainsKey("fishing.cast"))
                    {
                        lastRemainder = inventoryCount = fish.Count;
                        sold += saleCount;
                        awaitingOutcome = false;
                        stage = pending = null;
                        ResetObservations();
                        deadline = now + execution.ConfirmationTimeoutMs;
                        Set("running", $"已返回钓场，本轮共卖出 {sold} 条鱼");
                    }
                    break;
                default: Fail("鱼篓操作状态异常"); break;
            }
            stable = 0;
            return null;
        }

        private float CastTarget()
        {
            // 区间中点为均值，两侧各两个标准差。超出范围重抽，避免端点聚集。
            var min = options.ChargeMinPercent / 100f;
            var max = options.ChargeMaxPercent / 100f;
            double z;
            do
            {
                z = Math.Sqrt(-2 * Math.Log(1 - Random.Shared.NextDouble())) * Math.Cos(Math.Tau * Random.Shared.NextDouble());
            } while (Math.Abs(z) > 2);
            return (float)(min + (max - min) * (0.5 + z / 4));
        }

        private InputCommand? SendInput(long now, Observation observation, string id, string message, int hold)
        {
            var hook = id == "fishing.hook";
            var waiting = pending == id;
            if (waiting) Set("confirming", hook ? "等待提竿生效" : $"等待弹窗关闭 · {message}");
            else Set("running", message);
            if (!RoutineMachine.CanClick(id, observation)) { ResetObservations(); return null; }
            // 回执仅表示 Unity 分发了输入。仍在同一阶段且控件持续可操作时才重试。
            // 提竿一旦生效，游戏立即隐藏咬钩计时条，探针随即将按钮标为不可点击。
            if (waiting)
            {
                retrySince ??= now;
                if (now - retrySince < (hook ? 200 : 800 * attempts)) return null;
            }
            if (!hook && ++stable < execution.StableFrames) return null;
            if (attempts >= 3) { Fail($"{message}尝试 3 次仍未生效，请检查游戏画面"); return null; }
            attempts++;
            inFlight = true;
            pending = id;
            if (attempts == 1) deadline = now + hold + execution.ConfirmationTimeoutMs;
            stable = 0;
            retrySince = null;
            Set("confirming", attempts == 1 ? message : $"{message} · 第 {attempts}/3 次");
            if (id == "fishing.cast")
                return new() { Kind = "key", Key = "Space", Target = id, HoldMs = hold, ReleaseAt = castTarget ??= CastTarget() };
            return new() { Kind = "click", Target = id, HoldMs = hold };
        }

        private InputCommand Fight(long now, FishingState fish)
        {
            // 由桌面端选择本次按键允许的判定区，避免等待已消失的弱点或错过即将收缩完的普通区。
            var frozen = fish.Zone == "freeze";
            if (!frozen && aimRatio == null)
            {
                aimRatio = FishingAim.DefaultMin + Random.Shared.NextSingle() * (FishingAim.DefaultMax - FishingAim.DefaultMin);
                if (options.CustomWeakAim)
                {
                    var min = options.WeakMinPercent / 100f;
                    var max = options.WeakMaxPercent / 100f;
                    weakAim = new() { Min = min, Max = max, Target = min + Random.Shared.NextSingle() * (max - min) };
                }
            }
            var remaining = fish.ShrinkSpeed > 0 ? fish.NormalWidth / fish.ShrinkSpeed : 0;
            var distance = Math.Abs(fish.WeakCenter + ((weakAim?.Target ?? aimRatio ?? 0.5f) - 0.5f) * fish.WeakWidth - fish.Needle);
            var toWeak = fish.NeedleSpeed > 0 ? distance / fish.NeedleSpeed : 0;
            var weakOnly = fish.NormalLocked ||
                fish.WeakWidth > 0 && remaining > Math.Max(0.6f, toWeak + 0.15f) && now - waveStart < 1200;
            // 一次条件按键覆盖到达目标的时刻，避免在指针经过弱点时松键重发。
            var holdMs = frozen ? 150 : 650;
            if (!frozen && weakOnly)
            {
                holdMs = (int)Math.Ceiling(Math.Clamp(toWeak + 0.15f, 0.65f, 2f) * 1000);
                if (!fish.NormalLocked) holdMs = Math.Min(holdMs, (int)(remaining * 1000) - 150);
            }
            string[] zones = frozen ? ["freeze"] : weakOnly
                ? ["weak", "freeze", "teeth", "recovery"]
                : ["weak", "normal", "freeze", "teeth", "recovery"];
            Set("running", frozen ? "解除冰冻" : weakOnly ? "瞄准弱点" : "瞄准可命中区域");
            inFlight = true;
            return new() { Kind = "key", Target = "fishing.fight", Key = "Space", PressOn = zones,
                AimRatio = frozen ? null : aimRatio, WeakAim = frozen ? null : weakAim, HoldMs = holdMs };
        }

        public void ActionCompleted(long afterSequence, bool interrupted)
        {
            sequence = Math.Max(sequence, afterSequence);
            inFlight = false;
            if (interrupted && stage == "selling") { Fail("卖鱼操作中断，请核对鱼篓后重新开始"); return; }
            if (!interrupted) { aimRatio = null; weakAim = null; }
            if (interrupted && pending != null && pending != "fishing.cast")
            {
                pending = null;
                Set("running", "输入中断，重新核对钓鱼状态");
            }
        }

        private void Set(string phase, string message) =>
            Status = new FishingStatus(stage ?? "None", phase, message, casts, catches, lastCatch, sold);
        private void MissingControls() => Fail("钓场控件未恢复，已停止。请返回港口后重新进入钓场，无法操作时请重启游戏");
        public void ResetObservations() { stable = 0; idleSince = missingSince = retrySince = null; }
        public void Fail(string message) => Set("faulted", message);
        public void Stop() => Set("stopped", $"已停止 · 已抛 {casts} 竿，收获 {catches} 条");
    }
}
