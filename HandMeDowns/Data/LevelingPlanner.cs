using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public sealed class PlanStep
{
    public required int Level { get; init; }
    public RecipeInfo? Recipe { get; set; }
    public List<RecipeInfo> Alternatives { get; init; } = new();
    public int Quantity { get; set; }
    public bool QuantityIsLearned { get; set; }

    /// <summary>Crafts at this level already covered by intermediates made for other jobs (roadmap).</summary>
    public int Credited { get; set; }

    /// <summary>Class quest EXP finishes this level, so nothing needs crafting for it.</summary>
    public bool CoveredByQuest { get; set; }
    public string Why { get; set; } = string.Empty;
}

public sealed class GatherStep
{
    public required int Level { get; init; }
    public required int NodeLevel { get; init; }
    public List<GatherSource> Items { get; init; } = new();
    public int Gathers { get; set; }
    public bool GathersIsLearned { get; set; }
}

/// <summary>Chooses what to craft or gather at each level.</summary>
public sealed class LevelingPlanner
{
    private readonly GameData data;
    private readonly ExpTracker exp;
    private readonly Configuration config;

    public LevelingPlanner(GameData data, ExpTracker exp, Configuration config)
    {
        this.data = data;
        this.exp = exp;
        this.config = config;
    }

    /// <summary>All recipes that give EXP for normal leveling at exactly this level, best first.</summary>
    public List<RecipeInfo> CandidatesAt(JobInfo job, int level, ISet<uint>? alreadyUsed = null, Func<uint, double?>? ingredientCost = null)
    {
        if (!this.data.RecipesByCraftType.TryGetValue(job.CraftType, out var all))
            return new List<RecipeInfo>();

        var usable = all.Where(r => r.IsOrdinary).ToList();

        // Exact level if available; otherwise the closest level below.
        var atLevel = usable.Where(r => r.Level == level).ToList();
        if (atLevel.Count == 0)
        {
            var best = usable.Where(r => r.Level < level).Select(r => r.Level).DefaultIfEmpty(0).Max();
            atLevel = usable.Where(r => r.Level == best && best > 0).ToList();
        }

        return atLevel
            .OrderBy(r => this.Cost(r, alreadyUsed, ingredientCost))
            .ThenBy(r => r.RecipeId)
            .ToList();
    }

    /// <summary>Lower is easier/cheaper. Explains itself via <see cref="Explain"/>.</summary>
    /// <param name="ingredientCost">Optional override per ingredient (roadmap uses it to favour synergy); null = default rule.</param>
    public double Cost(RecipeInfo r, ISet<uint>? alreadyUsed = null, Func<uint, double?>? ingredientCost = null)
    {
        double cost = 0;
        foreach (var ing in r.Ingredients)
        {
            var item = this.data.Item(ing.ItemId);
            if (item?.IsCrystal == true)
                continue;

            if (ingredientCost?.Invoke(ing.ItemId) is { } custom)
                cost += custom;
            else if (this.data.VendorsByItem.ContainsKey(ing.ItemId))
                cost += 0.2;
            else if (this.data.Gatherables.TryGetValue(ing.ItemId, out var g))
                cost += g.TimedOnly ? 4 : 1;
            else if (this.data.IsCraftable(ing.ItemId))
                cost += this.config.AllowCraftedIngredientsInPlan ? 1.5 : 6;
            else if (this.data.VendorItems.Contains(ing.ItemId))
                cost += 2; // sold, but the shop's position is unknown, so the trip is a guess
            else
                cost += 5; // drops / market board only

            if (alreadyUsed?.Contains(ing.ItemId) == true)
                cost -= 0.5; // share materials with the rest of the plan
        }

        // Things you craft now that feed later recipes are never wasted.
        if (this.IsUsedAsIngredient(r.ResultItemId))
            cost -= 0.75;

        // Can't be made yet at this recipe's own level, so only pick it when there's nothing else.
        if (this.NeedsHigherCraft(r, r.Level))
            cost += 100;

        return cost;
    }

    /// <summary>
    /// True when an ingredient has to be made by this same crafter with a recipe above the given level,
    /// such as Cedar Longbow parts that a level 50 Carpenter can only make at 51.
    /// </summary>
    private bool NeedsHigherCraft(RecipeInfo r, int level, int depth = 0) =>
        depth < 8 && r.Ingredients.Any(i =>
            !this.data.VendorsByItem.ContainsKey(i.ItemId)
            && this.data.Item(i.ItemId)?.IsCrystal != true
            && this.data.RecipesByResult.TryGetValue(i.ItemId, out var makers)
            && makers.All(m => m.CraftType == r.CraftType && (m.Level > level || this.NeedsHigherCraft(m, level, depth + 1))));

