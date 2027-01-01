using Bd2Vacuum;

internal static class MigrationTests
{
    public static void Run(Action<string, Action> check)
    {
        check("旧配置忽略安装目录并补齐任务默认值", () =>
        {
            var settings = AppSettings.Parse("{\"gameDirectory\":\"D:/game\"}");
            Assert(settings.AutoCheckUpdates && settings.Execution.StableFrames == 2 &&
                !settings.MuteOnFocusLoss && !settings.RightClickBack && settings.CounselingHint && settings.CollectibleHighlight &&
                settings.Execution.HoldMs == 150 && settings.MainStory.StoryTimeoutSeconds == 180 && !settings.MainStory.UseBattleSolver && !settings.WriteLog &&
                settings.Fishing is { MaxCasts: 0, AutoSell: true, SellAtPercent: 90 }, "旧配置加载失败");
        });
        check("便利性功能独立保存，谈心答案提示和一次性收集指示器默认开启", () =>
        {
            var mute = AppSettings.Parse("""{"muteOnFocusLoss":true}""");
            var back = AppSettings.Parse("""{"rightClickBack":true}""");
            var noHighlight = AppSettings.Parse("""{"collectibleHighlight":false}""");
            Assert(!noHighlight.CollectibleHighlight && noHighlight.CounselingHint,
                "关闭一次性收集指示器时影响了谈心答案提示");
            Assert(mute.MuteOnFocusLoss && !mute.RightClickBack && !back.MuteOnFocusLoss && back.RightClickBack,
                "便利性功能开关相互影响");
            var json = Newtonsoft.Json.Linq.JObject.Parse(mute.Serialize());
            Assert(new AppSettings().CounselingHint && (bool?)json["counselingHint"] == true &&
                new AppSettings().CollectibleHighlight && (bool?)json["collectibleHighlight"] == true &&
                (bool?)json["muteOnFocusLoss"] == true && (bool?)json["rightClickBack"] == false,
                "便利性配置键与配置文件不符");
        });
        check("钓鱼旧配置保留竿数，档位与档内范围不影响整条蓄力或收杆暴击区", () =>
        {
            var saved = AppSettings.Parse("""{"fishing":{"maxCasts":7,"castTopCount":6,"castMinPercent":10,"castMaxPercent":90}}""");
            var json = saved.Serialize();
            Assert(saved.Fishing is { MaxCasts: 7, AutoSell: true, SellAtPercent: 90, ChargeMinPercent: 70, ChargeMaxPercent: 90,
                WeakMinPercent: 35, WeakMaxPercent: 75 } && !json.Contains("castTopCount") && !json.Contains("castMinPercent") && !json.Contains("castMaxPercent"),
                "抛竿配置污染了收杆范围或仍保留废弃字段");
        });
        check("通用、主线和钓鱼配置统一保存并往返", () =>
        {
            var directory = TestFiles.CreateDirectory("settings");
            var file = Path.Combine(directory, "settings.json");
            try
            {
                var fishing = new FishingSettings { MaxCasts = 12, AutoSell = false, SellAtPercent = 85,
                    ChargeMinPercent = 80, ChargeMaxPercent = 93, WeakMinPercent = 18, WeakMaxPercent = 62 };
                new AppSettings { WriteLog = true, AutoCheckUpdates = false, MuteOnFocusLoss = true, RightClickBack = true,
                    CounselingHint = false, CollectibleHighlight = false, Execution = new() { HoldMs = 250 },
                    MainStory = new() { StoryTimeoutSeconds = 240, UseBattleSolver = true }, Fishing = fishing }.Save(file);
                var saved = AppSettings.Load(file);
                Assert(!saved.AutoCheckUpdates && saved.WriteLog && saved.Execution.HoldMs == 250 &&
                    saved.MuteOnFocusLoss && saved.RightClickBack && !saved.CounselingHint && !saved.CollectibleHighlight &&
                    saved.MainStory.StoryTimeoutSeconds == 240 && saved.MainStory.UseBattleSolver && saved.Fishing == fishing, "统一配置往返失败");
            }
            finally { Directory.Delete(directory, true); }
        });
        check("主线任务独立检查进度范围和战败", () =>
        {
            var routine = new MainStoryRoutine(new());
            Assert(routine.CheckStart(new()) != null, "主线允许无进度启动");
            var initial = new GameFrame { Quest = new() { PackId = 1, Difficulty = 1 } };
            var first = routine.CreateSession(initial, new());
            var second = routine.CreateSession(initial, new());
            first.Advance(1, new() { Quest = new() { PackId = 2, Difficulty = 1 } });
            second.Advance(1, new() { Quest = initial.Quest, Battle = new() { LoseVisible = true } });
            Assert(first.Status.Phase == "faulted" && first.Status.Message.Contains("章节") &&
                second.Status.Phase == "faulted" && second.Status.Message.Contains("战斗失败"), "主线范围检查缺失");
        });
        check("修改配置仅影响新的运行实例", () =>
        {
            var main = new MainStorySettings { LocateTimeoutSeconds = 1 };
            var common = new ExecutionSettings { StableFrames = 2 };
            var routine = new MainStoryRoutine(main);
            var state = new GameFrame { Quest = new() { PackId = 1 }, Sequence = 1 };
            var session = routine.CreateSession(state, common);
            main.LocateTimeoutSeconds = 60; common.StableFrames = 1;
            session.Advance(1, state);
            session.Advance(1001, state);
            Assert(session.Status.Phase == "faulted", "现有实例的超时被配置修改");
            var next = routine.CreateSession(state, common);
            next.Advance(1, state); next.Advance(1001, state);
            Assert(next.Status.Phase == "running", "新实例没有使用保存的参数");
            var stable = new ExecutionSettings { StableFrames = 2 };
            var machine = new RoutineMachine(routine.CreateDefinition(), stable);
            stable.StableFrames = 1;
            state.Ui["field.quicklyQuest"] = new() { Clickable = true };
            Assert(machine.Advance(1, state) == null, "稳定观测配置没有复制");
        });
        check("配置范围错误明确拒绝保存", () =>
        {
            var rejected = 0;
            try { new ExecutionSettings { HoldMs = 10 }.Validate(); } catch (InvalidDataException) { rejected++; }
            try { new MainStorySettings { BattleTimeoutSeconds = 0 }.Validate(); } catch (InvalidDataException) { rejected++; }
            try { new FishingSettings { MaxCasts = -1 }.Validate(); } catch (InvalidDataException) { rejected++; }
            Assert(rejected == 3, "无效配置未拒绝");
        });
        check("拒绝全部跳过、负数次数、暴击区为空、倒置或越界", () =>
        {
            new FishingSettings { WeakMinPercent = 0, WeakMaxPercent = 100 }.Validate();
            foreach (var invalid in new FishingSettings[] {
                new() { SellAtPercent = 0 }, new() { SellAtPercent = 101 },
                new() { ChargeMinPercent = -1 }, new() { ChargeMaxPercent = 101 }, new() { ChargeMinPercent = 90 }, new() { ChargeMaxPercent = 65 },
                new() { WeakMinPercent = 80 }, new() { WeakMinPercent = 75 }, new() { WeakMinPercent = -1 }, new() { WeakMaxPercent = 101 } })
            {
                try { invalid.Validate(); }
                catch (InvalidDataException) { continue; }
                throw new Exception("允许了无效配置 " + invalid);
            }
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
