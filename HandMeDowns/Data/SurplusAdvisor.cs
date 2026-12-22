using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum SurplusUse
{
    Leve,
    Market,
    Vendor,
    Discard,
}

/// <param name="UnitPrice">Lowest current listing.</param>
/// <param name="SoldPerDay">Average units sold a day on the player's world.</param>
public readonly record struct MarketPrice(long UnitPrice, double SoldPerDay);

/// <param name="InBags">Spare units held now.</param>
/// <param name="Coming">Spare units this stage will still produce.</param>
/// <param name="SellNow">How many of <paramref name="InBags"/> the advice covers.</param>
/// <param name="GilNow">Gil for the units already in the bags, without what's still coming.</param>
public sealed record SurplusRow(uint ItemId, int InBags, int Coming, int SellNow, SurplusUse Use, long Gil, long GilNow, string Advice);

/// <summary>
/// Finds what the plan doesn't need and the least fussy way to turn it into gil. Only items the
/// player can craft, gather or catch are considered, and anything a later stage uses is held back.
/// </summary>
public static class SurplusAdvisor
{
    private const double MarketTax = 0.05;
    private const int DaysToSell = 7;

    /// <param name="bags">Item counts in the four main bags only, never the armoury chest.</param>
    /// <param name="owned">Item counts everywhere, used to spot gear that's still the best held.</param>
    /// <param name="reserved">Amounts to hold back for something other than the roadmap.</param>
    public static List<SurplusRow> Build(
        GameData data,
        IReadOnlyList<RoadmapStage> stages,
        IReadOnlyDictionary<uint, int> bags,
        Func<uint, int> owned,
        Func<uint, int> level,
        IReadOnlyDictionary<uint, MarketPrice> prices,
        int minListingProfit,
        int maxListings,
        IReadOnlyDictionary<uint, int>? reserved = null)
    {
        var demand = Demand(stages);
        foreach (var (id, n) in reserved ?? new Dictionary<uint, int>())
            demand[id] = demand.GetValueOrDefault(id) + n;

        var making = new Dictionary<uint, int>();
        if (stages.Count > 0)
        {
            foreach (var c in stages[0].Resolved.Crafts)
                making[c.Recipe.ResultItemId] = making.GetValueOrDefault(c.Recipe.ResultItemId) + (c.Crafts * c.Recipe.AmountResult);
        }

        var rows = new List<SurplusRow>();
        foreach (var id in bags.Keys.Union(making.Keys))
        {
            var item = data.Item(id);
            if (item == null || item.IsCrystal || !IsOurs(data, id))
                continue;

            var have = bags.GetValueOrDefault(id);
            var keep = demand.GetValueOrDefault(id) + GearToKeep(data, id, owned, level);
            var spare = Math.Max(0, have - keep);
            var coming = Math.Max(0, have + making.GetValueOrDefault(id) - keep) - spare;
            if (spare + coming <= 0)
                continue;
            rows.Add(Advise(data, item, spare, coming, level, prices, minListingProfit));
        }

        // Listing takes retainer slots and time: keep only the best few, vendor the rest.
        var listings = rows.Where(r => r.Use == SurplusUse.Market).OrderByDescending(r => r.Gil).Skip(Math.Max(0, maxListings)).Select(r => r.ItemId).ToHashSet();
        return rows
            .Select(r => listings.Contains(r.ItemId) ? VendorOrDiscard(data.Item(r.ItemId)!, r.InBags, r.Coming) : r)
            .OrderBy(r => r.Use)
            .ThenByDescending(r => r.Gil)
            .ToList();
    }

    /// <summary>Everything the whole roadmap consumes, whether or not it's already in the bags.</summary>
    private static Dictionary<uint, int> Demand(IReadOnlyList<RoadmapStage> stages)
    {
        var demand = new Dictionary<uint, int>();
        void Need(uint id, int n) => demand[id] = demand.GetValueOrDefault(id) + n;
        foreach (var stage in stages)
        {
            foreach (var c in stage.Resolved.Crafts)
            {
                foreach (var i in c.Recipe.Ingredients)
                    Need(i.ItemId, i.Amount * c.Crafts);
            }

            foreach (var i in stage.Quests.SelectMany(q => q.Quest.Items))
                Need(i.ItemId, i.Amount);
            foreach (var g in stage.Gear)
                Need(g.Gear.ItemId, g.Quantity);
        }

        return demand;
    }

