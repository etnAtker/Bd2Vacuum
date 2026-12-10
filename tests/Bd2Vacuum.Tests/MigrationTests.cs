using System.Text.Json;
using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal static class MigrationTests
{
    public static void Run(Action<string, Action> check)
    {
        check("旧配置保留游戏目录并补齐任务默认值", () =>
        {
            var settings = JsonSerializer.Deserialize("{\"gameDirectory\":\"D:/game\"}", WireJson.Default.AppSettings)!;
            Assert(settings.GameDirectory == "D:/game" && settings.Execution.StableFrames == 2 &&
                settings.Execution.HoldMs == 150 && settings.MainStory.StoryTimeoutSeconds == 180 && !settings.WriteTrafficLog, "旧配置加载失败");
        });
        check("通用与主线配置统一保存并往返", () =>
        {
            var directory = TestFiles.CreateDirectory("settings");
            var file = Path.Combine(directory, "settings.json");
            try
            {
                new AppSettings { GameDirectory = "D:/game", WriteTrafficLog = true, Execution = new() { HoldMs = 250 },
                    MainStory = new() { StoryTimeoutSeconds = 240 } }.Save(file);
                var saved = AppSettings.Load(file);
                Assert(saved.GameDirectory == "D:/game" && saved.WriteTrafficLog && saved.Execution.HoldMs == 250 &&
                    saved.MainStory.StoryTimeoutSeconds == 240, "统一配置往返失败");
            }
            finally { Directory.Delete(directory, true); }
        });
        check("主线任务独立检查进度范围和战败", () =>
        {
            var routine = new MainStoryRoutine(new());
            Assert(routine.CheckStart(new()) != null, "主线允许无进度启动");
            var initial = new Observation { Quest = new() { PackId = 1, Difficulty = 1 } };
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
            var state = new Observation { Quest = new() { PackId = 1 }, Sequence = 1 };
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
            Assert(rejected == 2, "无效配置未拒绝");
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
