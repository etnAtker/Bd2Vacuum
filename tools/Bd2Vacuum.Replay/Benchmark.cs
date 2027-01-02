using System.Diagnostics;
using Bd2Vacuum.Battle;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

internal static class Benchmark
{
    internal static int Run(string path, BattleAudit? audit = null, int draws = 0, int seed = 0, int dynamicSamples = 0)
    {
        string[] files = Directory.Exists(path) ? Directory.GetFiles(path, "*.json", SearchOption.AllDirectories) : [path];
        Array.Sort(files, StringComparer.Ordinal);
        int failures = 0;
        foreach (string file in files)
        {
            string name = Directory.Exists(path) ? Path.GetRelativePath(path, file) : Path.GetFileName(file);
            var sample = audit?.Begin(name);
            try
            {
                var data = JObject.Parse(File.ReadAllText(file));
                if (data["board"] == null && (data["rules"] == null || data["blue"] == null || data["red"] == null))
                    throw new InvalidDataException("需要战斗快照或独立战斗配置");
                var raw = data["board"] ?? data;
                var slots = ((JObject)raw).Descendants().OfType<JProperty>()
                    .Where(p => p.Name is "rules" or "basic" && p.Value is JObject rules && rules["attackType"] != null)
                    .Select(p => (JObject)p.Value).ToArray();
                var coverage = (slots.Length, slots.Count(s => s.Property("immunity") == null));
                if (sample != null)
                    sample.Active = raw.SelectTokens("*.units[*].buffs[*].id").Values<int>().ToArray();
                var scenario = data["board"] == null ? new BattleScenario(data) : BattleScenario.Extract(new JObject(), data, data);
                int turn = (int?)data["turn"] ?? 1;
                var battle = data["pack"] != null && data["board"] == null
                    ? CharacterPack.Prepare(scenario) : scenario.ReadPreparation(turn).Build();
                if (sample != null) sample.Prepared = true;
                if (draws > 0 && (data["pack"] == null || data["board"] != null || turn != 1))
                    throw new InvalidDataException("多开局评测需要角色章节首回合配置");
                if (draws == 0)
                {
                    if (!Measure(name, battle, sample, coverage, dynamicSamples: dynamicSamples, group: (int?)data["group"] ?? 0)) failures++;
                    continue;
                }
                foreach (var (current, weight) in CharacterPack.Openings(battle, draws, seed))
                {
                    try
                    {
                        if (!Measure(name, current, null, coverage, weight, seed)) failures++;
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or NotSupportedException or
                        InvalidOperationException or InvalidDataException or ArgumentException)
                    {
                        failures++;
                        Console.WriteLine(JsonConvert.SerializeObject(new
                        {
                            name, actions = current.Opposing.Select(s => s.InitialAction), weight, seed, error = ex.Message
                        }));
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException or
                ArgumentException or JsonException or OperationCanceledException)
            {
                failures++;
                if (sample != null) sample.Error = ex.Message;
                else Console.WriteLine(JsonConvert.SerializeObject(new { name, error = ex.Message }));
            }
        }
        return failures == 0 && files.Length > 0 ? 0 : 1;
    }

    private static bool Measure(string name, Encounter current, BattleAudit.Sample? sample,
        (int Slots, int Missing) coverage, int? weight = null, int seed = 0, int dynamicSamples = 0, int group = 0)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stats = new SearchMetrics();
        var timer = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var trial = FormationTrials.Solve(current, timeout.Token, metrics: stats);
        timer.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (trial != null) BattleSequence.VerifyVictory(current, trial.Plan.Orders, trial.CriticalSeed);
        if (sample != null)
        {
            if (trial == null) sample.Error = "未找到胜局";
            else
            {
                sample.Settled = true;
                BattleAudit.Compare(current, trial, sample);
            }
            return trial != null;
        }
        int winningRounds = 0;
        int? wins = trial == null ? null : FormationTrials.Validate(current, trial.Plan, 512, out winningRounds);
        var operations = trial == null ? default : FormationTrials.Operations(current, trial);
        var row = JObject.FromObject(new
        {
            name, ms = timer.ElapsedMilliseconds, stats.FirstWinMs, stats.PlanMs, stats.Expansions, stats.MovementExpansions, allocated,
            rounds = trial?.Plan.Orders.Length, wins, samples = 512, winningRounds,
            knownRounds = operations.Known, moves = operations.Moves, sorts = operations.Sorts,
            immunitySlots = coverage.Slots, missingImmunity = coverage.Missing
        });
        if (dynamicSamples > 0) row["dynamic"] = JObject.FromObject(DynamicBenchmark.Run(current, trial, dynamicSamples, group));
        if (weight.HasValue)
        {
            row["actions"] = new JArray(current.Opposing.Select(s => s.InitialAction));
            row["weight"] = weight.Value;
            row["seed"] = seed;
        }
        Console.WriteLine(row.ToString(Formatting.None));
        return trial != null;
    }
}