    private static bool IsOurs(GameData data, uint id) =>
        data.Gatherables.ContainsKey(id) || data.Fishables.ContainsKey(id) ||
        (data.RecipesByResult.TryGetValue(id, out var r) && r.Any(x => x.IsOrdinary));

    private static int GearToKeep(GameData data, uint id, Func<uint, int> owned, Func<uint, int> level)
    {
        if (data.GearById(id) is not { } gear)
            return 0;
        foreach (var job in gear.Jobs)
        {
            var lv = level(job);
            if (lv <= 0)
                continue;
            var better = gear.LevelEquip <= lv && data.GearFor(job, gear.Slot).Any(g => g.ItemLevel > gear.ItemLevel && g.LevelEquip <= lv && owned(g.ItemId) > 0);
            if (!better)
                return gear.Slot == GearSlot.Ring && !gear.IsUnique ? 2 : 1;
        }

        return 0;
    }

    private static SurplusRow Advise(GameData data, ItemInfo item, int spare, int coming, Func<uint, int> level, IReadOnlyDictionary<uint, MarketPrice> prices, int minListingProfit)
    {
        var total = spare + coming;

        // A leve pays gil and EXP for something already made, so it beats any sale.
        foreach (var leve in data.Leves)
        {
            var turnIn = leve.TurnIns.FirstOrDefault(t => t.ItemId == item.ItemId);
            if (turnIn.Amount == 0 || total < turnIn.Amount || leve.TurnIns.Count > 1)
                continue;
            var job = data.Jobs.FirstOrDefault(j => j.ClassJobCategoryId == leve.ClassJobCategoryId);
            var lv = job != null ? level(job.ClassJobId) : 0;
            if (job == null || lv < leve.Level || lv > leve.Level + 9)
                continue;
            // The leve only pays out once the bags hold the turn-in amount.
            return new SurplusRow(item.ItemId, spare, coming, Math.Min(spare, turnIn.Amount * (leve.Repeats + 1)), SurplusUse.Leve, leve.GilReward, spare >= turnIn.Amount ? leve.GilReward : 0,
                $"Hand in {turnIn.Amount} for the {job.Abbreviation} levequest \"{leve.Name}\" ({leve.IssuedAt}): EXP and about {leve.GilReward:N0} gil.");
        }

        if (item.IsMarketable && prices.TryGetValue(item.ItemId, out var price) && price.UnitPrice > 0)
        {
            var sellable = Math.Min(total, (int)Math.Ceiling(price.SoldPerDay * DaysToSell));
            var gil = (long)(price.UnitPrice * sellable * (1 - MarketTax));
            if (sellable > 0 && gil - ((long)item.SellPrice * sellable) >= minListingProfit)
            {
                // Only the units in the bags can be listed now; the rest are listed once they're made.
                var sellNow = Math.Min(spare, sellable);
                var gilNow = (long)(price.UnitPrice * sellNow * (1 - MarketTax));
                var rest = total > sellable ? $" That's about a week of sales, so vendor the other {total - sellable}." : string.Empty;
                var advice = sellNow == sellable
                    ? $"List {sellable} on the market board at about {price.UnitPrice:N0} each, for about {gil:N0} gil after tax.{rest}"
                    : sellNow == 0
                        ? $"List {sellable} on the market board once they're made, at about {price.UnitPrice:N0} each, for about {gil:N0} gil after tax.{rest}"
                        : $"List {sellNow} on the market board now, at about {price.UnitPrice:N0} each, and the other {sellable - sellNow} once they're made. About {gilNow:N0} gil now, {gil:N0} in all, after tax.{rest}";
                return new SurplusRow(item.ItemId, spare, coming, sellNow, SurplusUse.Market, gil, gilNow, advice);
            }
        }

        return VendorOrDiscard(item, spare, coming);
    }

    private static SurplusRow VendorOrDiscard(ItemInfo item, int spare, int coming)
    {
        var total = spare + coming;
        return item.SellPrice > 0
            ? new SurplusRow(item.ItemId, spare, coming, spare, SurplusUse.Vendor, (long)item.SellPrice * total, (long)item.SellPrice * spare, $"Sell to any vendor for {item.SellPrice:N0} each. Listing it isn't worth the time.")
            : new SurplusRow(item.ItemId, spare, coming, spare, SurplusUse.Discard, 0, 0, "Vendors won't buy it. Desynthesise or discard it.");
    }
}
