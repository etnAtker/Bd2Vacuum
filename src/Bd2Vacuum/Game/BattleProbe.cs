#if BATTLE_PROBE
using HarmonyLib;
using Newtonsoft.Json;
using Side = ὤὨὡὠὮὣὦὩὮὤὮ;
using Unit = ὩὥὢὣὯὣὧὫὠὫὭ;

namespace Bd2Vacuum.Game;

internal static class BattleProbe
{
    private static readonly Harmony harmony = new("io.github.bd2vacuum.battle." + Guid.NewGuid().ToString("N"));
    private static Action<Exception>? report;
    private static StreamWriter? writer;
    public static string? Error { get; private set; }
    private static BattlePlayManager? current;
    private static int turn;
    private static bool calculating;
    private static bool awaitingFirstAction;
    private static bool field;
    public static bool Active => writer != null;

    public static void Bind(Action<Exception> error)
    {
        Directory.CreateDirectory(ProbePaths.Directory);
        report = error;
        File.Delete(Path.Combine(ProbePaths.Directory, "request.txt"));
    }

    public static void Start(bool fieldBattle = false)
    {
        if (Active) throw new InvalidOperationException("采样已开启");
        Error = null;
        field = fieldBattle;
        void Patch(Type type, string method, string? before, string? after)
        {
            var target = AccessTools.DeclaredMethod(type, method) ?? throw new MissingMethodException(type.Name, method);
            HarmonyMethod? Hook(string? name) => name == null ? null : new HarmonyMethod(typeof(BattleProbe), name);
            harmony.Patch(target, prefix: Hook(before), postfix: Hook(after));
        }
        try
        {
            Patch(typeof(BattlePlayManager), nameof(BattlePlayManager.ProcessBattleStart), nameof(Begin), null);
            Patch(typeof(ὢὬὦὫὬὪὢὮὧὠὪ), nameof(ὢὬὦὫὬὪὢὮὧὠὪ.ὫὭὯὫὭὥὠὡὬὭὢ), null, nameof(Calculated));
            Patch(typeof(ὢὬὦὫὬὪὢὮὧὠὪ), "ὢὦὮὦὭὯὢὮὧὮὡ", nameof(Ready), nameof(ActionDone));
            Patch(typeof(Unit), nameof(Unit.ὣὪὬὡὥὤὧὮὤὡὫ), nameof(BeforeDamage), nameof(AfterDamage));
            Patch(typeof(BattlePlayManager), nameof(BattlePlayManager.ProcessTurnUpdate), null, nameof(End));
            Patch(typeof(BattleProcessManager), nameof(BattleProcessManager.BattleResult), nameof(End), null);
            var file = Path.Combine(ProbePaths.Directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".jsonl");
            writer = new StreamWriter(file);
            Write("session", new { schema = 2, gameMvid = PluginInfo.GameMvid, version = PluginInfo.Version,
                build = typeof(BattleProbe).Module.ModuleVersionId, field });
        }
        catch { Stop(); throw; }
    }

    public static void Stop()
    {
        var output = writer;
        writer = null;
        current = null;
        calculating = false;
        turn = 0;
        try { harmony.UnpatchSelf(); }
        finally { output?.Dispose(); }
    }

    public static void Unbind()
    {
        report = null;
        Stop();
    }

    private static void Write(string kind, object data)
    {
        writer!.WriteLine(JsonConvert.SerializeObject(new { kind, turn, data }));
        if (kind != "damage" && kind != "action") writer.Flush();
    }

    // 观察失败不打断客户端的行动结算。
    private static void Observe(Action action)
    {
        if (!Active || Error != null) return;
        try { action(); }
        catch (Exception error)
        {
            Error = error.Message;
            current = null;
            report?.Invoke(error);
        }
    }

