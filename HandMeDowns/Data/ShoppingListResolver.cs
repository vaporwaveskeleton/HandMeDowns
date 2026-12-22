using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum MaterialSource
{
    Vendor,
    Gather,
    Crystal,
    Market,

    /// <summary>Caught by the player's own Fisher (roadmap only).</summary>
    Fish,

    /// <summary>Dropped by monsters the player's combat job can farm.</summary>
    Farm,
}

public sealed class MaterialNeed
{
    public required uint ItemId { get; init; }
    public int Needed { get; set; }
    public int Have { get; set; }
    public int Remaining => Math.Max(0, this.Needed - this.Have);
    public MaterialSource Source { get; set; }
    public bool AlsoVendor { get; set; }
    public bool AlsoGather { get; set; }

    /// <summary>Top-level items (by name) that end up using this material.</summary>
    public SortedSet<string> UsedFor { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class CraftStep
{
    public required RecipeInfo Recipe { get; init; }
    public int Crafts { get; set; }
    public int Depth { get; set; }
    public bool IsTarget { get; set; }
}

public sealed class ResolvedList
{
    public Dictionary<uint, MaterialNeed> Materials { get; } = new();

    /// <summary>Crafts in the order they should be done (deepest intermediates first).</summary>
    public List<CraftStep> Crafts { get; } = new();

    public long VendorCost => this.Materials.Values
        .Where(m => m.Source == MaterialSource.Vendor)
        .Sum(m => (long)m.Remaining * (Plugin.Data.Item(m.ItemId)?.VendorPrice ?? 0));
}

/// <summary>Turns a list of things-to-craft into raw materials, grouped by where to get them.</summary>
public sealed class ShoppingListResolver
{
    private readonly GameData data;
    private readonly Func<uint, int> inventoryCount;
    private readonly Func<RecipeInfo, bool>? canCraft;

    /// <param name="canCraft">If given, intermediates failing this check are bought instead of crafted.</param>
    public ShoppingListResolver(GameData data, Func<uint, int> inventoryCount, Func<RecipeInfo, bool>? canCraft = null)
    {
        this.data = data;
        this.inventoryCount = inventoryCount;
        this.canCraft = canCraft;
    }

    public ResolvedList Resolve(IEnumerable<ShoppingEntry> entries, bool expandIntermediates, bool useInventory, bool preferVendor)
    {
        var result = new ResolvedList();
        var crafts = new Dictionary<uint, CraftStep>();
        var available = new Dictionary<uint, int>();

        foreach (var e in entries)
        {
            if (e.Quantity <= 0)
                continue;
            if (e.AsMaterial)
            {
                this.AddMaterial(result, e.ItemId, e.Quantity, e.Origin);
                continue;
            }

            var recipe = e.RecipeId != 0 && this.data.Recipes.TryGetValue(e.RecipeId, out var r) ? r : this.PickRecipe(e.ItemId);
            var targetName = this.data.ItemName(e.ItemId);

            if (recipe == null)
            {
                this.AddMaterial(result, e.ItemId, e.Quantity, targetName);
                continue;
            }

            this.Expand(result, crafts, available, recipe, e.Quantity, 0, true, targetName, expandIntermediates, useInventory, new HashSet<uint>());
        }

        foreach (var m in result.Materials.Values)
        {
            m.Have = this.inventoryCount(m.ItemId);
            var item = this.data.Item(m.ItemId);
            m.AlsoVendor = this.data.VendorItems.Contains(m.ItemId);
            m.AlsoGather = this.data.Gatherables.ContainsKey(m.ItemId);

            if (item?.IsCrystal == true)
                m.Source = MaterialSource.Crystal;
            else if (m.AlsoVendor && (preferVendor || !m.AlsoGather))
                m.Source = MaterialSource.Vendor;
            else if (m.AlsoGather)
                m.Source = MaterialSource.Gather;
            else
                m.Source = MaterialSource.Market;
        }

        result.Crafts.AddRange(crafts.Values
            .OrderByDescending(c => c.Depth)
            .ThenBy(c => c.Recipe.CraftType)
            .ThenBy(c => c.Recipe.Level));
        return result;
    }

    public RecipeInfo? PickRecipe(uint itemId) =>
        this.data.RecipesByResult.TryGetValue(itemId, out var list) && list.Count > 0 ? list[0] : null;

    private void Expand(
        ResolvedList result,
        Dictionary<uint, CraftStep> crafts,
        Dictionary<uint, int> available,
        RecipeInfo recipe,
        int quantity,
        int depth,
        bool isTarget,
        string targetName,
        bool expandIntermediates,
        bool useInventory,
        HashSet<uint> path)
    {
        if (!path.Add(recipe.ResultItemId) || depth > 8)
        {
            this.AddMaterial(result, recipe.ResultItemId, quantity, targetName);
            return;
        }

        var craftsNeeded = (int)Math.Ceiling(quantity / (double)recipe.AmountResult);

        if (!crafts.TryGetValue(recipe.RecipeId, out var step))
            crafts[recipe.RecipeId] = step = new CraftStep { Recipe = recipe };
        step.Crafts += craftsNeeded;
        step.Depth = Math.Max(step.Depth, depth);
        step.IsTarget |= isTarget;

        foreach (var ing in recipe.Ingredients)
        {
            var need = ing.Amount * craftsNeeded;
            var sub = expandIntermediates ? this.PickRecipe(ing.ItemId) : null;
            if (sub != null && this.canCraft != null && !this.canCraft(sub))
                sub = null;
            var item = this.data.Item(ing.ItemId);

            // Crystals are never worth crafting through; everything else with a recipe can be expanded.
            if (sub == null || item?.IsCrystal == true)
            {
                this.AddMaterial(result, ing.ItemId, need, targetName);
                continue;
            }

            if (useInventory)
            {
                if (!available.TryGetValue(ing.ItemId, out var left))
                    left = this.inventoryCount(ing.ItemId);
                var used = Math.Min(left, need);
                available[ing.ItemId] = left - used;
                need -= used;
                if (need <= 0)
                    continue;
            }

            this.Expand(result, crafts, available, sub, need, depth + 1, false, targetName, expandIntermediates, useInventory, path);
        }

        path.Remove(recipe.ResultItemId);
    }

    private void AddMaterial(ResolvedList result, uint itemId, int amount, string usedFor)
    {
        if (!result.Materials.TryGetValue(itemId, out var m))
            result.Materials[itemId] = m = new MaterialNeed { ItemId = itemId };
        m.Needed += amount;
        m.UsedFor.Add(usedFor);
    }
}
