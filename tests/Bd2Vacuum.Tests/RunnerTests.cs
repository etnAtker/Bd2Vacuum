using Bd2Vacuum;

internal static class RunnerTests
{
    public static void Run(Action<string, Action> check)
    {
        check("本地执行器按帧确认，暂停冻结时钟，继续时不重复发送动作", () =>
        {
            var frame = new GameFrame { Width = 1920, Height = 1080, Sequence = 1, Quest = new() { PackId = 1 } };
            frame.Ui["field.quicklyQuest"] = new() { Clickable = true };
            var runner = new TaskRunner();
            runner.Start(new MainStoryRoutine(new()), frame, new() { StableFrames = 1, HoldMs = 321 });
            Assert(runner.Tick(frame) is { Target: "field.quicklyQuest", HoldMs: 321, Width: 1920, Height: 1080 });
            frame.Sequence++;
            Assert(runner.Pending && runner.Tick(frame) == null);
            runner.Complete(frame.Sequence, false);
            runner.Pause(true);
            var time = runner.Elapsed;
            frame.Ui["quicklyQuest.auto"] = new() { Clickable = true };
            Assert(runner.Paused && runner.Tick(frame) == null && time == runner.Elapsed);
            runner.Pause(false);
            runner.Tick(frame);
            Assert(runner.Status?.State == "locate");
            frame.Sequence++;
            runner.Tick(frame);
            Assert(runner.Status?.State == "exploration");
            runner.Stop();
            Assert(!runner.Running && !runner.Pending && runner.Status?.Phase == "stopped");
        });
        check("保留抛竿条件和独立按住时限，停止后忽略迟到结果", () =>
        {
            var frame = new GameFrame { Fishing = new() { AreaId = 1, Phase = "None", Capacity = 20, CanCast = true,
                SupportsCastKey = true, Sale = new() } };
            frame.Ui["fishing.cast"] = new() { Clickable = true };
            var runner = new TaskRunner();
            runner.Start(new FishingRoutine(), frame, new() { StableFrames = 1, HoldMs = 31 });
            GameAction? action = null;
            while (frame.Sequence++ < 10 && action == null) action = runner.Tick(frame);
            Assert(action is { Target: "fishing.cast", HoldMs: > 31, ReleaseAt: >= 0.7f and <= 0.9f });
            runner.Stop("停止原因");
            runner.Complete(frame.Sequence, false);
            Assert(!runner.Pending && !runner.Running && runner.Status?.Message == "停止原因");
        });
        check("面板按下后移出仍拦截松开，游戏按下后移入面板仍可松开", () =>
        {
            var gate = new PointerGate();
            Assert(gate.Block(true, false, false, false));
            Assert(gate.Block(true, true, true, false));
            Assert(gate.Block(false, true, true, false));
            Assert(gate.Block(false, false, true, false));
            Assert(gate.Block(false, false, false, true));
            Assert(!gate.Block(false, false, false, false));
            Assert(!gate.Block(false, true, true, false));
            Assert(!gate.Block(true, false, true, false));
            Assert(!gate.Block(true, false, false, true));
            Assert(gate.Block(true, true, false, true));
            Assert(!gate.Block(false, false, false, false));
        });
        check("配方可点击时仍须确认接收者才能开始拖动", () =>
        {
            var frame = new GameFrame();
            const string id = "craft.recipe:1";
            frame.Ui[id] = new() { Clickable = true };
            Assert(RoutineMachine.CanClick(id, frame) && !RoutineMachine.CanDrag(id, frame));
            frame.Ui[id].Draggable = true;
            Assert(RoutineMachine.CanDrag(id, frame));
        });
        check("控件与路线按需读取，每个决策帧独立", () =>
        {
            int hits = 0, plans = 0;
            GameFrame Read() => new() { Locate = _ => { hits++; return new() { Clickable = true }; }, ReadRoutes = () => plans++ };
            var frame = Read();
            Assert(hits == 0 && plans == 0);
            Assert(frame.Has("test") && RoutineMachine.CanClick("test", frame) && hits == 1);
            frame.EnsureRoutes(); frame.EnsureRoutes();
            Assert(plans == 1 && Read().Has("test") && hits == 2);
        });
        check("后台计算按条件复用并取消过期任务，失败传回调用方", () =>
        {
            using var work = new BackgroundWork<string>();
            using var started = new ManualResetEventSlim();
            using var canceled = new ManualResetEventSlim();
            Assert(work.Get("old", token =>
            {
                started.Set();
                if (SpinWait.SpinUntil(() => token.IsCancellationRequested, 3000)) canceled.Set();
                return "old";
            }) == null);
            Assert(started.Wait(3000));
            int calls = 0;
            string? Poll() => work.Get("new", _ => { Interlocked.Increment(ref calls); return "new"; });
            Assert(SpinWait.SpinUntil(() => Poll() == "new", 3000) && canceled.Wait(3000));
            Assert(Poll() == "new" && calls == 1);
            try
            {
                SpinWait.SpinUntil(() => work.Get("fail", _ => throw new InvalidDataException("后台错误")) != null, 3000);
                throw new Exception("后台异常未抛出");
            }
            catch (InvalidDataException error) when (error.Message == "后台错误") { }
        });
        check("章节与任务上下拖动时，松手落点与原列表的插入线一致", () =>
        {
            foreach (int step in new[] { 36, 46 })
            for (int from = 0; from < 5; from++)
            for (int to = 0; to < 5; to++)
            {
                var rows = new List<int> { 11, 22, 33, 44, 55 };
                var (target, gap) = ListReorder.Locate(from, rows.Count, (to + 0.5f) * step, step);
                if (from == to) { Assert((target, gap) == (-1, -1)); continue; }
                Assert(target == to);
                int moving = rows[from];
                // 按原列表插入线分成两段，去掉原条目后再夹入两段之间。
                var expected = rows.Take(gap).Where(id => id != moving).Append(moving)
                    .Concat(rows.Skip(gap).Where(id => id != moving)).ToArray();
                ListReorder.Move(rows, from, target);
                Assert(rows[to] == moving && rows.SequenceEqual(expected));
            }
        });
        check("章节拖动在滚动后的行边界切换插入线，列表外取消", () =>
        {
            const int step = 36, count = 20, scroll = 180, top = 104;
            (int Target, int Gap) At(int y) => ListReorder.Locate(0, count, y + scroll - top, step);
            Assert(At(31) == (2, 3) && At(32) == (3, 4));
            Assert(ListReorder.Locate(3, count, 0, step) == (0, 0));
            Assert(ListReorder.Locate(3, count, count * step - 1, step) == (count - 1, count));
            Assert(ListReorder.Locate(3, count, -1, step) == (-1, -1));
            Assert(ListReorder.Locate(3, count, count * step, step) == (-1, -1));
            Assert(ListReorder.Locate(-1, count, step, step) == (-1, -1));
        });
        check("左栏拖动只在边缘滚动，超出六行后仍能移到首尾", () =>
        {
            const int step = 41, view = step * 6, count = 12, height = step * count;
            Assert(ListReorder.DragScroll(0, view - 1, view, view) == 0);
            Assert(ListReorder.DragScroll(0, 1, view, height) == 0);
            float offset = ListReorder.DragScroll(0, view - 1, view, height);
            Assert(offset > 0 && ListReorder.DragScroll(offset, view / 2, view, height) == offset);
            for (int i = 0; i < 100; i++) offset = ListReorder.DragScroll(offset, view - 1, view, height);
            Assert(offset == height - view);
            Assert(ListReorder.Locate(0, count, offset + view - 1, step) == (count - 1, count));
            for (int i = 0; i < 100; i++) offset = ListReorder.DragScroll(offset, 0, view, height);
            Assert(offset == 0 && ListReorder.Locate(count - 1, count, offset, step) == (0, 0));
        });
        check("任务以地图、钓鱼、教材、战斗求解、主线、装备为默认顺序，拖动只保存任务顺序", () =>
        {
            var directory = TestFiles.CreateDirectory("task-order");
            try
            {
                string path = Path.Combine(directory, "settings.json");
                var settings = AppSettings.Parse("{\"windowOpacity\":75}");
                Assert(settings.TaskOrder.SequenceEqual(
                    [TaskKind.MapResource, TaskKind.Fishing, TaskKind.Tactics, TaskKind.BattleSolver, TaskKind.MainStory, TaskKind.EquipmentCollection]));
                var selected = settings.TaskOrder[1];
                settings.MoveTask(4, 0, path);
                var saved = AppSettings.Load(path);
                Assert(saved.WindowOpacity == 75 && saved.TaskOrder.SequenceEqual(
                    [TaskKind.MainStory, TaskKind.MapResource, TaskKind.Fishing, TaskKind.Tactics, TaskKind.BattleSolver, TaskKind.EquipmentCollection]));
                Assert(saved.TaskOrder[2] == selected && saved.TaskOrder.SequenceEqual(settings.TaskOrder));
                settings.MoveTask(0, 4, path);
                Assert(AppSettings.Load(path).TaskOrder.SequenceEqual(new AppSettings().TaskOrder));
                Assert(settings.Serialize().Contains("MapResource", StringComparison.Ordinal));
            }
            finally { Directory.Delete(directory, true); }
        });
        check("任务顺序不允许遗漏、重复或未知任务", () =>
        {
            foreach (var order in new[] { new TaskKind[] { TaskKind.MapResource, TaskKind.Fishing },
                [TaskKind.MainStory, TaskKind.MapResource, TaskKind.Fishing, TaskKind.MainStory],
                [TaskKind.MapResource, TaskKind.Fishing, TaskKind.MainStory, (TaskKind)99] })
            {
                try { new AppSettings { TaskOrder = order }.Validate(); throw new Exception("无效任务顺序通过校验"); }
                catch (InvalidDataException) { }
            }
        });
        check("控制台使用默认快捷键和不透明度，保存后能读回自定义值", () =>
        {
            var draft = AppSettings.Parse("{}");
            Assert(draft is { WindowOpacity: 100, SolveKey: "F7", ToggleKey: "F8", PauseKey: "F9", StopKey: "F10" });
            draft.WindowOpacity = AppSettings.MinOpacity;
            draft.SolveKey = "F6";
            draft.ToggleKey = "F1";
            draft.PauseKey = "P";
            draft.StopKey = "End";
            draft.Validate();
            var saved = AppSettings.Parse(draft.Serialize());
            Assert(saved is { WindowOpacity: AppSettings.MinOpacity, SolveKey: "F6", ToggleKey: "F1", PauseKey: "P", StopKey: "End" });
        });
        check("旧配置已使用 F7 时保留原绑定，求解并执行可另行设键", () =>
        {
            var old = AppSettings.Parse("""{"pauseKey":"f7"}""");
            old.Validate();
            Assert(old is { SolveKey: "None", PauseKey: "f7" });
            Assert(AppSettings.Parse(old.Serialize()).SolveKey == "None");
            old.SolveKey = "F5";
            old.Validate();
            Assert(AppSettings.Parse(old.Serialize()).SolveKey == "F5");
        });
        check("旧配置默认主窗口居中，两个窗口分别保存位置并共用缩放", () =>
        {
            var directory = TestFiles.CreateDirectory("window-layout");
            try
            {
                string path = Path.Combine(directory, "settings.json");
                var current = AppSettings.Parse("""{"windowOpacity":75}""");
                Assert(current.PanelPosition == null && current.BarPosition == new WindowPosition(18, 18) &&
                    current.WindowZoom == 100);
                var edit = AppSettings.Parse(current.Serialize());
                edit.PanelPosition = new(80.5f, 124);
                edit.BarPosition = new(640, 0);
                edit.WindowZoom = 120;
                var saved = edit.SaveChanges(current, path);
                var loaded = AppSettings.Load(path);
                Assert(loaded.PanelPosition == edit.PanelPosition && loaded.BarPosition == edit.BarPosition &&
                    loaded.WindowZoom == 120 && loaded.WindowOpacity == 75);
                loaded.BarPosition = new(0, 12);
                loaded.SaveChanges(saved, path);
                var next = AppSettings.Load(path);
                Assert(next.PanelPosition == edit.PanelPosition && next.BarPosition == loaded.BarPosition && next.WindowZoom == 120);
            }
            finally { Directory.Delete(directory, true); }
        });
        check("窗口适应可见范围，恢复分辨率后仍使用保存的落点", () =>
        {
            Assert(WindowPosition.Fit(null, 600, 400) == (300, 200));
            var position = new WindowPosition(550, 120);
            Assert(WindowPosition.Fit(position, 300, 90) == (300, 90));
            Assert(WindowPosition.Fit(position, 600, 400) == (550, 120));
        });
        check("拒绝无效的窗口坐标、缩放、不透明度和快捷键", () =>
        {
            AppSettings[] cases = [new() { WindowOpacity = AppSettings.MinOpacity - 1 }, new() { WindowOpacity = 101 },
                new() { WindowZoom = 69 }, new() { WindowZoom = 201 }, new() { PanelPosition = new(-1, 10) },
                new() { BarPosition = new(5, float.NaN) }, new() { PanelPosition = new(float.PositiveInfinity, 0) },
                new() { ToggleKey = " " }, new() { PauseKey = "f8" }, new() { StopKey = "F9" }, new() { ToggleKey = "F10" },
                new() { SolveKey = "" }, new() { SolveKey = "f10" }, AppSettings.Parse("""{"solveKey":"F7","toggleKey":"f7"}""")];
            foreach (var value in cases)
            {
                try { value.Validate(); throw new Exception("无效的控制台配置通过校验"); }
                catch (InvalidDataException) { }
            }
        });
        check("直接输入整数遵守边界，拒绝空值、非整数及溢出", () =>
        {
            var hold = new NumberRange(30, 2000, false);
            Assert(hold.TryRead(" 30 ", out var min) && min == 30 && hold.TryRead("2000", out var max) && max == 2000);
            foreach (var text in new[] { "", "29", "2001", "120.5", "-80", "1e2", "80ms", "2147483648" })
                Assert(!hold.TryRead(text, out _));
            var count = new NumberRange(0, int.MaxValue, false);
            Assert(count.TryRead("0", out var zero) && zero == 0 && count.TryRead("2147483647", out var limit) &&
                limit == int.MaxValue && !count.TryRead("2147483648", out _));
        });
        check("增耗百分比按十分之一往返，拒绝超出精度和范围的输入", () =>
        {
            var range = new NumberRange(0, 1000, true);
            Assert(range.Format(50) == "5.0" && range.TryRead("5.2", out var value) && value == 52);
            Assert(range.TryRead("0,1", out var small) && small == 1 && range.TryRead("100", out var max) && max == 1000);
            foreach (var text in new[] { "", ".", "-1", "5.25", "100.1", "1.2.3", "99999999999999999999999999999" })
                Assert(!range.TryRead(text, out _));
        });
        check("自动保存只写入变更，运行参数和后续编辑互相独立", () =>
        {
            var directory = TestFiles.CreateDirectory("autosave");
            try
            {
                var path = Path.Combine(directory, "settings.json");
                var applied = new AppSettings();
                var edit = AppSettings.Parse(applied.Serialize());
                Assert(edit.SaveChanges(applied, path) == applied && !File.Exists(path));
                edit.Fishing.MaxCasts = 6;
                edit.RightClickBack = true;
                edit.MapResource.PackOrder = [3, 1];
                var saved = edit.SaveChanges(applied, path);
                Assert(saved != applied && saved == edit.SaveChanges(saved, path) && applied.Fishing.MaxCasts == 0);
                edit.MapResource.PackOrder[0] = 2;
                edit.Fishing.ChargeMinPercent = edit.Fishing.ChargeMaxPercent;
                try { edit.SaveChanges(saved, path); throw new Exception("无效范围覆盖配置"); }
                catch (InvalidDataException) { }
                Assert(saved.MapResource.PackOrder[0] == 3 && saved.RightClickBack && saved.Fishing.MaxCasts == 6 &&
                    saved.Serialize() == AppSettings.Load(path).Serialize());
                edit = AppSettings.Parse(saved.Serialize());
                edit.WindowOpacity = 60;
                Directory.CreateDirectory(path + ".new");
                try { edit.SaveChanges(saved, path); throw new Exception("写入失败未报告"); }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
                Assert(saved.WindowOpacity == 100 && saved.Serialize() == AppSettings.Load(path).Serialize());
            }
            finally { Directory.Delete(directory, true); }
        });
        check("重复保存配置后，越界值不覆盖有效配置", () =>
        {
            var directory = TestFiles.CreateDirectory("overwrite");
            try
            {
                string path = Path.Combine(directory, "settings.json");
                var draft = new AppSettings();
                draft.Save(path); draft.Fishing.AutoSell = false; draft.Save(path);
                draft.Execution.HoldMs = 0;
                try { draft.Save(path); throw new Exception("无效配置已写入"); }
                catch (InvalidDataException) { }
                var saved = AppSettings.Load(path);
                Assert(!saved.Fishing.AutoSell && saved.Execution.HoldMs == 150);
            }
            finally { Directory.Delete(directory, true); }
        });
    }

    private static void Assert(bool value)
    {
        if (!value) throw new Exception("本地执行行为与预期不一致");
    }
}
