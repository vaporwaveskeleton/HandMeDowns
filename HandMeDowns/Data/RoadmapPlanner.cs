using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public sealed class RoadmapOptions
{
    public int Goal { get; init; }

    /// <summary>ClassJob ids to level together.</summary>
    public IReadOnlyCollection<uint> Jobs { get; init; } = Array.Empty<uint>();

    /// <summary>Stage size in levels; stages end on multiples of this (5 = gear/leve/node brackets).</summary>
    public int Bracket { get; init; } = 5;

    /// <summary>Gather materials yourself even when an NPC sells them (more gatherer EXP).</summary>
    public bool GatherVendorItems { get; init; } = true;

    /// <summary>Average items per gathering attempt, used to turn material counts into gathers.</summary>
    public double ItemsPerGather { get; init; } = 1.5;
}

public sealed class GathererWork
{
    public required JobInfo Job { get; init; }
    public int StartLevel { get; init; }
    public int Target { get; init; }
    public List<MaterialNeed> Materials { get; } = new();

    /// <summary>Gathers needed to go from StartLevel to Target.</summary>
    public int GathersNeeded { get; set; }
    public bool GathersLearned { get; set; }

    /// <summary>Gathers the stage's own materials will take (only on-level ones count).</summary>
    public int GathersFromMaterials { get; set; }

    public int TopUp => Math.Max(0, this.GathersNeeded - this.GathersFromMaterials);

    /// <summary>Materials from the next stage you can already gather - the best way to spend top-up gathers.</summary>
    public List<MaterialNeed> GetAhead { get; } = new();
}

public sealed class CrafterWork
{
    public required JobInfo Job { get; init; }
    public int StartLevel { get; init; }
    public int Target { get; init; }
    public List<PlanStep> Steps { get; init; } = new();

    public int Crafts => this.Steps.Sum(s => s.Recipe != null ? s.Quantity : 0);

    public int Credited => this.Steps.Sum(s => s.Credited);
}

public sealed class RoadmapStage
{
    public int Index { get; init; }
    public int Target { get; init; }
    public int From { get; init; }
    public List<GathererWork> Gatherers { get; } = new();
    public List<CrafterWork> Crafters { get; } = new();
    public ResolvedList Resolved { get; set; } = new();
    public List<string> Notes { get; } = new();

    /// <summary>Jobs already at or above this stage's target, waiting for the others.</summary>
    public List<JobInfo> Waiting { get; } = new();

    public IEnumerable<MaterialNeed> ToBuy => this.Resolved.Materials.Values
        .Where(m => m.Source is MaterialSource.Vendor or MaterialSource.Market);

    public IEnumerable<MaterialNeed> Crystals => this.Resolved.Materials.Values
        .Where(m => m.Source == MaterialSource.Crystal);

    public List<ShoppingEntry> ToEntries() =>
        this.Crafters
            .SelectMany(c => c.Steps)
            .Where(s => s.Recipe != null && s.Quantity > 0)
            .Select(s => new ShoppingEntry
            {
                ItemId = s.Recipe!.ResultItemId,
                RecipeId = s.Recipe.RecipeId,
                Quantity = s.Quantity * s.Recipe.AmountResult,
                Origin = $"Roadmap stage {this.Index} (to {this.Target})",
            })
            .ToList();
}

/// <summary>
/// Levels every selected DoH/DoL job together, lowest first, in brackets. Each stage:
/// gather (gatherers) → craft intermediates → craft on-level recipes. Intermediates made for
/// one crafter count toward the EXP of the crafter who makes them, and recipes are chosen to
/// use materials the selected gatherers can collect and the selected crafters can make.
/// </summary>
public sealed class RoadmapPlanner
{
    private readonly GameData data;
    private readonly LevelingPlanner planner;
    private readonly Func<uint, int> realLevel;
    private readonly Func<uint, int> realExp;
    private readonly Func<uint, int> inventory;
    private readonly Configuration config;

    public RoadmapPlanner(
        GameData data,
        LevelingPlanner planner,
        Configuration config,
        Func<uint, int> realLevel,
        Func<uint, int> realExp,
        Func<uint, int> inventory)
    {
        this.data = data;
        this.planner = planner;
        this.config = config;
        this.realLevel = realLevel;
        this.realExp = realExp;
        this.inventory = inventory;
    }

