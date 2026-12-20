using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal static class FishingTests
{
    public static void Run(Action<string, Action> check)
    {
        check("钓鱼仅订阅本任务并检查钓点、容量、挂机和遮挡", () =>
        {
            var s = new Scene();
            var task = new FishingRoutine();
            Assert(task.Watch.Topics.SequenceEqual(["fishing"]) && task.Watch.Targets.All(id => id.StartsWith("fishing.")) &&
                task.CheckStart(s.State) == null && task.CheckStart(new()) != null, "启动校验或订阅错误");
            s.Fish.Phase = "Auto";
            Assert(task.CheckStart(s.State) != null, "允许接管内置挂机");
            s.Fish.Phase = "None"; s.Fish.CanCast = false;
            Assert(task.CheckStart(s.State) != null, "允许未面向水域时抛竿");
            s.Fish.CanCast = true; s.State.Blocked = true;
            Assert(task.CheckStart(s.State) != null, "遮挡时允许启动");
            s.State.Blocked = false; s.Fish.RequestPending = true;
            Assert(task.CheckStart(s.State) != null, "游戏请求未结束时允许启动");
            s.Fish.RequestPending = false; s.Fish.Count = s.Fish.Capacity;
            Assert(task.CheckStart(s.State) == null && new FishingRoutine(new() { AutoSell = false }).CheckStart(s.State) != null,
                "满篓时未按自动卖鱼配置判断");
            s.Fish.Sale!.Locked = s.Fish.Count;
            Assert(task.CheckStart(s.State) != null, "满篓且全锁定时允许启动");
        });
        check("钓鱼按新观测确认抛竿，咬钩前即使按钮可点也不提竿", () =>
        {
            var s = new Scene(stable: 2);
            s.Wait();
            Assert(s.Session.Advance(50, s.State) == null, "同一帧重复计数");
            s.Session.ResetObservations();
            s.Wait();
            var cast = s.Expect("cast");
            Assert(cast is { Kind: "key", Key: "Space", ReleaseAt: > 0f and < 1f, HoldMs: 2000 } && cast.ValidFishingKey(), "未发出蓄力指令");
            s.Wait(); s.Show("Casting", "cast"); s.Wait();
            Assert(s.Status.Casts == 0, "抛竿回执直接计数");
            s.Show("WaitingForBite", "hook"); s.Wait(); s.Wait();
            Assert(s.Status.Casts == 1, "等待咬钩阶段未确认入水");
            s.Show("BiteDetected", "hook"); s.Expect("hook"); s.Wait();
            s.Show("Fighting", "fight"); s.Expect("fight");
        });
        check("整条蓄力在 70% 至 90% 内呈截断正态分布，中点附近更密集", () =>
        {
            var s = new Scene();
            var targets = new List<float>();
            for (var i = 0; i < 1024; i++)
            {
                var cast = s.Expect("cast");
                Assert(cast is { ReleaseAt: >= 0.7f and <= 0.9f }, "目标越界");
                targets.Add(cast.ReleaseAt!.Value);
                s.Show("WaitingForBite", "hook"); s.Wait();
                s.Show("None", "cast"); s.Wait(20);
            }
            Assert(targets.Average() is > 0.79f and < 0.81f && targets.Count(t => t is > 0.75f and < 0.85f) is > 610 and < 850 &&
                targets.Min() < 0.73f && targets.Max() > 0.87f, "蓄力目标分布偏离中心或缺少两侧样本");
        });
        check("整条蓄力与暴击区可独立设置，运行中更改设置不影响当前任务", () =>
        {
            var settings = new FishingSettings { ChargeMinPercent = 80, ChargeMaxPercent = 93, WeakMinPercent = 2, WeakMaxPercent = 15 };
            var s = new Scene(options: settings);
            settings.ChargeMinPercent = 1;
            settings.ChargeMaxPercent = 5;
            Assert(s.Expect("cast") is { ReleaseAt: >= 0.8f and <= 0.93f }, "未按本轮配置取值");
        });
        check("结算弹窗打断抛竿后复用同一目标，弹窗点击不携带松手条件", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Show("None", "cast"); s.Wait(20);
            var goal = s.Expect("cast", interrupted: true).ReleaseAt;
            s.Show("None", "stamina");
            Assert(s.Expect("stamina").ReleaseAt == null, "点击弹窗使用了蓄力条件");
            s.Show("None", "cast"); s.Wait(20);
            Assert(s.Expect("cast").ReleaseAt == goal && s.Status.Casts == 1, "目标被重新抽取或重复计数");
        });
        check("空格抛竿目标和实际松手位置可往返，缺少按键能力时拒绝启动", () =>
        {
            var s = new Scene();
            var command = s.Expect("cast");
            var packet = WireJson.Decode(WireJson.Encode(new() { State = s.State, Command = command,
                Input = new() { Kind = "fishing-release", Charge = 0.81f } }));
            Assert(packet.State!.Fishing!.SupportsCastKey && packet.Command!.ValidFishingKey() &&
                packet.Command.ReleaseAt == command.ReleaseAt && packet.Input?.Charge == 0.81f, "抛竿按键消息传输丢失");
            s.Fish.SupportsCastKey = false;
            Assert(new FishingRoutine().CheckStart(s.State)?.Contains("更新探针") == true, "探针不支持键盘抛竿时仍允许启动");
        });
        check("每次咬钩在已过 25% 至 50% 之间随机提竿，同一次重试保留目标", () =>
        {
            Assert(!FishingState.HookReady(null) && !FishingState.HookReady(0.2499f) && FishingState.HookReady(0.25f) &&
                !FishingState.HookReady(1f) && !FishingState.HookReady(float.NaN), "有效提竿窗口判断错误");
            var points = new HashSet<int>();
            var s = new Scene();
            for (var cast = 0; cast < 16; cast++)
            {
                s.Expect("cast"); s.Show("BiteDetected", "hook");
                s.Fish.HookProgress = 0.2499f; s.Wait(10);
                var percent = 25;
                for (; percent <= 50; percent++)
                {
                    s.Fish.HookProgress = percent / 100f;
                    var command = s.Next();
                    if (command == null) continue;
                    Assert(command is { Kind: "click", Key: null, Target: "fishing.hook", HoldMs: 50 }, "提竿指令错误");
                    s.Session.ActionCompleted(s.State.Sequence, true);
                    break;
                }
                Assert(percent <= 50, "半程仍未提竿");
                points.Add(percent);
                s.Session.ResetObservations();
                s.Fish.HookProgress = (percent - 1) / 100f; s.Wait();
                s.Fish.HookProgress = percent / 100f; s.Expect("hook");
                s.Show("None", "cast"); s.Wait(20);
            }
            Assert(points.Count > 1, "每竿提竿时机固定");
        });
        check("咬钩进度缺失、计时结束或计时条隐藏时不提竿", () =>
        {
            var s = new Scene();
            s.Expect("cast"); s.Show("BiteDetected", "hook");
            s.Fish.HookProgress = 1f; s.Wait();
            s.State.Ui["fishing.hook"].Clickable = false; s.Fish.HookProgress = null; s.Wait();
            s.Fish.HookProgress = 0.62f; s.Wait();
            s.State.Ui["fishing.hook"].Clickable = true; s.Expect("hook");
            var packet = WireJson.Decode(WireJson.Encode(new() { State = s.State }));
            Assert(packet.State?.Fishing?.HookProgress == 0.62f, "咬钩进度往返丢失");
            s.Fish.HookProgress = null; s.Wait(8);
            s.Show("Fighting", "fight"); s.Expect("fight");
        });
        check("收线等待覆盖约 700 毫秒的弱点和远端弱点，按键仍有上限", () =>
        {
            var s = new Scene();
            s.EnterFight();
            s.Fish.Needle = -226; s.Fish.NeedleSpeed = 280;
            s.Fish.NormalWidth = 261; s.Fish.ShrinkSpeed = 130; s.Fish.WeakWidth = 49;
            foreach (var center in new[] { -40, -32, -27, 206 })
            {
                s.Fish.WeakCenter = center;
                var cmd = s.Expect("fight");
                var eta = (center + (cmd.AimRatio!.Value - 0.5f) * 49 + 226) / 280;
                Assert(cmd.HoldMs >= (eta + 0.14f) * 1000 && cmd.HoldMs <= 2000 &&
                    !cmd.PressOn!.Contains("normal"), "收线等待在指针到达弱点前结束");
            }
            s.Fish.NormalLocked = true; s.Fish.NeedleSpeed = 50;
            Assert(s.Expect("fight").HoldMs == 2000, "慢速指针超出输入时限");
            s.Fish.Zone = "freeze";
            Assert(s.Expect("fight").HoldMs == 150, "解冻等待被延长");
        });
        check("钓鱼空格键按允许区域触发，冰冻与普通区锁定受独立约束", () =>
        {
            var s = new Scene();
            s.EnterFight();
            var first = s.Expect("fight", interrupted: true);
            Assert(first is { Kind: "key", Key: "Space", PressOn: not null } && first.PressOn.Contains("weak") &&
                !first.PressOn.Contains("normal") && !first.PressOn.Contains("trap") && !first.PressOn.Contains("shell"), "弱点策略错误");
            Assert(first.AimRatio is >= 0.35f and <= 0.75f && s.Expect("fight").AimRatio == first.AimRatio,
                "未命中重试时改变了目标或目标越界");
            s.Fish.Zone = "freeze";
            var freeze = s.Expect("fight");
            Assert(freeze.PressOn!.SequenceEqual(["freeze"]) && freeze.AimRatio == null, "未独立解冻");
            s.Fish.Zone = "outside"; s.Fish.WeakCenter = 310; s.Fish.NeedleSpeed = 80;
            Assert(s.Expect("fight").PressOn!.Contains("normal"), "无法及时抵达弱点时未接受普通区");
            s.Fish.WeakCenter = 0; s.Fish.NormalWidth = 10;
            Assert(s.Expect("fight").PressOn!.Contains("normal"), "收缩末期未接受普通区");
            s.Fish.NormalLocked = true;
            Assert(!s.Expect("fight").PressOn!.Contains("normal"), "普通区锁定时仍然尝试命中");
            s.Show("Pause", "fight"); s.Wait();
            s.Show("Fighting", "fight"); s.State.Blocked = true; s.Wait();
            var packet = WireJson.Decode(WireJson.Encode(new() { State = s.State, Command = first,
                Input = new() { Kind = "fishing-press", ZoneRatio = 0.61f } }));
            Assert(packet.State?.Fishing is { NormalLocked: true, Phase: "Fighting" } &&
                packet.Command?.AimRatio == first.AimRatio && packet.Input?.ZoneRatio == 0.61f &&
                packet.Command!.PressOn!.SequenceEqual(first.PressOn!), "条件输入或钓鱼观测往返丢失");
        });
        check("收线只在判定区内 35% 至 75% 触发，支持反向、低帧率和随机落点", () =>
        {
            Assert(!FishingAim.Reached(0.34f, 0.35f, 0.6f) && !FishingAim.Reached(0.76f, 0.75f, -0.6f) &&
                !FishingAim.Reached(0.8f, 0.55f, 0.5f) && !FishingAim.Reached(float.NaN, 0.5f, 0.1f),
                "区域外或跳过整个区间仍按下");
            Assert(!FishingAim.Reached(0.42f, 0.53f, 0.04f) && FishingAim.Reached(0.54f, 0.53f, 0.04f) &&
                !FishingAim.Reached(0.68f, 0.53f, -0.04f) && FishingAim.Reached(0.51f, 0.53f, -0.04f) &&
                FishingAim.Reached(0.35f, 0.35f, 0.1f) && FishingAim.Reached(0.75f, 0.75f, -0.1f) &&
                FishingAim.Reached(0.66f, 0.73f, 0.13f), "目标跨越或边界判断错误");
            var s = new Scene();
            s.EnterFight();
            var aims = Enumerable.Range(0, 32).Select(_ => s.Expect("fight").AimRatio).ToArray();
            Assert(aims.All(a => a is >= 0.35f and <= 0.75f) && aims.Distinct().Count() > 1, "瞄准比例固定或越界");
        });
        check("自定义暴击范围只作用于弱点，按实际目标计算等待、保留重试落点并隔离解冻", () =>
        {
            var settings = new FishingSettings { WeakMinPercent = 80, WeakMaxPercent = 93 };
            var s = new Scene(options: settings);
            settings.WeakMinPercent = 2;
            settings.WeakMaxPercent = 10;
            s.EnterFight();
            s.Fish.Needle = -200; s.Fish.NeedleSpeed = 240;
            s.Fish.WeakWidth = 120; s.Fish.NormalLocked = true;
            var first = s.Expect("fight", interrupted: true);
            var retry = s.Expect("fight");
            Assert(first.WeakAim != null && retry.WeakAim?.Target == first.WeakAim.Target && retry.AimRatio == first.AimRatio,
                "收杆超时重试更换了落点");
            var points = new HashSet<float>();
            for (var i = 0; i < 32; i++)
            {
                var command = s.Expect("fight");
                var weak = command.WeakAim ?? throw new Exception("收杆未携带自定义暴击区");
                Assert(weak is { Min: 0.8f, Max: 0.93f } && weak.IsValid() && command.AimRatio is >= 0.35f and <= 0.75f,
                    "自定义暴击区越界或影响其他区域");
                var eta = (200 + (weak.Target - 0.5f) * 120) / 240;
                Assert(Math.Abs(command.HoldMs - (eta + 0.15f) * 1000) <= 1, "等待时间未按暴击目标计算");
                points.Add(weak.Target);
            }
            Assert(points.Count > 1, "暴击位置未随机变化");
            s.Fish.Zone = "freeze";
            Assert(s.Expect("fight") is { AimRatio: null, WeakAim: null }, "解冻携带了位置条件");
        });
        check("暴击区按自定义边界双向判断，跳过不补按，普通区与技能保持默认范围", () =>
        {
            var command = new InputCommand { AimRatio = 0.55f, WeakAim = new() { Min = 0.1f, Max = 0.3f, Target = 0.26f } };
            Assert(command.AimReached("weak", 0.27f, 0.02f) && command.AimReached("weak", 0.12f, -0.02f) &&
                command.AimReached("weak", 0.25f, 0.06f) && !command.AimReached("weak", 0.25f, 0.02f) &&
                !command.AimReached("weak", 0.31f, 0.25f) && !command.AimReached("weak", 0.09f, -0.25f) &&
                !command.AimReached("weak", 0.6f, 0.06f), "暴击区外仍触发或未按自定义边界判断");
            foreach (var zone in new[] { "normal", "teeth", "recovery" })
                Assert(!command.AimReached(zone, 0.28f, 0.06f) && command.AimReached(zone, 0.6f, 0.06f), "其他区域误用了暴击范围");
            foreach (var bad in new FishingAim[] {
                new() { Min = -0.1f, Max = 0.3f, Target = 0.2f }, new() { Min = 0, Max = 1.01f, Target = 0.4f },
                new() { Min = 0.1f, Max = 0.1f, Target = 0.1f }, new() { Min = 0.1f, Max = 0.2f, Target = 0.3f },
                new() { Min = 0.1f, Max = 0.2f, Target = float.NaN } })
                Assert(!bad.IsValid(), "探针允许无效暴击范围或落点");
        });
        check("探针未提供自定义暴击范围时默认配置可用，自定义配置明确提示更新", () =>
        {
            var s = new Scene();
            s.Fish.SupportsWeakAim = false;
            Assert(new FishingRoutine().CheckStart(s.State) == null &&
                new FishingRoutine(new() { WeakMinPercent = 20 }).CheckStart(s.State)?.Contains("更新探针") == true,
                "旧探针能力检查错误");
            s.EnterFight();
            Assert(s.Expect("fight").WeakAim == null, "默认配置下发了自定义范围");
        });
        check("渔获背景已接收点击但弹窗未关闭，重试前重新等待可操作且不重复计数", () =>
        {
            var s = new Scene(limit: 1);
            s.EnterFight(); s.Expect("fight"); s.Fish.Count++; s.Fish.CatchName = "鲤鱼 x1";
            s.Show("Caught", "result"); s.State.VisibleUi = ["AvatarFishingGetPopupUI"];
            s.State.Ui["fishing.result"].Clickable = false; s.Wait(25);
            s.State.Ui["fishing.result"].Clickable = true; s.Expect("result"); s.Wait(14);
            s.State.Blocked = true; s.Wait(10); s.State.Blocked = false;
            s.Wait(16); s.Expect("result");
            s.Show("None", "cast"); s.Wait(20);
            Assert(!s.Session.Finished, "关闭背景消失但结算窗口还在时提前完成");
            s.State.VisibleUi = []; s.Wait();
            Assert(s.Status is { Phase: "completed", Casts: 1, Catches: 1, LastCatch: "鲤鱼 x1" },
                "重试后重复计数或没有完成");
        });
        check("升级弹窗和耐力提示点击后仍可用时重试，按钮禁用期间不重试", () =>
        {
            foreach (var id in new[] { "level", "stamina" })
            {
                var s = new Scene(limit: 1);
                s.EnterFight(); s.Expect("fight");
                if (id == "level")
                {
                    s.Fish.Count++; s.Fish.LevelUp = true;
                    s.Show("Caught", "result"); s.Expect("result"); s.Fish.LevelUp = false;
                }
                s.Show("None", id); s.Expect(id);
                s.State.Ui["fishing." + id].Clickable = false; s.Wait(32);
                s.State.Ui["fishing." + id].Clickable = true; s.Wait(16); s.Expect(id);
                s.Show("None", "cast"); s.Wait(id == "level" ? 1 : 21);
                Assert(s.Status.Phase == "completed" && s.Status.Catches == (id == "level" ? 1 : 0),
                    $"{id} 重试后结算异常");
            }
        });
        check("相同弹窗最多尝试三次，重复观测不触发重试", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Fish.Count++;
            s.Show("Caught", "result"); s.Expect("result"); s.Wait(16);
            Assert(s.Session.Advance(s.State.Sequence * 50 + 50, s.State) == null, "重复观测触发点击");
            s.Expect("result"); s.Wait(32); s.Expect("result"); s.Wait(49);
            Assert(s.Status.Phase == "faulted" && s.Status.Message.Contains("3 次") && s.Status.Catches == 1,
                "重试次数未受限或重复统计渔获");
        });
        check("耐力窗口仍在但确认按钮已隐藏，等窗口关闭后再检查钓点", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight");
            s.Fish.StaminaError = true; s.State.VisibleUi = ["MessagePopupUI"];
            s.Show("None", "stamina"); s.Expect("stamina");
            s.Show("None", "cast"); s.Wait(25);
            s.Fish.StaminaError = false; s.State.VisibleUi = []; s.Wait(20); s.Expect("cast");
            Assert(s.Status is { Casts: 1, Catches: 0 }, "错误窗口退场时提前抛竿或误停");
        });
        check("暂停期间手动关闭渔获，升级窗口仍可确认本竿库存", () =>
        {
            var s = new Scene(limit: 1);
            s.EnterFight(); s.Expect("fight"); s.Session.ResetObservations();
            s.Fish.Count++; s.Show("None", "level"); s.Expect("level");
            s.Show("None", "cast"); s.Wait();
            Assert(s.Status is { Phase: "completed", Catches: 1 }, "升级后等待已关闭的渔获窗口");
        });
        check("提竿仅在计时条仍可操作时重试，等待服务器期间不重复提竿", () =>
        {
            var s = new Scene();
            s.Expect("cast"); s.Show("BiteDetected", "hook"); s.Expect("hook");
            s.Wait(4); s.Expect("hook");
            s.State.Ui["fishing.hook"].Clickable = false; s.Wait(40);
            s.Show("Fighting", "fight"); s.Expect("fight");
            Assert(s.Status.Casts == 1, "提竿重试重复计竿");
        });
        check("库存已增加而渔获窗口仍在加载，暂时待机也不抢抛或提前结束", () =>
        {
            var s = new Scene(limit: 1);
            s.EnterFight(); s.Expect("fight"); s.Fish.Count++;
            s.Show("None", "cast"); s.Wait(35);
            Assert(!s.Session.Finished && s.Status.Catches == 0, "未等待渔获窗口");
            s.Show("Caught", "result"); s.Expect("result"); s.Fish.LevelUp = true; s.Wait();
            s.Fish.LevelUp = false; s.Show("None", "cast"); s.Wait(10);
            Assert(!s.Session.Finished, "未接收点击后的升级标志");
            s.Show("None", "level"); s.Expect("level"); s.Show("None", "cast"); s.Wait();
            Assert(s.Status is { Phase: "completed", Catches: 1 }, "结算状态未正确推进");
        });
        check("最后一竿先处理渔获和升级，按库存增量计数", () =>
        {
            var s = new Scene(limit: 1);
            s.EnterFight(); s.Expect("fight");
            s.Show("Caught"); s.Wait();
            s.Fish.Count++; s.Fish.CatchName = "鲤鱼 x1"; s.Fish.LevelUp = true;
            s.Show("Caught", "result"); s.Expect("result"); s.Wait();
            s.Fish.LevelUp = false; s.Show("None", "cast"); s.Wait(); s.Wait();
            Assert(!s.Session.Finished, "升级弹窗尚未加载便按竿数上限结束");
            s.Show("None", "level", "cast"); s.Expect("level"); s.Wait();
            s.Show("None", "cast"); s.Wait();
            Assert(s.Status is { Phase: "completed", Casts: 1, Catches: 1, LastCatch: "鲤鱼 x1" }, "提前停止或重复计数");
        });
        check("抛竿在游戏读键时达到目标才松开，错过峰值时回落即松手", () =>
        {
            Assert(!FishingState.ReleaseCharge(0.68f, 0.65f, 0.70f) &&
                FishingState.ReleaseCharge(0.70f, 0.68f, 0.70f) &&
                FishingState.ReleaseCharge(0.73f, null, 0.70f) &&
                FishingState.ReleaseCharge(0.98f, 0.99f, 1f), "松手时机或峰值回落处理错误");
        });
        check("抛竿与收线共用空格，仅接受各自的条件，提竿和弹窗保留点击", () =>
        {
            var s = new Scene();
            var cast = s.Expect("cast");
            s.Show("BiteDetected", "hook");
            var hook = s.Expect("hook");
            s.Show("Fighting", "fight");
            var fight = s.Expect("fight");
            Assert(cast.ValidFishingKey() && fight.ValidFishingKey() && hook.Kind == "click" && !hook.ValidFishingKey(),
                "三个阶段输入方式错误");
            cast.Kind = "click";
            Assert(!cast.ValidFishingKey(), "抛竿仍允许鼠标长按");
            cast.Kind = "key";
            foreach (float? invalid in new float?[] { null, -0.1f, 1.01f, float.NaN })
            {
                cast.ReleaseAt = invalid;
                Assert(!cast.ValidFishingKey(), "允许无效松开条件");
            }
            cast.ReleaseAt = 0.8f; cast.PressOn = ["weak"];
            fight.ReleaseAt = 0.8f;
            Assert(!cast.ValidFishingKey() && !fight.ValidFishingKey(), "抛竿与收线条件可混用");
            fight.ReleaseAt = null; fight.Key = "Enter";
            Assert(!fight.ValidFishingKey(), "允许错误的收线按键");
            s.Fish.Count++; s.Show("Caught", "result");
            Assert(s.Expect("result") is { Kind: "click", Key: null, ReleaseAt: null }, "结算误用空格");
        });
        check("卖鱼误入背包时停止，商店购买页不触发批量出售，部分勾选不能确认", () =>
        {
            var s = new Scene(count: 27); s.Expect("sale.open");
            s.Fish.Sale!.InventoryOpen = true; s.Show("None", "sale.batch"); s.Wait();
            Assert(s.Status.Phase == "faulted" && s.Status.Message.Contains("背包"), "背包被当作出售界面");
            s = new Scene(count: 27); s.Expect("sale.open");
            s.Fish.Sale!.ShopOpen = true; s.Show("None", "sale.batch"); s.Wait(210);
            Assert(s.Status.Phase == "faulted", "购买页未停止");
            var sale = new FishingSaleState { ShopOpen = true, SellTab = true, Batch = true, AllSelected = false, Selected = 25 };
            Assert(!sale.ReadyToSell(27), "部分勾选也可以确认");
            sale.AllSelected = true; sale.Locked = 3;
            Assert(!sale.ReadyToSell(27), "勾选数超过未锁定数量仍可确认");
        });
        check("按游戏一键出售的全选结果确认，保留商店不收购的鱼", () =>
        {
            var s = new Scene(count: 27); s.Expect("sale.open");
            s.ToReview(24); s.ConfirmSale(24); s.ReturnFromSale(3, locked: 0);
            Assert(s.Status.Sold == 24, "把不收购的鱼计入出售数量");
            s.Expect("cast");
        });
        check("90% 按实际占用触发，启动时满篓可先卖，锁定鱼不参与，卖出后继续钓鱼", () =>
        {
            var below = new Scene(count: 26, capacity: 29);
            below.Expect("cast");
            var s = new Scene(count: 27, capacity: 30);
            s.Fish.Sale!.Locked = 2;
            s.Expect("sale.open"); s.Wait(5);
            s.ToReview(25);
            s.ConfirmSale(25);
            s.ReturnFromSale(2);
            Assert(s.Status is { Sold: 25, Casts: 0, Catches: 0 }, "卖出原有鱼错误计入本轮");
            s.EnterFight(); s.Expect("fight"); s.Fish.Count++;
            s.Show("Caught", "result"); s.Expect("result");
            s.Show("None", "cast"); s.Expect("cast");
            Assert(s.Status is { Sold: 25, Casts: 1, Catches: 1 }, "卖鱼后渔获计数错误");
            var full = new Scene(count: 30);
            full.Expect("sale.open");
        });
        check("末竿先关闭渔获和升级，按自定义阈值卖鱼再停止，保持累计竿数和渔获", () =>
        {
            var s = new Scene(options: new() { MaxCasts = 1, SellAtPercent = 50 }, capacity: 10);
            s.EnterFight(); s.Expect("fight"); s.Fish.Count++; s.Fish.LevelUp = true;
            s.Show("Caught", "result"); s.Expect("result");
            s.Show("None", "cast", "sale.open"); s.Wait(5);
            s.Show("None", "level"); s.Expect("level");
            s.Show("None", "cast", "sale.open"); s.Fish.RequestPending = true; s.Wait(3);
            s.Fish.RequestPending = false; s.Expect("sale.open");
            s.ToReview(5); s.ConfirmSale(5); s.ReturnFromSale(0); s.Wait();
            Assert(s.Status is { Phase: "completed", Sold: 5, Casts: 1, Catches: 1 }, "末竿出售或结束时机错误");
        });
        check("连续三轮卖鱼保留锁定库存，分别累计竿数、渔获与卖出数", () =>
        {
            var s = new Scene(count: 8, capacity: 10);
            s.Fish.Sale!.Locked = 8;
            for (var round = 1; round <= 3; round++)
            {
                s.EnterFight(); s.Expect("fight"); s.Fish.Count++;
                s.Show("Caught", "result"); s.Expect("result");
                s.Show("None", "cast", "sale.open"); s.Expect("sale.open");
                s.ToReview(1); s.ConfirmSale(1); s.ReturnFromSale(8);
                Assert(s.Status.Casts == round && s.Status.Catches == round && s.Status.Sold == round, "跨轮计数错误");
            }
            s.Expect("cast");
        });
        check("鱼篓达到阈值时全部锁定不空卖，关闭自动卖鱼可保留库存，缺少出售状态禁止启动", () =>
        {
            var locked = new Scene(count: 27);
            locked.Fish.Sale!.Locked = 27;
            locked.Expect("cast");
            var off = new Scene(count: 27, options: new() { AutoSell = false });
            off.Expect("cast");
            off.Fish.Sale = null;
            Assert(new FishingRoutine().CheckStart(off.State)?.Contains("更新探针") == true &&
                new FishingRoutine(new() { AutoSell = false }).CheckStart(off.State) == null, "卖鱼能力校验错误");
        });
        check("卖出确认只提交一次，清单变化、提前弹窗、超时或异常减库存时停止", () =>
        {
            var s = new Scene(count: 27); s.Expect("sale.open");
            s.Fish.Sale!.ConfirmOpen = true; s.Show("None", "sale.confirm"); s.Wait();
            Assert(s.Status.Phase == "faulted", "意外确认框未停止");
            s = new Scene(count: 27); s.Expect("sale.open"); s.ToReview(27);
            s.Fish.Sale!.Selected = 26; s.Fish.Sale.ConfirmOpen = true; s.Show("None", "sale.confirm"); s.Wait();
            Assert(s.Status.Phase == "faulted", "清单变化后仍然确认");
            s = new Scene(count: 27); s.Expect("sale.open"); s.ToReview(27); s.ConfirmSale(27);
            s.Wait(210);
            Assert(s.Status.Phase == "faulted", "确认后没有库存响应仍重试");
            s = new Scene(count: 27); s.Expect("sale.open"); s.ToReview(27); s.ConfirmSale(27);
            s.Fish.Sale!.ConfirmOpen = false; s.Fish.Count = 12; s.Wait();
            Assert(s.Status.Phase == "faulted", "卖出后数量不符仍继续");
        });
        check("钓鱼脱钩后继续，达到上限或关闭卖鱼且装满时停止", () =>
        {
            var s = new Scene(limit: 2);
            s.EnterFight(); s.Expect("fight"); s.Show("None", "cast"); s.Wait(20); s.EnterFight(); s.Expect("fight");
            s.Show("None", "cast"); s.Wait(20);
            Assert(!s.Session.Finished, "上一竿还在结算就停止");
            s.Wait();
            Assert(s.Status is { Phase: "completed", Casts: 2, Catches: 0 }, "脱钩没有占用竿数");
            s = new Scene(options: new() { AutoSell = false });
            s.EnterFight(); s.Fish.Capacity = ++s.Fish.Count;
            s.Show("Caught", "result"); s.Expect("result");
            s.Show("None", "cast"); s.Wait();
            Assert(s.Status.Phase == "completed" && s.Status.Message.Contains("鱼篓已满"), "未按容量结束");
        });
        check("收线计时结束后等待末次耐力更新和连续待机，遮挡会重置等待", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Show("Pause"); s.Wait(3);
            s.Show("None", "cast"); s.Wait(2);
            s.Fish.RequestPending = true; s.Wait(30);
            s.Fish.RequestPending = false; s.Wait(18);
            s.State.Blocked = true; s.Wait(); s.State.Blocked = false; s.Wait(20);
            s.Expect("cast");
            Assert(s.Status is { Casts: 1, Catches: 0 }, "抛竿未入水就计数");
        });
        check("耐力未耗尽时只确认本竿提示，等待按钮恢复并保留真实竿数", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Show("Pause"); s.Wait(3);
            s.Show("None", "cast"); s.Wait(2);
            s.State.Blocked = true; s.Show("Caught"); s.Wait(10);
            s.State.Blocked = false; s.Fish.CanCast = false; s.State.VisibleUi = ["MessagePopupUI"];
            s.Show("None", "stamina"); s.Expect("stamina"); s.Wait(3);
            s.State.VisibleUi = []; s.Show("None"); s.Wait(24);
            s.Fish.CanCast = true; s.Show("None", "cast"); s.Wait(20);
            s.EnterFight(); s.Expect("fight");
            Assert(s.Status is { Casts: 2, Catches: 0, LastCatch: null }, "失败计入了渔获或无法重新抛竿");
        });
        check("抛竿被上一竿结算打断时不多计，控件消失时停止并提示恢复方式", () =>
        {
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Show("None", "cast"); s.Wait(20);
            s.Expect("cast", interrupted: true);
            s.Show("Casting"); s.Wait(); s.Show("Caught"); s.Wait();
            s.Show("None", "stamina"); s.Expect("stamina");
            s.Show("None"); s.Fish.CanCast = false; s.Wait(41);
            Assert(s.Status is { Phase: "faulted", Casts: 1, Catches: 0 } && s.Status.Message.Contains("重新进入钓场"),
                "控件缺失后重复抛竿、计数错误或没有具体恢复提示");
        });
        check("最后一竿等待迟到的耐力提示，关闭后无需再次满足抛竿条件", () =>
        {
            var s = new Scene(limit: 1);
            s.EnterFight(); s.Expect("fight"); s.Show("None", "cast"); s.Wait(6);
            s.Show("None", "stamina"); s.Expect("stamina", interrupted: true);
            s.State.Blocked = true; s.Wait(); s.State.Blocked = false;
            s.Expect("stamina"); s.Wait();
            s.Fish.CanCast = false; s.Show("None", "cast"); s.State.Ui["fishing.cast"].Clickable = false;
            s.Wait(21);
            Assert(s.Status is { Phase: "completed", Casts: 1, Catches: 0 }, "末竿失败后未正常结束");
        });
        check("耐力提示必须匹配游戏错误窗口和完整错误号，其他提示保留", () =>
        {
            const string name = "ErrorMessagePopupUI(Clone)";
            const string text = "鱼的耐力未耗尽, error:150402";
            Assert(FishingState.IsStaminaError(name, text) && !FishingState.IsStaminaError("MessagePopupUI(Clone)", text) &&
                !FishingState.IsStaminaError(name, text + "1") && !FishingState.IsStaminaError(name, "error:150401") &&
                !FishingState.IsStaminaError(name, null), "误识别非钓鱼错误");
            var s = new Scene();
            s.EnterFight(); s.Expect("fight"); s.Show("None", "cast"); s.State.VisibleUi = ["MessagePopupUI"];
            s.Wait();
            Assert(s.Status.Phase == "faulted", "其他弹窗未交还控制");
        });
        check("钓鱼过期帧、输入中断与不明结算不会导致重复抛竿", () =>
        {
            var s = new Scene();
            var cast = s.Next();
            Assert(cast?.Target == "fishing.cast", "抛竿未发出");
            s.Session.ActionCompleted(10, true);
            s.Wait(); s.State.Sequence = 10; s.Wait();
            Assert(s.Session.Advance(13000, s.State) == null && s.Status.Phase == "faulted", "未确认入水时重复点击或未超时");
            var next = new Scene();
            next.EnterFight();
            next.Fish.AreaId++; next.Wait();
            Assert(next.Status.Phase == "faulted", "切换钓场没有停止");
        });
    }

    private sealed class Scene
    {
        public readonly Observation State = new()
        {
            Fishing = new() { Phase = "None", AreaId = 1, Count = 4, Capacity = 30, Sale = new(), CanCast = true, SupportsWeakAim = true,
                NormalWidth = 240, WeakWidth = 60, ShrinkSpeed = 100, Zone = "outside" }
        };
        public FishingState Fish => State.Fishing!;
        public IRoutineSession Session { get; }
        public FishingStatus Status => (FishingStatus)Session.Status;

        public Scene(int limit = 0, int stable = 1, FishingSettings? options = null,
            int count = 4, int capacity = 30)
        {
            Fish.Count = count;
            Fish.Capacity = capacity;
            Fish.SupportsCastKey = true;
            Show("None", "cast", "sale.open");
            Session = new FishingRoutine(options ?? new() { MaxCasts = limit }).CreateSession(State, new() { StableFrames = stable });
        }
        public void Show(string phase, params string[] buttons)
        {
            Fish.Phase = phase;
            Fish.HookProgress = phase == "BiteDetected" ? 0.5f : null;
            State.Ui.Clear();
            foreach (var button in buttons) State.Ui["fishing." + button] = new() { Clickable = true };
        }
        public InputCommand? Next() => Session.Advance(++State.Sequence * 50, State);
        public void Wait(int frames = 1)
        {
            for (var i = 0; i < frames; i++) Assert(Next() == null, "意外输入 " + Status);
        }
        public InputCommand Expect(string name, bool interrupted = false)
        {
            var input = Next();
            Assert(input?.Target == "fishing." + name, $"预期 {name}，实际 {input?.Target}，状态 {Status}");
            Session.ActionCompleted(State.Sequence, interrupted);
            return input!;
        }
        public void EnterFight()
        {
            Expect("cast");
            Show("WaitingForBite", "hook"); Wait();
            Show("BiteDetected", "hook"); Expect("hook");
            Show("Fighting", "fight");
        }
        public void ToReview(int count)
        {
            var sale = Fish.Sale!;
            sale.ShopOpen = true;
            Show("None", "sale.batch"); Wait();
            sale.SellTab = true; Expect("sale.batch");
            sale.Batch = true; Show("None", "sale.all", "sale.review"); Expect("sale.all");
            Wait(3);
            sale.Selected = count; Wait();
            sale.AllSelected = true; Expect("sale.review"); Wait(3);
        }
        public void ConfirmSale(int count)
        {
            Fish.Sale!.ConfirmOpen = true;
            Show("None", "sale.confirm");
            var command = Expect("sale.confirm");
            var packet = WireJson.Decode(WireJson.Encode(new() { State = State, Command = command }));
            Assert(packet.Command?.SellCount == count && packet.State?.Fishing?.Sale?.Selected == count, "确认数量或选中数量传输错误");
            Wait(25);
        }
        public void ReturnFromSale(int remainder, int? locked = null)
        {
            Fish.RequestPending = true;
            Fish.Sale = new() { ShopOpen = true, SellTab = true, Locked = locked ?? remainder };
            Fish.Count = remainder;
            Show("None", "sale.close"); Wait(2);
            Fish.RequestPending = false; Expect("sale.close"); Wait(3);
            Fish.Sale = new() { Locked = locked ?? remainder }; Show("None", "cast", "sale.open"); Wait();
        }
    }

    private static void Assert(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
}