    private static void Begin(BattlePlayManager __instance) => Observe(() =>
    {
        if (!field && !__instance.IsTarosTactics()) return;
        current = __instance;
        turn = current.GetBattleTurn();
        calculating = current.IsActiveBattleMachine();
        awaitingFirstAction = calculating;
        var table = current.ὥὥὮὧὪὤὫὫὥὬὪ;
        Write("before", new { group = field ? 0 : table.GroupId, stage = field ? 0 : table.Id, blue = current.IsBlueTurn(),
            engine = calculating ? "V2" : "V1", board = BattleSnapshot.Board(current, false) });
    });

    // 技能预扣和回合开始效果在首个行动之前完成。输入与行动结果分行保存。
    private static void Ready(ὢὬὦὫὬὪὢὮὧὠὪ __instance) => Observe(() =>
    {
        if (!awaitingFirstAction || current == null || __instance != current.ὢὬὦὫὬὪὢὮὧὠὪ) return;
        awaitingFirstAction = false;
        var mode = __instance.ὥὩὡὣὡὩὬὣὣὨὪ;
        Write("ready", new
        {
            width = ὪὮὫὥὢὯὯὧὨὥὩ.ὪὤὯὣὦὫὦὣὨὪὨ(mode), cells = ὪὮὫὥὢὯὯὧὨὥὩ.ὮὮὠὨὪὠὫὪὬὡὢ(mode),
            maxSp = __instance.ὧὦὫὪὤὩὪὥὠὥὧ(), minDamage = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὪὦὤὥὡὤὩὯὩὥ, chainRate = ὫὠὠὯὥὡὦὤὫὮὠ.ὠὮὥὣὣὢὫὮὧὧὨ,
            hpLimit = ὫὠὠὯὥὡὦὤὫὮὠ.ὢὣὫὧὥὥὯὯὮὮὨ,
            maxDefense = ὫὠὠὯὥὡὦὤὫὮὠ.ὩὡὣὦὭὡὮὢὤὠὫ,
            spReductionMin = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὮὧὡὪὥὯὨὨὡὥ, spReductionMax = ὫὠὠὯὥὡὦὤὫὮὠ.ὯὫὭὣὡὯὢὨὠὢὨ,
            damageRate = __instance.ὥὬὥὧὫὦὮὦὣὪὠ?.DamageRate,
            healthRate = __instance.ὥὬὥὧὫὦὮὦὣὪὠ?.HealthRate,
            deathTime = BattleSnapshot.DeathTime(current), deathCells = BattleSnapshot.DeathCells(current), board = BattleSnapshot.Board(current, true, true)
        });
    });

    private static void ActionDone(ὢὬὦὫὬὪὢὮὧὠὪ __instance) => Observe(() =>
    {
        if (current == null || !calculating || __instance != current.ὢὬὦὫὬὪὢὮὧὠὪ) return;
        var action = __instance.ὥὬὤὣὫὧὠὡὤὮὭ;
        Write("action", new
        {
            index = __instance.ὥὡὨὤὯὣὮὣὥὥὡ.ὨὩὧὫὮὣὢὢὫὩὩ, actor = action.ὠὨὫὩὩὤὭὧὧὣὬ?.ὨὭὮὧὯὢὯὧὭὨὯ,
            targets = action.ὧὧὡὡὪὠὮὬὬὯὮ?.Select(t => t.ὨὭὮὧὯὢὯὧὭὨὯ).ToArray(),
            blueSp = __instance.ὭὧὤὢὬὬὯὯὦὠὩ(Side.TT_BLUE).ὧὭὭὠὩὪὢὨὥὤὩ, redSp = __instance.ὭὧὤὢὬὬὯὯὦὠὩ(Side.TT_RED).ὧὭὭὠὩὪὢὨὥὤὩ,
            eventCount = __instance.ὥὥὢὡὡὢὩὦὧὨὥ.Count,
            units = __instance.ὫὤὧὮὤὫὨὧὣὡὬ(Side.TT_BLUE).Concat(__instance.ὫὤὧὮὤὫὨὧὣὡὬ(Side.TT_RED))
                .Where(c => c.ὢὧὥὬὤὦὡὪὨὮὡ != 0).Select(c => new { id = c.ὨὭὮὧὯὢὯὧὭὨὯ, cell = c.ὮὪὭὫὦὥὫὯὯὨὥ,
                    hp = c.ὭὮὬὯὯὢὪὣὥὠὭ(), chain = c.ὢὯὪὬὦὬὪὧὬὯὧ, buffs = c.ὣὧὧὯὪὠὯὧὦὨὯ.Select(b => b.ὧὬὨὫὨὧὪὤὦὮὮ.Id).ToArray() }).ToArray()
        });
    });