    public List<RoadmapStage> Build(RoadmapOptions o)
    {
        var jobs = o.Jobs.Select(this.data.JobById).Where(j => j is { Kind: not JobKind.Fisher }).Cast<JobInfo>().ToList();
        var bracket = Math.Clamp(o.Bracket, 1, 20);
        var goal = Math.Clamp(o.Goal, 2, this.data.MaxLevel);

        var levels = jobs.ToDictionary(j => j.ClassJobId, j => Math.Max(1, this.realLevel(j.ClassJobId)));
        var stages = new List<RoadmapStage>();

        for (var index = 1; index <= 200; index++)
        {
            var active = jobs.Where(j => levels[j.ClassJobId] < goal).ToList();
            if (active.Count == 0)
                break;

            var lowest = active.Min(j => levels[j.ClassJobId]);
            var target = Math.Min(goal, ((lowest / bracket) + 1) * bracket);
            var stage = new RoadmapStage { Index = index, Target = target, From = lowest };

            foreach (var j in jobs.Where(j => levels[j.ClassJobId] >= target))
                stage.Waiting.Add(j);

            this.BuildStage(stage, jobs, levels, target, index == 1, o);
            stages.Add(stage);

            foreach (var j in active.Where(j => levels[j.ClassJobId] < target))
                levels[j.ClassJobId] = target;
        }

        // Suggest next-stage materials as top-up gathering.
        for (var i = 0; i + 1 < stages.Count; i++)
        {
            foreach (var g in stages[i].Gatherers)
            {
                var next = stages[i + 1].Gatherers.FirstOrDefault(n => n.Job.ClassJobId == g.Job.ClassJobId);
                if (next == null)
                    continue;
                g.GetAhead.AddRange(next.Materials
                    .Where(m => this.data.Gatherables.TryGetValue(m.ItemId, out var src) && src.MinNodeLevel <= g.Target)
                    .OrderByDescending(m => m.Needed)
                    .Take(4));
            }
        }

        return stages;
    }

