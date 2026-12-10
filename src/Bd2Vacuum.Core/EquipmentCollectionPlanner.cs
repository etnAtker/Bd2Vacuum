using Bd2Vacuum.Protocol;

namespace Bd2Vacuum;

public sealed record EquipmentCollectionPlan(int Total, int Collected,
    IReadOnlyList<EquipmentCollectionEntry> Missing, IReadOnlyList<EquipmentCollectionEntry> WithoutRecipe,
    IReadOnlyList<EquipmentCraftRecipe> CandidateRecipes)
{
    public bool Complete => Total > 0 && Missing.Count == 0;
}

public static class EquipmentCollectionPlanner
{
    public static int MissingQualities(EquipmentCollectionPlan plan, EquipmentCraftRecipe recipe)
    {
        var mask = 0;
        foreach (var entry in plan.Missing.Where(entry => recipe.EquipmentIds.Contains(entry.EquipmentId)))
        {
            if (entry.Quality is < 0 or > 3) throw new InvalidOperationException("装备品质超出概率表范围");
            mask |= 1 << entry.Quality;
        }
        return mask;
    }

    public static EquipmentCollectionPlan Create(EquipmentCollectionState collection, EquipmentCraftingState crafting,
        EquipmentCollectionSettings? settings = null)
    {
        settings ??= new();
        var entries = collection.Entries.Where(entry => settings.Includes(entry.Grade, entry.Quality)).ToArray();
        var grades = entries.ToDictionary(entry => entry.EquipmentId, entry => entry.Grade);
        var missing = entries.Where(entry => !entry.Collected).ToArray();
        var missingIds = missing.Select(entry => entry.EquipmentId).ToHashSet();
        var candidates = crafting.Recipes.Where(recipe => recipe.EquipmentIds.Any(missingIds.Contains))
            .OrderBy(recipe => recipe.EquipmentIds.Where(grades.ContainsKey).Select(id => grades[id]).First() *
                (settings.Order == EquipmentCraftOrder.HighGradeFirst ? -1 : 1))
            .ThenBy(recipe => recipe.SortOrder).ThenBy(recipe => recipe.Id).ToArray();
        var craftableIds = candidates.SelectMany(recipe => recipe.EquipmentIds).ToHashSet();
        var withoutRecipe = missing.Where(entry => !craftableIds.Contains(entry.EquipmentId)).ToArray();
        return new(entries.Length, entries.Length - missing.Length, missing, withoutRecipe, candidates);
    }

    public static EquipmentCraftRecipe? ChooseRecipe(EquipmentCollectionPlan plan, EquipmentCraftingState crafting)
    {
        if (crafting.Busy || crafting.EquipmentCount >= crafting.EquipmentCapacity || crafting.TalentLevel == null) return null;
        return plan.CandidateRecipes.FirstOrDefault(recipe => recipe.TalentLevel <= crafting.TalentLevel &&
            recipe.CatalystCost.HasValue && recipe.CatalystCost.Value <= crafting.Catalyst &&
            recipe.Materials.All(material => material.Owned >= material.Required));
    }
}
