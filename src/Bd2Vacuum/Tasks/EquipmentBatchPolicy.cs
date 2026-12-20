namespace Bd2Vacuum;

// 四种品质的缺口用四位掩码表示；配置确定后，制造数量与统计分布一次计算完毕。
public sealed class EquipmentBatchPolicy
{
    public const int MaximumBatchSize = 10;
    private static readonly double[] Probabilities = [0.5, 0.3, 0.15, 0.05];
    private readonly int[] batchSizes = new int[16];
    private readonly double[] expectedItems = new double[16], expectedBatches = new double[16];
    private readonly double[][] distributions = new double[16][];
    private readonly double[][] batchDistributions = new double[16][];

    public EquipmentBatchPolicy(double allowedExtraPercent)
    {
        if (!double.IsFinite(allowedExtraPercent) || allowedExtraPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(allowedExtraPercent));
        distributions[0] = [1];
        batchDistributions[0] = [1];
        for (var mask = 1; mask < 16; mask++)
        {
            var stoppableItems = 0d;
            for (var batch = 1; batch <= MaximumBatchSize; batch++)
            {
                stoppableItems += 1 - CompletionProbability(mask, batch - 1);
                if (batch <= (1 + allowedExtraPercent / 100) * stoppableItems + 1e-10) batchSizes[mask] = batch;
            }
            var count = batchSizes[mask];
            var transitions = Transitions(mask, count);
            var nextItems = 0d; var nextBatches = 0d;
            for (var next = 0; next < mask; next++)
            {
                nextItems += transitions[next] * expectedItems[next];
                nextBatches += transitions[next] * expectedBatches[next];
            }
            expectedItems[mask] = (count + nextItems) / (1 - transitions[mask]);
            expectedBatches[mask] = (1 + nextBatches) / (1 - transitions[mask]);
            distributions[mask] = CreateDistribution(mask, count, transitions, distributions);
            batchDistributions[mask] = CreateDistribution(mask, 1, transitions, batchDistributions);
        }
    }

    public int BatchSize(int missingMask) => batchSizes[missingMask];
    public double ExpectedItems(int missingMask) => expectedItems[missingMask];
    public double ExpectedBatches(int missingMask) => expectedBatches[missingMask];
    internal double[] Distribution(int missingMask) => distributions[missingMask];
    internal double[] BatchDistribution(int missingMask) => batchDistributions[missingMask];

    private static double[] CreateDistribution(int mask, int step, double[] transitions, double[][] distributions)
    {
        var cdf = new List<double>();
        for (var total = 0; ; total++)
        {
            var probability = 0d;
            if (total >= step)
            {
                var previous = total - step;
                probability = transitions[mask] * cdf[previous];
                for (var next = 0; next < mask; next++)
                {
                    if (transitions[next] == 0) continue;
                    var distribution = distributions[next];
                    probability += transitions[next] * (previous < distribution.Length ? distribution[previous] : 1);
                }
            }
            cdf.Add(Math.Clamp(probability, cdf.Count == 0 ? 0 : cdf[^1], 1));
            if (probability >= 1 - 1e-12) { cdf[^1] = 1; return cdf.ToArray(); }
        }
    }

    public static double ExpectedSingleItems(int missingMask)
    {
        var expected = 0d;
        for (var subset = missingMask; subset > 0; subset = (subset - 1) & missingMask)
            expected += (BitCount(subset) % 2 == 1 ? 1 : -1) / Probability(subset);
        return expected;
    }

    private static double CompletionProbability(int mask, int items)
    {
        var cdf = 1d;
        for (var subset = mask; subset > 0; subset = (subset - 1) & mask)
            cdf += (BitCount(subset) % 2 == 0 ? 1 : -1) * Math.Pow(1 - Probability(subset), items);
        return Math.Clamp(cdf, 0, 1);
    }

    private static double[] Transitions(int mask, int batch)
    {
        var probabilities = new double[16];
        for (var remaining = 0; remaining <= mask; remaining++)
        {
            if ((remaining & ~mask) != 0) continue;
            var appeared = mask ^ remaining;
            var probability = 0d;
            for (var subset = appeared; ; subset = (subset - 1) & appeared)
            {
                probability += (BitCount(subset) % 2 == 0 ? 1 : -1) * Math.Pow(Math.Max(0, 1 - Probability(remaining | subset)), batch);
                if (subset == 0) break;
            }
            probabilities[remaining] = Math.Max(0, probability);
        }
        var total = probabilities.Sum();
        for (var index = 0; index < probabilities.Length; index++) probabilities[index] /= total;
        return probabilities;
    }

    private static int BitCount(int mask) => (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1) + ((mask >> 3) & 1);
    private static double Probability(int mask)
    {
        var probability = 0d;
        for (var quality = 0; quality < 4; quality++)
            if ((mask & 1 << quality) != 0) probability += Probabilities[quality];
        return probability;
    }
}
