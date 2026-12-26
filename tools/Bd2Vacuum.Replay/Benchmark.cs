using System.Diagnostics;
using Bd2Vacuum.Battle;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bd2Vacuum.Replay;

internal static class Benchmark
{
    internal static int Run(string path, BattleAudit? audit = null)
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
                if (data["gameMvid"] != null && (string?)data["gameMvid"] != BattleScenario.Mvid)
                    throw new InvalidDataException("配置版本不匹配");
                if (data["board"] == null && (data["rules"] == null || data["blue"] == null || data["red"] == null))
                    throw new InvalidDataException("需要战斗快照或独立战斗配置");
                var raw = data["board"] ?? data;
                if (sample != null)
                    sample.Active = raw.SelectTokens("*.units[*].buffs[*].id").Values<int>().ToArray();
                var scenario = data["board"] == null ? new BattleScenario(data) : BattleScenario.Extract(new JObject(), data, data);
                int turn = (int?)data["turn"] ?? 1;
                var battle = scenario.ReadPreparation(turn).Build();
                if (sample != null) sample.Prepared = true;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var stats = new SearchMetrics();
                var timer = Stopwatch.StartNew();
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                var trial = FormationTrials.Solve(battle, timeout.Token, metrics: stats);
                timer.Stop();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                if (trial == null) failures++;
                else BattleSequence.VerifyVictory(battle, trial.Plan.Orders, trial.CriticalSeed);
                if (sample != null)
                {
                    if (trial == null) sample.Error = "未找到胜局";
                    else
                    {
                        sample.Settled = true;
                        BattleAudit.Compare(battle, trial, sample);
                    }
                    continue;
                }
                int? wins = trial == null ? null : FormationTrials.Validate(battle, trial.Plan, 512);
                Console.WriteLine(JsonConvert.SerializeObject(new
                {
                    name, ms = timer.ElapsedMilliseconds, stats.FirstWinMs, stats.Expansions, allocated,
                    rounds = trial?.Plan.Orders.Length, wins, samples = 512
                }));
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
}