    public string Explain(RecipeInfo r)
    {
        int vendor = 0, gather = 0, crafted = 0, other = 0;
        foreach (var ing in r.Ingredients)
        {
            if (this.data.Item(ing.ItemId)?.IsCrystal == true)
                continue;
            if (this.data.VendorItems.Contains(ing.ItemId))
                vendor++;
            else if (this.data.Gatherables.ContainsKey(ing.ItemId))
                gather++;
            else if (this.data.IsCraftable(ing.ItemId))
                crafted++;
            else
                other++;
        }

        var parts = new List<string>();
        if (vendor > 0) parts.Add($"{vendor} from vendors");
        if (gather > 0) parts.Add($"{gather} gatherable");
        if (crafted > 0) parts.Add($"{crafted} crafted");
        if (other > 0) parts.Add($"{other} market/drops");
        var text = string.Join(", ", parts);
        if (this.IsUsedAsIngredient(r.ResultItemId))
            text += " · result is used in other recipes";
        return text;
    }

    /// <param name="expAlreadyAt">Optional EXP already covered at each level (quest rewards); replaces <paramref name="currentExp"/>.</param>
    public List<PlanStep> BuildCraftPlan(JobInfo job, int fromLevel, int currentExp, int toLevel, Func<uint, double?>? ingredientCost = null, Func<int, int>? expAlreadyAt = null)
    {
        var steps = new List<PlanStep>();
        var used = new HashSet<uint>();
        for (var level = Math.Max(1, fromLevel); level < toLevel; level++)
        {
            var candidates = this.CandidatesAt(job, level, used, ingredientCost);
            var pick = candidates.FirstOrDefault();
            var step = new PlanStep { Level = level, Recipe = pick, Alternatives = candidates.Take(15).ToList() };

            var expAlready = expAlreadyAt?.Invoke(level) ?? (level == fromLevel ? currentExp : 0);
            (step.Quantity, step.QuantityIsLearned) = this.ActionsForLevel(job, level, expAlready, this.config.DefaultCraftsPerLevel, pick?.AmountResult ?? 1);
            if (pick != null)
            {
                step.Why = this.Explain(pick);
                foreach (var ing in pick.Ingredients)
                    used.Add(ing.ItemId);
            }

            steps.Add(step);
        }

        return steps;
    }

    public List<GatherStep> BuildGatherPlan(JobInfo job, int fromLevel, int currentExp, int toLevel)
    {
        var steps = new List<GatherStep>();
        for (var level = Math.Max(1, fromLevel); level < toLevel; level++)
        {
            var nodeLevel = this.BestNodeLevel(job, level);
            var items = this.GatherablesAtNodeLevel(job, nodeLevel, level);
            var expAlready = level == fromLevel ? currentExp : 0;
            var (n, learned) = this.ActionsForLevel(job, level, expAlready, this.config.DefaultGathersPerLevel, 1);
            steps.Add(new GatherStep { Level = level, NodeLevel = nodeLevel, Items = items, Gathers = n, GathersIsLearned = learned });
        }

        return steps;
    }

    /// <summary>Highest regular (non-timed) node level you can work at this level.</summary>
    public int BestNodeLevel(JobInfo job, int level)
    {
        if (job.Kind == JobKind.Fisher)
            return this.data.FishingHoles.Where(h => h.Level <= level).Select(h => h.Level).DefaultIfEmpty(0).Max();

        var best = 0;
        foreach (var g in this.data.Gatherables.Values)
        {
            if (g.LevelNeeded > level)
                continue;
            foreach (var l in g.LocationsFor(job))
            {
                if (!l.Timed && l.NodeLevel <= level + GatherSource.NodeReach && l.NodeLevel > best)
                    best = l.NodeLevel;
            }
        }

        return best;
    }

    /// <summary>Items a gatherer of this level can take from untimed nodes at this node level.</summary>
    public List<GatherSource> GatherablesAtNodeLevel(JobInfo job, int nodeLevel, int level = int.MaxValue) =>
        this.data.Gatherables.Values
            .Where(g => g.LevelNeeded <= level && g.LocationsFor(job).Any(l => !l.Timed && l.NodeLevel == nodeLevel))
            .OrderByDescending(g => g.ItemLevel)
            .ThenBy(g => this.data.ItemName(g.ItemId))
            .ToList();

    /// <summary>Crafts/gathers needed to finish a level, using learned EXP if we have any.</summary>
    public (int Count, bool Learned) ActionsForLevel(JobInfo job, int level, int expAlready, int fallbackPerLevel, int yieldPerAction)
    {
        var expNeeded = this.data.ExpForLevel(level);
        var remainingFraction = expNeeded > 0 ? Math.Clamp(1.0 - (expAlready / (double)expNeeded), 0, 1) : 1.0;

        var learned = this.exp.AverageFraction(job.ClassJobId, level);
        if (learned is > 0)
            return ((int)Math.Ceiling(remainingFraction / learned.Value), true);

        return ((int)Math.Ceiling(fallbackPerLevel * remainingFraction), false);
    }

    private HashSet<uint>? ingredientIndex;

    private bool IsUsedAsIngredient(uint itemId)
    {
        this.ingredientIndex ??= this.data.Recipes.Values.SelectMany(r => r.Ingredients).Select(i => i.ItemId).ToHashSet();
        return this.ingredientIndex.Contains(itemId);
    }
}
