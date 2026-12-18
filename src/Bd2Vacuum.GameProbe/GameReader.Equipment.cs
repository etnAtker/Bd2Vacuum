using System;
using System.Collections.Generic;
using System.Linq;
using Bd2Vacuum.Protocol;
using gamfs;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private EquipmentPictorialBookTable[]? equipmentCollectionRows;
    private Dictionary<int, EquipmentTable>? equipmentRows;
    private EquipmentMakingTable[]? equipmentRecipeRows;
    private Dictionary<int, int[]>? recipeEquipmentIds;
    private Dictionary<int, string>? materialNames;

    private EquipmentMakingSelectLoopScrollItem[] RecipeSlots()
    {
        var select = Visible<EquipmentMakingSelectUI>();
        return select == null ? Array.Empty<EquipmentMakingSelectLoopScrollItem>() :
            select.GetComponentsInChildren<EquipmentMakingSelectLoopScrollItem>().Where(slot =>
                slot != null && slot.gameObject.activeInHierarchy && slot.ὧὥὢὪὪὯὣὥὨὠὪ is ὡὤὧὣὭὠὢὫὠὥὩ).ToArray();
    }

    private GameObject? ResolveCraft(string id)
    {
        if (id == "craft.recipes") return null;
        if (id.StartsWith("craft.recipe:", StringComparison.Ordinal) && int.TryParse(id.Substring(13), out var recipeId))
            return GameObjectOf(RecipeSlots().FirstOrDefault(slot =>
                ((ὡὤὧὣὭὠὢὫὠὥὩ)slot.ὧὥὢὪὪὯὣὥὨὠὪ).ὩὭὠὭὠὠὫὯὮὢὭ == recipeId));
        var detail = Visible<EquipmentMakingUI>();
        switch (id)
        {
            case "craft.list":
                var select = Visible<EquipmentMakingSelectUI>();
                if (select == null) return null;
                var normal = Field(select, "_scrollRect") as GameObject;
                return IsVisible(normal) ? normal : Field(select, "_scrollRectDetail") as GameObject;
            case "craft.back": return detail == null ? null : Field(detail, "_objBackButton") as GameObject;
            case "craft.make": return detail == null ? null : ((CraftButton)Field(detail, "_craftButton")!).objButtonRoot;
            case "craft.minimum":
            case "craft.plus":
            case "craft.minus":
            case "craft.ten":
                var buttonField = id switch
                {
                    "craft.minimum" => "_objMinus100Button", "craft.plus" => "_objPlusButton",
                    "craft.minus" => "_objMinusButton", _ => "_objPlus10Button"
                };
                return detail == null ? null : GameObjectOf(Field(Field(detail, "_craftMaterialSelectRoot")!, buttonField) as Component);
            case "craft.result.close": return Child(GameObjectOf(Visible<ItemGetPopupUI>()), "Button - background");
            default: throw new InvalidOperationException("未知控件：" + id);
        }
    }

    // 登录流程完成收藏请求后才进入章节，此时可以区分未获得与尚未加载。
    private static bool AccountDataReady()
    {
        var pack = Singleton<PackManager>.m_Instance;
        return pack != null && pack.m_bInitialized && Singleton<RawDataManager>.m_Instance != null &&
            ὪὮὣὫὮὮὣὩὥὯὠ.ὪὨὪὩὮὨὧὮὩὦὧ != null;
    }

    private EquipmentCollectionState ReadEquipmentCollection()
    {
        var raw = Singleton<RawDataManager>.m_Instance;
        if (equipmentCollectionRows == null)
            equipmentCollectionRows = raw.GetTableList<EquipmentPictorialBookTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON,
                "EquipmentPictorialBookTable").Where(row => row.Category == 0).ToArray();
        if (equipmentRows == null)
            equipmentRows = raw.GetTableList<EquipmentTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "EquipmentTable").ToDictionary(row => row.Id);

        var entries = new List<EquipmentCollectionEntry>();
        foreach (var row in equipmentCollectionRows)
        {
            if (ὥὠὧὣὧὬὮὢὨὢὭ.ὬὫὭὫὨὢὤὢὠὥὠ.IsCensorship(Define_DelayedVisibilityType.EquipmentPictorialBookTable, row.Id)) continue;
            var equipment = equipmentRows[row.EquipmentId];
            entries.Add(new EquipmentCollectionEntry
            {
                CollectionId = row.Id, GroupId = row.EquipmentGroupId, EquipmentId = row.EquipmentId,
                Name = ὢὦὢὥὣὭὤὩὯὬὨ.ὣὪὡὢὥὭὨὥὪὭὩ(equipment.ItemNameTextId),
                Grade = equipment.Grade, Quality = equipment.QualityType,
                Collected = ὮὬὨὮὤὣὠὩὭὢὨ.ὭὧὪὨὢὧὬὣὭὫὥ(ὮὥὥὩὭὭὦὤὠὪὩ.Equipment, row.Id)
            });
        }
        return new EquipmentCollectionState { Entries = entries.ToArray() };
    }

    private EquipmentCraftingState ReadEquipmentCrafting()
    {
        var raw = Singleton<RawDataManager>.m_Instance;
        if (materialNames == null)
            materialNames = raw.GetTableList<ResourceTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "ResourceTable")
                .ToDictionary(row => row.Id, row => ὢὦὢὥὣὭὤὩὯὬὨ.ὣὪὡὢὥὭὨὥὪὭὩ(row.ItemNameTextId));
        if (equipmentRecipeRows == null)
        {
            equipmentRecipeRows = raw.GetTableList<EquipmentMakingTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "EquipmentMakingTable").ToArray();
            var boxes = raw.GetTableList<RandomBoxTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "RandomBoxTable").ToDictionary(row => row.Id);
            var rewards = raw.GetTableList<RewardGroupTable>(ὩὠὪὧὦὤὣὯὩὨὠ.DB_COMMON, "RewardGroupTable").ToDictionary(row => row.Id);
            recipeEquipmentIds = new Dictionary<int, int[]>();
            foreach (var recipe in equipmentRecipeRows)
            {
                var reward = rewards[boxes[recipe.ResultItemId].RewardGroupId];
                recipeEquipmentIds.Add(recipe.Id, reward.ItemId.Where((id, index) =>
                    reward.ItemType[index] == (int)ὬὢὩὮὠὫὨὨὦὦὥ.Equip).ToArray());
            }
        }

        var select = Visible<EquipmentMakingSelectUI>();
        var detail = Visible<EquipmentMakingUI>();
        var owner = detail == null ? (object?)select : detail;
        var character = owner == null ? null : Field(owner, "ὨὨὩὯὣὧὩὪὥὧὫ") as CharDBInfo;
        var selected = detail == null ? null : Field(detail, "ὠὡὠὮὪὩὤὦὩὦὮ") as ὡὤὧὣὭὠὢὫὠὥὩ;
        var material = detail == null ? null : Field(detail, "_craftMaterial") as EquipmentMakingUI.EquipCraftMaterial;
        int? skillGroup = null;
        if (character != null)
        {
            var characterTable = ὠὤὫὠὪὢὭὢὯὫὬ.ὦὬὣὢὤὥὯὣὬὦὪ(character.Id);
            skillGroup = ὭὦὯὡὫὭὩὨὡὧὨ.ὣὢὫὤὬὡὡὨὠὪὮ(characterTable.TalentId).TalentSkillGroupId;
        }
        var recipes = new List<EquipmentCraftRecipe>();
        var owned = new Dictionary<(int, int), int>();
        foreach (var row in equipmentRecipeRows)
        {
            var materials = new List<EquipmentCraftMaterial>();
            for (var index = 0; index < row.MaterialItemId.Count; index++)
            {
                var key = (row.MaterialItemType[index], row.MaterialItemId[index]);
                if (!owned.TryGetValue(key, out var count))
                {
                    count = ὪὮὣὫὮὮὣὩὥὯὠ.ὥὯὯὧὪὤὥὥὯὪὬ((ὬὢὩὮὠὫὨὨὦὦὥ)key.Item1, key.Item2, ὬὧὮὧὪὡὫὩὪὨὢ.Inven);
                    owned.Add(key, count);
                }
                materials.Add(new EquipmentCraftMaterial
                {
                    Type = key.Item1, Id = key.Item2,
                    Name = key.Item1 == (int)ὬὢὩὮὠὫὨὨὦὦὥ.Resource ? materialNames![key.Item2] : $"材料 {key.Item1}:{key.Item2}",
                    Required = row.MaterialItemCount[index], Owned = count
                });
            }
            recipes.Add(new EquipmentCraftRecipe
            {
                Id = row.Id, Name = ὢὦὢὥὣὭὤὩὯὬὨ.ὤὢὮὨὠὧὦὣὡὠὬ(row.ItemNameLocalTextId),
                TalentLevel = row.TalentLevel, SortOrder = row.SortOrder,
                CatalystCost = skillGroup.HasValue
                    ? (int?)ὭὦὯὡὫὭὩὨὡὧὨ.ὥὣὧὫὬὣὠὡὥὫὪ(skillGroup.Value, row.TalentLevel).CatalystValue : null,
                EquipmentIds = recipeEquipmentIds![row.Id], Materials = materials.ToArray()
            });
        }
        return new EquipmentCraftingState
        {
            SelectVisible = select != null, DetailVisible = detail != null,
            Busy = ὮὤὥὭὫὮὨὢὥὨὡ.ὥὩὫὦὪὨὫὥὢὩὧ.ὣὨὣὯὫὬὫὢὭὮὭ ||
                (detail != null && (bool)Field(detail, "ὮὡὭὧὠὪὡὠὬὭὨ")!),
            SelectedRecipeId = selected?.ὩὭὠὭὠὠὫὯὮὢὭ, Quantity = material?.craftCount ?? 0,
            MaxQuantity = material?.MaxCraftCount ?? 0, CharacterId = character?.Id, TalentLevel = character?.TalentLevel,
            Catalyst = ὪὮὣὫὮὮὣὩὥὯὠ.ὪὨὪὩὮὨὧὮὩὦὧ.Catalyst,
            CatalystName = ὪὩὦὬὦὭὯὫὥὦὭ.ὨὠὥὠὭὮὤὤὠὡὪ(ὬὢὩὮὠὫὨὨὦὦὥ.Catalyst, 0, out _),
            EquipmentCount = ὬὪὤὧὪὩὣὪὨὬὮ.ὯὩὧὩὢὬὬὣὫὬὤ.Length,
            EquipmentCapacity = ὪὮὣὫὮὮὣὩὥὯὠ.ὪὨὪὩὮὨὧὮὩὦὧ.EquipSlot,
            ListedRecipeIds = select == null ? Array.Empty<int>() : select.EquipmentMakingDatas.Select(row => row.ὩὭὠὭὠὠὫὯὮὢὭ).ToArray(),
            Recipes = recipes.ToArray()
        };
    }
}
