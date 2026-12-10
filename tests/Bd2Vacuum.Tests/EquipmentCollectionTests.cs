using Bd2Vacuum;
using Bd2Vacuum.Protocol;

internal static class EquipmentCollectionTests
{
    public static void Run(Action<string, Action> check)
    {
        check("装备四品质独立统计，品质零也需要点亮", () =>
        {
            var collection = Collection();
            foreach (var entry in collection.Entries.Skip(1)) entry.Collected = true;
            var plan = EquipmentCollectionPlanner.Create(collection, Crafting());
            Assert(plan.Total == 4 && plan.Collected == 3 && plan.Missing.Single().Quality == 0 && !plan.Complete,
                "基础品质被忽略或三品质被误判完成");
        });
        check("装备配方通过产物 ID 匹配缺失品质", () =>
        {
            var collection = Collection();
            collection.Entries[0].Collected = true;
            var crafting = Crafting();
            crafting.Recipes = [new() { Id = 9, EquipmentIds = [100] }, crafting.Recipes[0]];
            var plan = EquipmentCollectionPlanner.Create(collection, crafting);
            Assert(plan.CandidateRecipes.Single().Id == 1 && plan.WithoutRecipe.Count == 0, "误选了仅产出已获得装备的配方");
        });
        check("重复产物保持缺口，最后品质获得后完成", () =>
        {
            var collection = Collection(); var crafting = Crafting();
            foreach (var entry in collection.Entries.Take(3)) entry.Collected = true;
            var first = EquipmentCollectionPlanner.Create(collection, crafting);
            collection.Entries[1].Collected = true;
            var repeated = EquipmentCollectionPlanner.Create(collection, crafting);
            Assert(first.Missing.Count == repeated.Missing.Count && !repeated.Complete, "重复品质提前完成收藏");
            collection.Entries[3].Collected = true;
            var completed = EquipmentCollectionPlanner.Create(collection, crafting);
            Assert(completed.Complete && completed.CandidateRecipes.Count == 0, "全部点亮后仍选择制造配方");
        });
        check("没有配方的收藏明确保留为未完成", () =>
        {
            var collection = Collection();
            var plan = EquipmentCollectionPlanner.Create(collection, new());
            Assert(plan.WithoutRecipe.Count == 4 && !plan.Complete, "无配方装备被误判完成");
            Assert(!EquipmentCollectionPlanner.Create(new(), new()).Complete, "空目录被误判为已点亮全部收藏");
        });
        check("装备配方选择核对等级、材料、催化剂和装备栏", () =>
        {
            var crafting = Crafting();
            var plan = EquipmentCollectionPlanner.Create(Collection(), crafting);
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting)?.Id == 1, "可制造配方未选中");
            crafting.Recipes[0].Materials[0].Owned = 1;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "材料不足仍制造");
            crafting.Recipes[0].Materials[0].Owned = 2; crafting.Catalyst = 0;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "催化剂不足仍制造");
            crafting.Catalyst = 10; crafting.TalentLevel = 0;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "未解锁配方仍制造");
            crafting.TalentLevel = 1; crafting.EquipmentCount = crafting.EquipmentCapacity;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "装备栏已满仍制造");
            crafting.EquipmentCount = 0; crafting.Busy = true;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "制造期间重新选择配方");
            crafting.Busy = false; crafting.Recipes[0].CatalystCost = null;
            Assert(EquipmentCollectionPlanner.ChooseRecipe(plan, crafting) == null, "催化剂消耗未知时被当作免费制造");
        });
        check("装备观测协议保留品质零、材料和配方数据", () =>
        {
            var packet = WireJson.Decode(WireJson.Encode(new() { Type = "snapshot", State = new()
            {
                EquipmentCollection = Collection(), EquipmentCrafting = Crafting()
            } }));
            Assert(packet.State!.EquipmentCollection!.Entries[0].Quality == 0 &&
                packet.State.EquipmentCrafting!.Recipes[0].EquipmentIds.Length == 4 &&
                packet.State.EquipmentCrafting.Recipes[0].Materials[0].Owned == 2, "装备观测序列化丢失信息");
        });
    }

    private static EquipmentCollectionState Collection() => new()
    {
        Entries = Enumerable.Range(0, 4).Select(quality => new EquipmentCollectionEntry
        {
            CollectionId = quality + 1, GroupId = 1, EquipmentId = 100 + quality, Grade = 1, Quality = quality
        }).ToArray()
    };

    private static EquipmentCraftingState Crafting() => new()
    {
        TalentLevel = 1, Catalyst = 10, EquipmentCapacity = 10,
        Recipes = [new() { Id = 1, TalentLevel = 1, CatalystCost = 1, EquipmentIds = [100, 101, 102, 103],
            Materials = [new() { Id = 1, Type = 8, Required = 2, Owned = 2 }] }]
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
