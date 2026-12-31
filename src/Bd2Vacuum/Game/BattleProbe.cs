#if BATTLE_PROBE
using HarmonyLib;
using Newtonsoft.Json;
using Side = ὭὯὩὬὩὥὤὩὨὡὯ;
using Unit = ὦὦὮὢὬὦὤὫὦὩὤ;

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
            Patch(typeof(ὠὧὨὡὠὡὢὮὦὧὫ), nameof(ὠὧὨὡὠὡὢὮὦὧὫ.ὣὬὡὥὬὭὤὫὡὨὢ), null, nameof(Calculated));
            Patch(typeof(ὠὧὨὡὠὡὢὮὦὧὫ), "ὧὢὫὨὡὨὤὦὨὬὧ", nameof(Ready), nameof(ActionDone));
            Patch(typeof(Unit), nameof(Unit.ὧὮὣὪὭὡὦὢὭὮὫ), nameof(BeforeDamage), nameof(AfterDamage));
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
        var table = current.ὩὥὧὠὫὣὢὡὪὪὯ;
        Write("before", new { group = field ? 0 : table.GroupId, stage = field ? 0 : table.Id, blue = current.IsBlueTurn(),
            engine = calculating ? "V2" : "V1", board = BattleSnapshot.Board(current, false) });
    });

    // 技能预扣和回合开始效果在首个行动之前完成。输入与行动结果分行保存。
    private static void Ready(ὠὧὨὡὠὡὢὮὦὧὫ __instance) => Observe(() =>
    {
        if (!awaitingFirstAction || current == null || __instance != current.ὠὧὨὡὠὡὢὮὦὧὫ) return;
        awaitingFirstAction = false;
        var mode = __instance.ὭὤὤὣὫὪὪὥὯὩὤ;
        Write("ready", new
        {
            width = ὥὡὨὬὯὨὡὯὨὧὦ.ὧὪὫὫὠὦὢὫὣὣὭ(mode), cells = ὥὡὨὬὯὨὡὯὨὧὦ.ὦὠὣὩὢὢὤὡὭὤὥ(mode),
            maxSp = __instance.ὩὪὠὭὨὧὢὤὯὬὫ(), minDamage = ὭὩὫὨὤὤὣὣὠὠὩ.ὨὯὨὪὣὮὥὫὥὯὧ, chainRate = ὭὩὫὨὤὤὣὣὠὠὩ.ὣὮὥὧὦὬὡὪὭὩὯ,
            hpLimit = ὭὩὫὨὤὤὣὣὠὠὩ.ὥὩὥὢὢὬὧὢὪὠὬ,
            maxDefense = ὭὩὫὨὤὤὣὣὠὠὩ.ὫὣὬὤὭὫὣὫὥὥὡ,
            spReductionMin = ὭὩὫὨὤὤὣὣὠὠὩ.ὧὥὫὧὡὥὣὨὥὯὢ, spReductionMax = ὭὩὫὨὤὤὣὣὠὠὩ.ὬὢὥὬὭὧὨὪὬὭὮ,
            damageRate = __instance.ὨὦὥὮὣὤὨὢὪὧὯ?.DamageRate,
            healthRate = __instance.ὨὦὥὮὣὤὨὢὪὧὯ?.HealthRate,
            deathTime = BattleSnapshot.DeathTime(current), deathCells = BattleSnapshot.DeathCells(current), board = BattleSnapshot.Board(current, true, true)
        });
    });

    private static void ActionDone(ὠὧὨὡὠὡὢὮὦὧὫ __instance) => Observe(() =>
    {
        if (current == null || !calculating || __instance != current.ὠὧὨὡὠὡὢὮὦὧὫ) return;
        var action = __instance.ὤὤὨὤὩὣὪὬὭὣὡ;
        Write("action", new
        {
            index = __instance.ὠὮὭὠὦὤὬὬὮὨὯ.ὯὫὠὥὩὢὭὬὢὭὥ, actor = action.ὦὮὩὢὧὮὤὣὨὦὣ?.ὪὦὮὢὢὯὡὭὤὪὭ,
            targets = action.ὬὢὤὪὣὪὦὠὨὯὮ?.Select(t => t.ὪὦὮὢὢὯὡὭὤὪὭ).ToArray(),
            blueSp = __instance.ὭὧὠὮὢὩὡὮὠὫὣ(Side.TT_BLUE).ὥὭὮὦὡὥὩὠὢὬὫ, redSp = __instance.ὭὧὠὮὢὩὡὮὠὫὣ(Side.TT_RED).ὥὭὮὦὡὥὩὠὢὬὫ,
            eventCount = __instance.ὡὩὡὮὭὢὯὧὣὮὬ.Count,
            units = __instance.ὬὯὡὫὨὡὠὧὠὮὭ(Side.TT_BLUE).Concat(__instance.ὬὯὡὫὨὡὠὧὠὮὭ(Side.TT_RED))
                .Where(c => c.ὨὮὠὢὧὣὯὫὨὢὭ != 0).Select(c => new { id = c.ὪὦὮὢὢὯὡὭὤὪὭ, cell = c.ὧὯὣὨὭὢὮὯὡὦὩ,
                    hp = c.ὭὮὪὦὩὥὯὡὯὫὭ(), chain = c.ὧὤὡὦὬὫὨὣὮὫὧ, buffs = c.ὤὯὡὭὤὠὣὪὮὡὮ.Select(b => b.ὧὡὡὠὬὮὥὡὨὧὮ.Id).ToArray() }).ToArray()
        });
    });

    private static void Calculated(ὠὧὨὡὠὡὢὮὦὧὫ __instance) => Observe(() =>
    {
        if (current == null || !calculating || __instance != current.ὠὧὨὡὠὡὢὮὦὧὫ) return;
        calculating = false;
        // 客户端展示时按键取出并删除事件。此处只复制，不调用取出方法。
        Write("calculated", new { board = BattleSnapshot.Board(current, true), events = Events(__instance) });
    });

    private static object Events(ὠὧὨὡὠὡὢὮὦὧὫ world) =>
        world.ὡὩὡὮὭὢὯὧὣὮὬ.Select(pair => new
        {
            action = pair.Key.ὭὡὯὦὩὫὡὩὤὥὡ, type = pair.Key.ὪὣὪὨὫὥὥὦὥὮὪ.ToString(),
            actor = pair.Key.ὠὯὤὮὨὬὮὢὦὠὧ, target = pair.Key.ὠὢὪὬὠὦὡὣὯὯὤ, actorCell = pair.Key.ὧὣὧὭὪὩὤὥὪὠὡ,
            targetCell = pair.Key.ὯὦὢὨὣὣὤὡὧὥὩ, attacker = pair.Key.ὥὫὩὦὢὭὧὢὡὧὭ, buff = pair.Key.ὥὫὡὩὪὦὤὤὨὦὮ,
            hit = pair.Key.ὣὤὠὠὩὨὦὤὠὣὢ, value = pair.Value.ὡὬὠὮὠὤὬὣὮὢὤ, critical = pair.Value.ὣὣὢὪὧὠὬὠὨὣὥ,
            heal = pair.Value.ὥὥὠὤὨὨὩὢὭὫὪ, extraHeal = pair.Value.ὧὧὢὠὭὥὪὣὪὥὤ
        }).ToArray();

    private static void BeforeDamage(Unit __instance, out long __state)
    {
        long hp = 0;
        if (current != null) Observe(() => hp = __instance.ὭὮὪὦὩὥὯὡὯὫὭ());
        __state = hp;
    }

    private static void AfterDamage(Unit __instance, ὣὧὢὮὡὨὦὮὬὥὥ __0, long __state) => Observe(() =>
    {
        if (current == null) return;
        Write("damage", new { phase = calculating ? "logic" : "display",
            action = calculating ? current.ὠὧὨὡὠὡὢὮὦὧὫ.ὠὮὭὠὦὤὬὬὮὨὯ.ὯὫὠὥὩὢὭὬὢὭὥ : current.GetActionIndex(),
            actor = __0.ὪὠὯὯὣὧὡὭὢὫὢ?.ὪὦὮὢὢὯὡὭὤὪὭ, target = __instance.ὪὦὮὢὢὯὡὭὤὪὭ, value = __0.ὭὡὨὨὠὤὯὪὮὦὯ,
            critical = __0.ὠὥὦὫὭὯὢὤὨὯὨ, before = __state, after = __instance.ὭὮὪὦὩὥὯὡὯὫὭ() });
    });

    private static void End() => Observe(() =>
    {
        if (current == null) return;
        Write("displayed", new { board = BattleSnapshot.Board(current, false),
            remaining = current.IsActiveBattleMachine() ? Events(current.ὠὧὨὡὠὡὢὮὦὧὫ) : null });
        current = null;
    });
}
#endif
