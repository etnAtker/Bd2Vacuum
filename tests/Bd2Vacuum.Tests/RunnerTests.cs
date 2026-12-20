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
            Assert(gate.Block(false, false, true, false));
            Assert(gate.Block(false, false, false, true));
            Assert(!gate.Block(false, false, false, false));
            Assert(!gate.Block(false, true, true, false));
            Assert(!gate.Block(true, false, true, false));
            Assert(!gate.Block(true, false, false, true));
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
        check("任务以地图、钓鱼、主线、装备为默认顺序，拖动只保存任务顺序", () =>
        {
            var directory = TestFiles.CreateDirectory("task-order");
            try
            {
                string path = Path.Combine(directory, "settings.json");
                var settings = AppSettings.Parse("{\"windowOpacity\":75}");
                Assert(settings.TaskOrder.SequenceEqual(
                    [TaskKind.MapResource, TaskKind.Fishing, TaskKind.MainStory, TaskKind.EquipmentCollection]));
                var selected = settings.TaskOrder[1];
                settings.MoveTask(3, 0, path);
                var saved = AppSettings.Load(path);
                Assert(saved.WindowOpacity == 75 && saved.TaskOrder.SequenceEqual(
                    [TaskKind.EquipmentCollection, TaskKind.MapResource, TaskKind.Fishing, TaskKind.MainStory]));
                Assert(saved.TaskOrder[2] == selected && saved.TaskOrder.SequenceEqual(settings.TaskOrder));
                settings.MoveTask(0, 3, path);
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
            Assert(draft is { WindowOpacity: 100, ToggleKey: "F8", PauseKey: "F9", StopKey: "F10" });
            draft.WindowOpacity = AppSettings.MinOpacity;
            draft.ToggleKey = "F1";
            draft.PauseKey = "P";
            draft.StopKey = "End";
            draft.Validate();
            var saved = AppSettings.Parse(draft.Serialize());
            Assert(saved is { WindowOpacity: AppSettings.MinOpacity, ToggleKey: "F1", PauseKey: "P", StopKey: "End" });
        });
        check("拒绝越界的不透明度、空快捷键和重复快捷键", () =>
        {
            AppSettings[] cases = [new() { WindowOpacity = AppSettings.MinOpacity - 1 }, new() { WindowOpacity = 101 },
                new() { ToggleKey = " " }, new() { PauseKey = "f8" }, new() { StopKey = "F9" }, new() { ToggleKey = "F10" }];
            foreach (var value in cases)
            {
                try { value.Validate(); throw new Exception("无效的控制台配置通过校验"); }
                catch (InvalidDataException) { }
            }
        });
        check("重复保存配置后，越界草稿不覆盖有效配置", () =>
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
