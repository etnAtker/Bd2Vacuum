using System;
using System.Linq;
using Bd2Vacuum.Protocol;
using UnityEngine;
using ShopTab = ὥὨὤὬὠὨὤὦὯὧὥ.ὫὠὬὦὣὥὯὦὩὡὪ;

namespace Bd2Vacuum.GameProbe;

internal sealed partial class GameReader
{
    private FishingSaleState ReadFishingSale()
    {
        var fish = ὣὪὯὪὦὧὣὥὩὭὢ.ὭὬὠὥὣὥὭὬὢὫὯ();
        var shop = Visible<AvatarFishingShopUI>();
        var sale = new FishingSaleState
        {
            Locked = fish.Count(item => item.IsLock),
            InventoryOpen = Visible<AvatarFishingInventoryManageUI>() != null,
            ShopOpen = shop != null,
            ConfirmOpen = Visible<AvatarFishingSellConfirmPopupUI>() != null
        };
        if (shop == null || sale.InventoryOpen) return sale;
        sale.SellTab = shop.ὢὨὭὣὦὡὨὧὥὥὣ == ShopTab.Sell && !shop.ὣὩὢὦὩὥὥὪὪὥὯ;
        sale.Batch = shop.ὩὨὫὯὦὫὯὬὠὨὯ;
        if (!sale.SellTab || !sale.Batch) return sale;
        // 由游戏的“一键出售 → 全选”决定可售范围，只读全选状态和实际勾选数。
        sale.AllSelected = shop.ὯὫὯὬὤὦὠὣὦὦὧ;
        sale.Selected = shop.ὫὬὩὩὢὠὬὤὬὤὣ.Count(shop.HasSellItem);
        return sale;
    }

    // 仅在钓鱼待机观测中附带当前页面的控件，避免向不支持卖鱼的探针订阅未知目标。
    private void ObserveFishingSale(Observation state, FishingSaleState sale)
    {
        void Add(string id) => ObserveTarget(state, id, ResolveFishingSale(id));
        if (sale.ConfirmOpen) Add("fishing.sale.confirm");
        else if (!sale.ShopOpen) Add("fishing.sale.open");
        else if (sale.Batch)
        {
            Add("fishing.sale.all");
            Add("fishing.sale.review");
        }
        else
        {
            Add("fishing.sale.batch");
            Add("fishing.sale.close");
        }
    }

    private GameObject? ResolveFishingSale(string id)
    {
        if (id == "fishing.sale.open")
            return Visible<FishingGameFieldDefaultUI>() is { } field ? Field(field, "_goBtnShop") as GameObject : null;
        if (id == "fishing.sale.confirm")
            return Visible<AvatarFishingSellConfirmPopupUI>() is { } popup ? Field(popup, "_objBtnConfirm") as GameObject : null;
        var shop = Visible<AvatarFishingShopUI>();
        if (shop == null) return null;
        if (id == "fishing.sale.close")
        {
            var back = Field(shop, "_objBackButton") as GameObject;
            return IsVisible(back) ? back : Field(shop, "_objSubBackButton") as GameObject;
        }
        var name = id switch
        {
            "fishing.sale.batch" => "_objBtnItemBatchSell",
            "fishing.sale.all" => "_objBtnSelectAll",
            "fishing.sale.review" => "_objBtnBatchConfirm",
            _ => throw new InvalidOperationException("未知商店控件：" + id)
        };
        return Field(shop, name) as GameObject;
    }

    private bool FishingSaleReady(string id, InputCommand? command)
    {
        // 背包与钓场商店共用确认窗口，只允许在商店出售页提交。
        if (Visible<AvatarFishingInventoryManageUI>() != null) return false;
        var sale = ReadFishingSale();
        if (id == "fishing.sale.open")
            return !sale.ShopOpen && !sale.ConfirmOpen && Visible<FishingGameFieldDefaultUI>() is { } ui && !ui.IsOnMainChatInput();
        if (!sale.SellTab) return false;
        var count = ὣὪὯὪὦὧὣὥὩὭὢ.ὭὬὠὥὣὥὭὬὢὫὯ().Count;
        if (id == "fishing.sale.confirm")
            return sale.ConfirmOpen && sale.ReadyToSell(count) && (command == null || command.SellCount == sale.Selected) &&
                Visible<AvatarFishingSellConfirmPopupUI>()?.CanCloseUI() == true;
        if (sale.ConfirmOpen) return false;
        return id switch
        {
            "fishing.sale.batch" => !sale.Batch,
            "fishing.sale.all" => sale.Batch && !sale.AllSelected && sale.Selected == 0,
            "fishing.sale.review" => sale.ReadyToSell(count),
            "fishing.sale.close" => !sale.Batch && Visible<AvatarFishingShopUI>()?.CanCloseUI() == true,
            _ => false
        };
    }
}
