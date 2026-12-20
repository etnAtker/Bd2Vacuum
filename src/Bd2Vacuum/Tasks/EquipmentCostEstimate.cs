namespace Bd2Vacuum;

public sealed record EquipmentMaterialEstimate(int Type, int Id, string Name, double Expected, long Quantile);
public sealed record EquipmentCostEstimate(double ExpectedCrafts, long CraftsQuantile, double SingleExpectedCrafts, double ExpectedBatches, long BatchesQuantile,
    IReadOnlyList<EquipmentMaterialEstimate> Materials)
{
    public double ExtraCraftPercent => SingleExpectedCrafts > 0 ? Math.Max(0, ExpectedCrafts / SingleExpectedCrafts - 1) * 100 : 0;
    public double ReducedBatchPercent => SingleExpectedCrafts > 0 ? Math.Max(0, 1 - ExpectedBatches / SingleExpectedCrafts) * 100 : 0;
}

public static class EquipmentCostEstimator
{
    private const int SampleCount = 32768;

    public static double ExpectedCrafts(int missingQualities) => EquipmentBatchPolicy.ExpectedSingleItems(missingQualities);

    public static EquipmentCostEstimate Estimate(EquipmentCollectionPlan plan, EquipmentBatchPolicy batchPolicy, int percentile = 90,
        CancellationToken token = default)
    {
        if (percentile is < 1 or > 99) throw new ArgumentOutOfRangeException(nameof(percentile));
        var resources = plan.CandidateRecipes.SelectMany(recipe => recipe.Materials)
            .GroupBy(material => (material.Type, material.Id)).Select(group => group.First())
            .OrderBy(material => material.Type).ThenBy(material => material.Id).ToArray();
        var keys = resources.Select(material => (material.Type, material.Id)).Append((12, 0)).ToArray();
        var expected = new double[keys.Length];
        var samples = keys.Select(_ => new long[SampleCount]).ToArray();
        var totalSamples = new long[SampleCount];
        var totalBatchSamples = new long[SampleCount];
        var totalExpected = 0d;
        var singleExpected = 0d; var expectedBatches = 0d;
        var random = new Random(20261210);
        var quantiles = Enumerable.Range(0, SampleCount).Select(index => (index + 0.5) / SampleCount).ToArray();
        foreach (var recipe in plan.CandidateRecipes.OrderBy(recipe => recipe.Id))
        {
            var mask = EquipmentCollectionPlanner.MissingQualities(plan, recipe);
            var count = batchPolicy.ExpectedItems(mask);
            totalExpected += count;
            singleExpected += ExpectedCrafts(mask); expectedBatches += batchPolicy.ExpectedBatches(mask);
            var costs = keys.Select(key => key == (12, 0) ? recipe.CatalystCost.GetValueOrDefault() :
                recipe.Materials.Where(material => (material.Type, material.Id) == key).Sum(material => material.Required)).ToArray();
            for (var resource = 0; resource < costs.Length; resource++) expected[resource] += count * costs[resource];
            var distribution = batchPolicy.Distribution(mask);
            var batchDistribution = batchPolicy.BatchDistribution(mask);
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < quantiles.Length - 1; i++)
            {
                int other = random.Next(i, quantiles.Length);
                (quantiles[i], quantiles[other]) = (quantiles[other], quantiles[i]);
            }
            for (var sample = 0; sample < SampleCount; sample++)
            {
                var index = Array.BinarySearch(distribution, quantiles[sample]);
                var crafts = index < 0 ? ~index : index;
                totalSamples[sample] += crafts;
                var batchIndex = Array.BinarySearch(batchDistribution, quantiles[sample]);
                totalBatchSamples[sample] += batchIndex < 0 ? ~batchIndex : batchIndex;
                for (var resource = 0; resource < costs.Length; resource++)
                    samples[resource][sample] += (long)crafts * costs[resource];
            }
        }
        var estimates = new List<EquipmentMaterialEstimate>();
        for (var index = 0; index < keys.Length; index++)
        {
            if (index == resources.Length && plan.CandidateRecipes.Any(recipe => !recipe.CatalystCost.HasValue)) continue;
            estimates.Add(new(keys[index].Item1, keys[index].Item2,
                index == resources.Length ? "天赋药" : resources[index].Name, expected[index], Quantile(samples[index], percentile)));
        }
        return new(totalExpected, Quantile(totalSamples, percentile), singleExpected, expectedBatches, Quantile(totalBatchSamples, percentile), estimates);
    }

    private static long Quantile(long[] values, int percentile)
    {
        Array.Sort(values);
        return values[(int)Math.Ceiling(values.Length * percentile / 100d) - 1];
    }

}