    private void BuildStage(RoadmapStage stage, List<JobInfo> jobs, Dictionary<uint, int> levels, int target, bool isFirst, RoadmapOptions o)
    {
        var inStage = jobs.Where(j => levels[j.ClassJobId] < target).ToList();
        var gatherers = jobs.Where(j => j.Kind == JobKind.Gatherer).ToList();

        // Highest level a job will have reached by the end of this stage.
        int Projected(JobInfo j) => Math.Max(levels[j.ClassJobId], inStage.Contains(j) ? target : 0);

        bool GatherableHere(GatherSource g) =>
            gatherers.Any(j => g.GatheringTypes.Overlaps(j.GatheringTypes) && Projected(j) >= g.MinNodeLevel);

        var gatherersLeveling = inStage.Any(j => j.Kind == JobKind.Gatherer);

        // Recipe scoring: favour materials our gatherers collect and intermediates our crafters
        // make near this level (both give EXP to another job in the roadmap).
        double? IngredientCost(uint itemId)
        {
            if (this.data.Gatherables.TryGetValue(itemId, out var g) && GatherableHere(g))
                return gatherersLeveling ? 0.1 : 0.3;
            if (this.data.RecipesByResult.TryGetValue(itemId, out var rs) &&
                rs.Any(r => jobs.Any(j => j.CraftType == r.CraftType && Projected(j) >= r.Level) && r.Level >= stage.From - 3))
                return 0.4;
            return null;
        }

        foreach (var job in inStage)
        {
            var start = levels[job.ClassJobId];
            var real = this.realLevel(job.ClassJobId);
            var expNow = isFirst && real == start ? this.realExp(job.ClassJobId) : 0;

            if (real <= 0 && isFirst)
                stage.Notes.Add($"{job.Name} isn't unlocked yet - pick up its class quest at the guild first.");

            if (job.Kind == JobKind.Crafter)
            {
                stage.Crafters.Add(new CrafterWork
                {
                    Job = job,
                    StartLevel = start,
                    Target = target,
                    Steps = this.planner.BuildCraftPlan(job, start, expNow, target, IngredientCost),
                });
            }
            else
            {
                var work = new GathererWork { Job = job, StartLevel = start, Target = target };
                var learned = true;
                for (var lv = start; lv < target; lv++)
                {
                    var (n, l) = this.planner.ActionsForLevel(job, lv, lv == start ? expNow : 0, this.config.DefaultGathersPerLevel, 1);
                    work.GathersNeeded += n;
                    learned &= l;
                }

                work.GathersLearned = learned;
                stage.Gatherers.Add(work);
            }
        }

        // Jobs not levelling this stage still gather (if they're gatherers) for the crafters.
        foreach (var g in gatherers.Where(g => !inStage.Contains(g)))
            stage.Gatherers.Add(new GathererWork { Job = g, StartLevel = levels[g.ClassJobId], Target = levels[g.ClassJobId] });

        var crafters = stage.Crafters.ToDictionary(c => c.Job.ClassJobId);
        bool CanCraft(RecipeInfo r)
        {
            var j = this.data.JobByCraftType(r.CraftType);
            if (j == null)
                return false;
            var have = levels.TryGetValue(j.ClassJobId, out var lv) ? Projected(j) : this.realLevel(j.ClassJobId);
            return have >= r.Level;
        }

        Func<uint, int> inv = isFirst ? this.inventory : _ => 0;
        var resolver = new ShoppingListResolver(this.data, inv, CanCraft);
        ResolvedList Resolve() => resolver.Resolve(stage.ToEntries(), true, isFirst, !o.GatherVendorItems);

        // Credit intermediates to the crafter that makes them. Credits are circular (CRP's stools need
        // BSM's ingots, BSM's hatchets need CRP's planks), so settle on a split step by step, then
        // top up any crafter whose credit doesn't hold so nobody ends a stage short.
        var steps = stage.Crafters.SelectMany(c => c.Steps.Where(s => s.Recipe != null).Select(s => (c.Job.ClassJobId, Step: s))).ToList();
        var baseQty = steps.ToDictionary(x => x.Step, x => x.Step.Quantity);
        var qty = steps.ToDictionary(x => x.Step, x => (double)x.Step.Quantity);

        void Apply()
        {
            foreach (var (_, s) in steps)
                s.Quantity = (int)Math.Ceiling(qty[s] - 1e-9);
        }

        for (var iter = 0; iter < 10; iter++)
        {
            var credit = this.Creditable(Resolve(), crafters);
            var moved = 0.0;
            foreach (var (job, s) in steps)
            {
                var want = Math.Max(0, baseQty[s] - credit.GetValueOrDefault((job, s.Level)));
                var next = (qty[s] + want) / 2;
                moved += Math.Abs(next - qty[s]);
                qty[s] = next;
            }

            Apply();
            if (moved < 0.5)
                break;
        }

        // Final guarantee: own crafts + credit must cover the plan.
        for (var guard = 0; guard < 5; guard++)
        {
            var credit = this.Creditable(Resolve(), crafters);
            var short_ = false;
            foreach (var (job, s) in steps)
            {
                var c = credit.GetValueOrDefault((job, s.Level));
                var deficit = baseQty[s] - s.Quantity - c;
                if (deficit > 0)
                {
                    s.Quantity += deficit;
                    short_ = true;
                }

                s.Credited = Math.Max(0, baseQty[s] - s.Quantity);
            }

            if (!short_)
                break;
        }

        // Rounding up leaves slack: drop single crafts while every level stays covered.
        bool Covered()
        {
            var credit = this.Creditable(Resolve(), crafters);
            return steps.All(x => x.Step.Quantity + credit.GetValueOrDefault((x.Item1, x.Step.Level)) >= baseQty[x.Step]);
        }

        foreach (var (_, s) in steps.OrderByDescending(x => x.Step.Level))
        {
            while (s.Quantity > 0)
            {
                s.Quantity--;
                if (Covered())
                    continue;
                s.Quantity++;
                break;
            }
        }

        foreach (var (_, s) in steps)
            s.Credited = Math.Max(0, baseQty[s] - s.Quantity);

        stage.Resolved = Resolve();

        // Hand gatherable materials to a gatherer who can reach the node; otherwise buy them.
        foreach (var m in stage.Resolved.Materials.Values.Where(m => m.Source == MaterialSource.Gather))
        {
            var src = this.data.Gatherables[m.ItemId];
            var who = stage.Gatherers
                .Where(g => src.GatheringTypes.Overlaps(g.Job.GatheringTypes) && Math.Max(g.Target, g.StartLevel) >= src.MinNodeLevel)
                .OrderBy(g => g.Job.ClassJobId)
                .FirstOrDefault();
            if (who == null)
            {
                m.Source = m.AlsoVendor ? MaterialSource.Vendor : MaterialSource.Market;
                continue;
            }

            who.Materials.Add(m);
        }

        foreach (var g in stage.Gatherers)
        {
            g.Materials.Sort((a, b) => this.data.Gatherables[a.ItemId].MinNodeLevel.CompareTo(this.data.Gatherables[b.ItemId].MinNodeLevel));

            // Only nodes within 5 levels of where the gatherer starts give meaningful EXP.
            g.GathersFromMaterials = g.Materials
                .Where(m => this.data.Gatherables[m.ItemId].MinNodeLevel >= g.StartLevel - 5)
                .Sum(m => (int)Math.Ceiling(m.Remaining / Math.Max(1.0, o.ItemsPerGather)));
        }

        stage.Gatherers.RemoveAll(g => g.Target == g.StartLevel && g.Materials.Count == 0);
    }

    /// <summary>
    /// Crafts of intermediates that count toward a crafter's own plan: same level = full credit,
    /// up to 3 levels below = half credit (lower recipes give less EXP).
    /// </summary>
    private Dictionary<(uint Job, int Level), int> Creditable(ResolvedList resolved, Dictionary<uint, CrafterWork> crafters)
    {
        var result = new Dictionary<(uint, int), int>();
        foreach (var step in resolved.Crafts.Where(c => !c.IsTarget))
        {
            var job = this.data.JobByCraftType(step.Recipe.CraftType);
            if (job == null || !crafters.TryGetValue(job.ClassJobId, out var work))
                continue;

            var lr = step.Recipe.Level;
            var slot = work.Steps
                .Where(s => s.Level >= lr && s.Level - lr <= 3)
                .OrderBy(s => s.Level)
                .FirstOrDefault();
            if (slot == null)
                continue;

            var weight = slot.Level == lr ? 1.0 : 0.5;
            var key = (job.ClassJobId, slot.Level);
            result[key] = result.GetValueOrDefault(key) + (int)Math.Floor(step.Crafts * weight);
        }

        return result;
    }
}