    private static void Calculated(ὢὬὦὫὬὪὢὮὧὠὪ __instance) => Observe(() =>
    {
        if (current == null || !calculating || __instance != current.ὢὬὦὫὬὪὢὮὧὠὪ) return;
        calculating = false;
        // 客户端展示时按键取出并删除事件。此处只复制，不调用取出方法。
        Write("calculated", new { board = BattleSnapshot.Board(current, true), events = Events(__instance) });
    });

    private static object Events(ὢὬὦὫὬὪὢὮὧὠὪ world) =>
        world.ὥὥὢὡὡὢὩὦὧὨὥ.Select(pair => new
        {
            action = pair.Key.ὠὢὧὨὢὨὭὥὫὭὩ, type = pair.Key.ὩὡὬὯὦὠὭὨὪὣὩ.ToString(),
            actor = pair.Key.ὢὨὠὯὨὡὧὬὤὭὮ, target = pair.Key.ὡὮὤὡὮὫὥὪὮὪὡ, actorCell = pair.Key.ὯὡὬὡὠὪὣὮὭὥὥ,
            targetCell = pair.Key.ὩὠὡὠὧὥὪὠὯὬὧ, attacker = pair.Key.ὥὭὯὬὢὨὪὨὫὤὯ, buff = pair.Key.ὫὢὤὨὬὤὧὪὦὥὭ,
            hit = pair.Key.ὥὬὨὥὪὠὡὣὧὩὧ, value = pair.Value.ὭὠὤὥὧὫὦὣὩὬὫ, critical = pair.Value.ὮὡὪὭὯὨὢὥὫὤὪ,
            heal = pair.Value.ὠὩὯὤὮὬὩὮὦὬὫ, extraHeal = pair.Value.ὡὫὤὬὡὬὫὣὯὫὯ
        }).ToArray();

    private static void BeforeDamage(Unit __instance, out long __state)
    {
        long hp = 0;
        if (current != null) Observe(() => hp = __instance.ὭὮὬὯὯὢὪὣὥὠὭ());
        __state = hp;
    }

    private static void AfterDamage(Unit __instance, ὣὫὬὥὥὢὡὩὫὨὮ __0, long __state) => Observe(() =>
    {
        if (current == null) return;
        Write("damage", new { phase = calculating ? "logic" : "display",
            action = calculating ? current.ὢὬὦὫὬὪὢὮὧὠὪ.ὥὡὨὤὯὣὮὣὥὥὡ.ὨὩὧὫὮὣὢὢὫὩὩ : current.GetActionIndex(),
            actor = __0.ὨὫὭὭὥὪὫὯὬὧὠ?.ὨὭὮὧὯὢὯὧὭὨὯ, target = __instance.ὨὭὮὧὯὢὯὧὭὨὯ, value = __0.ὥὠὮὫὤὫὧὪὮὥὫ,
            critical = __0.ὤὩὬὨὧὮὠὪὢὬὧ, before = __state, after = __instance.ὭὮὬὯὯὢὪὣὥὠὭ() });
    });

    private static void End() => Observe(() =>
    {
        if (current == null) return;
        Write("displayed", new { board = BattleSnapshot.Board(current, false),
            remaining = current.IsActiveBattleMachine() ? Events(current.ὢὬὦὫὬὪὢὮὧὠὪ) : null });
        current = null;
    });
}
#endif
