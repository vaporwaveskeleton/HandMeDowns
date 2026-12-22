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

    /// <summary>Quests the player has finished, so the plan only counts EXP that's still to be had.</summary>
    public IReadOnlySet<uint> CompletedQuests { get; init; } = new HashSet<uint>();

    public bool IncludeGear { get; init; } = true;

    /// <summary>When to farm monster drops instead of buying them.</summary>
    public FarmMode Farming { get; init; } = FarmMode.WhenNotSold;

    /// <summary>The player's highest combat level; 0 if they have none.</summary>
    public int CombatLevel { get; init; }

    /// <summary>The character's starting city and Grand Company, so quests of other cities or Grand Companies are skipped.</summary>
    public PlayerOrigin? Origin { get; init; }
}

/// <summary>A class quest to finish during a stage.</summary>
public sealed class QuestStep
{
    public required ProfessionQuest Quest { get; init; }
    public required JobInfo Job { get; init; }

    /// <summary>Hand-in items still missing when the plan was made.</summary>
    public Dictionary<uint, int> Missing { get; } = new();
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

    /// <summary>Gathers needed at each level, from StartLevel up to Target - 1.</summary>
    public Dictionary<int, int> NeededAt { get; } = new();

    /// <summary>The part of GathersNeeded that materials can cover at the levels where it is needed.</summary>
    public int GathersCovered { get; set; }

    /// <summary>Gathers the stage's own materials will take (only on-level ones count).</summary>
    public int GathersFromMaterials { get; set; }

    public int TopUp => Math.Max(0, this.GathersNeeded - this.GathersCovered);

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

    /// <summary>Class quests to hand in during this stage, lowest first.</summary>
    public List<QuestStep> Quests { get; } = new();

    public List<GearPick> Gear { get; } = new();

    /// <summary>Quest items and gear, on top of the crafts made for EXP.</summary>
    public List<ShoppingEntry> Extras { get; } = new();

    /// <summary>Class quests the player can't take yet, and the quest that opens them.</summary>
    public List<(ProfessionQuest Quest, QuestNode Blocker)> BlockedQuests { get; } = new();
    public List<string> Notes { get; } = new();

    /// <summary>Jobs already at or above this stage's target, waiting for the others.</summary>
    public List<JobInfo> Waiting { get; } = new();

    public IEnumerable<MaterialNeed> ToBuy => this.Resolved.Materials.Values
        .Where(m => m.Source is MaterialSource.Vendor or MaterialSource.Market);

    public IEnumerable<MaterialNeed> ToFarm => this.Resolved.Materials.Values
        .Where(m => m.Source == MaterialSource.Farm);

    public IEnumerable<MaterialNeed> Crystals => this.Resolved.Materials.Values
        .Where(m => m.Source == MaterialSource.Crystal);

    public List<ShoppingEntry> ToEntries() =>
        this.Extras.Concat(this.Crafters
            .SelectMany(c => c.Steps)
            .Where(s => s.Recipe != null && s.Quantity > 0)
            .Select(s => new ShoppingEntry
            {
                ItemId = s.Recipe!.ResultItemId,
                RecipeId = s.Recipe.RecipeId,
                Quantity = s.Quantity * s.Recipe.AmountResult,
                Origin = $"Roadmap stage {this.Index} (to {this.Target})",
            }))
            .ToList();
}

/// <summary>
/// Levels every selected DoH/DoL job together, lowest first, in brackets of five levels. Up to 50 the
/// class quests fall exactly on those breakpoints and each pays about a whole level; later quests are
/// folded into the bracket they fall in. Their EXP is subtracted from the grind and their hand-in items
/// are part of the stage's crafting and gathering. Each stage:
/// gear up → gather (gatherers) → craft intermediates → craft on-level recipes. Intermediates made for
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
        var jobs = o.Jobs.Select(this.data.JobById).OfType<JobInfo>().ToList();
        var bracket = Math.Clamp(o.Bracket, 1, 20);
        var goal = Math.Clamp(o.Goal, 2, this.data.MaxLevel);

        var levels = jobs.ToDictionary(j => j.ClassJobId, j => Math.Max(1, this.realLevel(j.ClassJobId)));
        var exps = jobs.ToDictionary(j => j.ClassJobId, j => this.realLevel(j.ClassJobId) > 0 ? this.realExp(j.ClassJobId) : 0);
        var progress = new QuestProgress(this.data, o.CompletedQuests, o.Origin);
        var questsPlanned = new HashSet<uint>();
        var gearPlanned = new Dictionary<uint, int>();
        var spent = new Dictionary<uint, int>();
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

            this.BuildStage(stage, jobs, levels, exps, target, index == 1, o, progress, questsPlanned, gearPlanned, spent);
            stages.Add(stage);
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
                    .Where(m => m.Source is MaterialSource.Gather or MaterialSource.Fish && this.data.GatherLevel(m.ItemId) <= g.Target)
                    .OrderByDescending(m => m.Needed)
                    .Take(4));
            }
        }

        return stages;
    }

    /// <summary>
    /// Plans the class quests a job finishes in this stage and works out how much of each level their EXP
    /// covers. A quest pays out once the job reaches its level, so its EXP is spent from there upwards;
    /// quests at the target level carry into the next stage.
    /// </summary>
    private (Dictionary<int, int> Covered, int NextLevel, int NextExp) PlanQuests(
        RoadmapStage stage, JobInfo job, int start, int expNow, int target, QuestProgress progress, HashSet<uint> planned)
    {
        var (open, blocked) = progress.Pending(job.ClassJobId, target);
        if (blocked is { } b)
            stage.BlockedQuests.Add(b);

        var rewards = new Dictionary<int, long>();
        foreach (var q in open)
        {
            var at = Math.Max(start, this.ReadyLevel(q));
            if (at > target)
                break; // belongs to the next stage, and so do the quests that follow it
            if (!planned.Add(q.QuestId))
                continue;
            stage.Quests.Add(new QuestStep { Quest = q, Job = job });
            rewards[at] = rewards.GetValueOrDefault(at) + q.Exp;
        }

        var covered = new Dictionary<int, int>();
        long bank = 0;
        for (var level = start; level < target; level++)
        {
            bank += rewards.GetValueOrDefault(level);
            var already = level == start ? expNow : 0;
            var use = (int)Math.Min(bank, Math.Max(0, this.data.ExpForLevel(level) - already));
            covered[level] = already + use;
            bank -= use;
        }

        bank += rewards.GetValueOrDefault(target);
        var next = target;
        while (this.data.ExpForLevel(next) > 0 && bank >= this.data.ExpForLevel(next))
        {
            bank -= this.data.ExpForLevel(next);
            next++;
        }

        return (covered, next, (int)bank);
    }

    /// <summary>
    /// The level at which a quest can really be finished. Some hand-ins are a level or two above their quest
    /// (Grilled Dodo is a level 11 recipe for a level 10 quest), so the EXP can't pay for the levels before that.
    /// </summary>
    private int ReadyLevel(ProfessionQuest quest)
    {
        var level = quest.Level;
        foreach (var item in quest.Items)
        {
            if (item.Source == QuestItemSource.Craft)
                level = Math.Max(level, this.HandInRecipe(item.ItemId).Level);
            else if (item.Source is QuestItemSource.Gather or QuestItemSource.Fish && !this.data.VendorsByItem.ContainsKey(item.ItemId))
                level = Math.Max(level, this.data.GatherLevel(item.ItemId));
        }

        return level;
    }

    private RecipeInfo HandInRecipe(uint itemId)
    {
        var recipes = this.data.RecipesByResult[itemId];
        return recipes.FirstOrDefault(r => r.IsOrdinary) ?? recipes[0];
    }

    /// <summary>Adds missing quest items and gear to the stage's shopping.</summary>
    private void PlanExtras(
        RoadmapStage stage,
        List<JobInfo> inStage,
        Dictionary<uint, int> levels,
        Func<uint, int> stock,
        Func<RecipeInfo, double> recipeCost,
        RoadmapOptions o,
        Dictionary<uint, int> gearPlanned)
    {
        var claimed = new Dictionary<uint, int>();
        foreach (var step in stage.Quests)
        {
            foreach (var item in step.Quest.Items.Where(i => i.Source != QuestItemSource.DuringQuest))
            {
                var free = Math.Max(0, stock(item.ItemId) - claimed.GetValueOrDefault(item.ItemId));
                claimed[item.ItemId] = claimed.GetValueOrDefault(item.ItemId) + Math.Min(free, item.Amount);
                var missing = item.Amount - free;
                if (missing > 0)
                    step.Missing[item.ItemId] = missing;
                var origin = $"Roadmap quest: {step.Quest.Name}";

                // Plain materials are always reserved, so crafts can't use up the hand-ins.
                if (item.Source != QuestItemSource.Craft)
                {
                    // The resolver subtracts what's in the bags from plain materials itself.
                    stage.Extras.Add(new ShoppingEntry { ItemId = item.ItemId, Quantity = item.Amount, AsMaterial = true, Origin = origin });
                    continue;
                }

                if (missing > 0)
                {
                    stage.Extras.Add(new ShoppingEntry
                    {
                        ItemId = item.ItemId,
                        Quantity = missing,
                        RecipeId = this.HandInRecipe(item.ItemId).RecipeId,
                        Origin = origin,
                    });
                }

                // Hand-ins already held are reserved from the bags, so they are not crafted again.
                if (free > 0)
                    stage.Extras.Add(new ShoppingEntry { ItemId = item.ItemId, Quantity = Math.Min(free, item.Amount), AsMaterial = true, Origin = origin });
            }
        }

        if (!o.IncludeGear)
            return;

        int LevelNow(uint job) => levels.TryGetValue(job, out var l) ? l : this.realLevel(job);
        var picks = new GearAdvisor(this.data).Pick(
            inStage,
            LevelNow,
            id => stock(id) + gearPlanned.GetValueOrDefault(id),
            r => this.data.JobByCraftType(r.CraftType) is { } j && LevelNow(j.ClassJobId) >= r.Level,
            recipeCost);
        foreach (var pick in picks)
        {
            stage.Gear.Add(pick);
            gearPlanned[pick.Gear.ItemId] = gearPlanned.GetValueOrDefault(pick.Gear.ItemId) + pick.Quantity;
            stage.Extras.Add(new ShoppingEntry
            {
                ItemId = pick.Gear.ItemId,
                Quantity = pick.Recipe != null ? pick.Quantity : pick.Quantity + stock(pick.Gear.ItemId),
                RecipeId = pick.Recipe?.RecipeId ?? 0,
                AsMaterial = pick.Recipe == null,
                Origin = "Roadmap gear",
            });
        }
    }

    private void BuildStage(
        RoadmapStage stage,
        List<JobInfo> jobs,
        Dictionary<uint, int> levels,
        Dictionary<uint, int> exps,
        int target,
        bool isFirst,
        RoadmapOptions o,
        QuestProgress progress,
        HashSet<uint> questsPlanned,
        Dictionary<uint, int> gearPlanned,
        Dictionary<uint, int> spent)
    {
        var inStage = jobs.Where(j => levels[j.ClassJobId] < target).ToList();

        // Gatherers left out of the roadmap still help if they're unlocked: crafters need the materials,
        // and gathering them gives the gatherer EXP as well.
        var gatherers = this.data.Jobs
            .Where(j => j.Kind != JobKind.Crafter && (levels.ContainsKey(j.ClassJobId) || this.realLevel(j.ClassJobId) > 0))
            .ToList();
        int LevelOf(JobInfo j) => levels.TryGetValue(j.ClassJobId, out var l) ? l : this.realLevel(j.ClassJobId);

        // Highest level a job will have reached by the end of this stage.
        int Projected(JobInfo j) => Math.Max(LevelOf(j), inStage.Contains(j) ? target : 0);

        bool GatherableHere(GatherSource g) =>
            gatherers.Any(j => Projected(j) >= g.LevelNeeded && g.LocationsFor(j).Any());

        bool FishableHere(uint itemId) =>
            gatherers.Any(j => j.Kind == JobKind.Fisher && Projected(j) >= this.data.GatherLevel(itemId));

        var gatherersLeveling = inStage.Any(j => j.Kind != JobKind.Crafter);

        // Recipe scoring: favour materials our gatherers collect and intermediates our crafters
        // make near this level (both give EXP to another job in the roadmap).
        double? IngredientCost(uint itemId)
        {
            if (this.data.Gatherables.TryGetValue(itemId, out var g) && !g.TimedOnly && GatherableHere(g))
                return gatherersLeveling ? 0.1 : 0.3;
            if (this.data.Fishables.ContainsKey(itemId) && FishableHere(itemId))
                return 1.5;
            if (this.data.RecipesByResult.TryGetValue(itemId, out var rs) &&
                rs.Any(r => jobs.Any(j => j.CraftType == r.CraftType && Projected(j) >= r.Level) && r.Level >= stage.From - 3))
                return 0.4;
            return null;
        }

        // Items earlier stages already take out of the bags are not there any more.
        var spentBefore = new Dictionary<uint, int>(spent);
        Func<uint, int> inv = id => Math.Max(0, this.inventory(id) - spentBefore.GetValueOrDefault(id));
        var nextState = new Dictionary<uint, (int Level, int Exp)>();
        foreach (var job in inStage)
        {
            var start = levels[job.ClassJobId];
            var real = this.realLevel(job.ClassJobId);
            var (covered, nextLevel, nextExp) = this.PlanQuests(stage, job, start, exps[job.ClassJobId], target, progress, questsPlanned);
            nextState[job.ClassJobId] = (nextLevel, nextExp);

            if (real <= 0 && isFirst)
                stage.Notes.Add($"{job.Name} isn't unlocked yet - pick up its class quest at the guild first.");

            if (job.Kind == JobKind.Crafter)
            {
                stage.Crafters.Add(new CrafterWork
                {
                    Job = job,
                    StartLevel = start,
                    Target = target,
                    Steps = this.planner.BuildCraftPlan(job, start, 0, target, IngredientCost, lv => covered[lv]),
                });
            }
            else
            {
                var work = new GathererWork { Job = job, StartLevel = start, Target = target };
                var learned = true;
                for (var lv = start; lv < target; lv++)
                {
                    var (n, l) = this.planner.ActionsForLevel(job, lv, covered[lv], this.config.DefaultGathersPerLevel, 1);
                    work.GathersNeeded += n;
                    work.NeededAt[lv] = n;
                    learned &= l;
                }

                work.GathersLearned = learned;
                stage.Gatherers.Add(work);
            }
        }

        foreach (var c in stage.Crafters)
        {
            foreach (var s in c.Steps.Where(s => s.Quantity == 0))
                s.CoveredByQuest = true;
        }

        var inOrder = stage.Quests.OrderBy(q => q.Quest.Level).ThenBy(q => q.Job.ClassJobId).ToList(); // stable: keeps each job's story order
        stage.Quests.Clear();
        stage.Quests.AddRange(inOrder);
        this.PlanExtras(stage, inStage, levels, inv, r => this.planner.Cost(r, null, IngredientCost), o, gearPlanned);

        // Jobs not levelling this stage still gather (if they're gatherers) for the crafters.
        foreach (var g in gatherers.Where(g => !inStage.Contains(g)))
            stage.Gatherers.Add(new GathererWork { Job = g, StartLevel = LevelOf(g), Target = LevelOf(g) });

        var crafters = stage.Crafters.ToDictionary(c => c.Job.ClassJobId);
        bool CanCraft(RecipeInfo r)
        {
            var j = this.data.JobByCraftType(r.CraftType);
            if (j == null)
                return false;
            var have = levels.TryGetValue(j.ClassJobId, out var lv) ? Projected(j) : this.realLevel(j.ClassJobId);
            return have >= r.Level;
        }

        var resolver = new ShoppingListResolver(this.data, inv, CanCraft);
        ResolvedList Resolve() => resolver.Resolve(stage.ToEntries(), true, true, !o.GatherVendorItems);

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
            var credit = this.Creditable(Resolve(), crafters, stage.Extras);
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
            var credit = this.Creditable(Resolve(), crafters, stage.Extras);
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
            var credit = this.Creditable(Resolve(), crafters, stage.Extras);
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
        foreach (var (id, n) in stage.Resolved.Taken)
            spent[id] = spent.GetValueOrDefault(id) + n;

        // Hand gatherable materials to a gatherer who can reach the node; otherwise buy them.
        foreach (var m in stage.Resolved.Materials.Values.Where(m => m.Source == MaterialSource.Gather))
        {
            var src = this.data.Gatherables[m.ItemId];
            var who = Gatherer(stage.Gatherers, src, false);
            if (who == null)
            {
                m.Source = m.AlsoVendor ? MaterialSource.Vendor : MaterialSource.Market;
                continue;
            }

            who.Materials.Add(m);
        }

        // Every craft needs shards or crystals, so a gatherer with an untimed node collects them too. The rest
        // (clusters only come from timed nodes) are bought, so that no craft waits for an item without a step.
        foreach (var m in stage.Resolved.Materials.Values.Where(m => m.Source == MaterialSource.Crystal && m.Remaining > 0))
        {
            var who = this.data.Gatherables.TryGetValue(m.ItemId, out var src) ? Gatherer(stage.Gatherers, src, true) : null;
            if (who == null)
            {
                m.Source = this.data.VendorsByItem.ContainsKey(m.ItemId) ? MaterialSource.Vendor : MaterialSource.Market;
                continue;
            }

            who.Materials.Add(m);
        }

        var fisher = stage.Gatherers.FirstOrDefault(g => g.Job.Kind == JobKind.Fisher);
        foreach (var m in stage.Resolved.Materials.Values.Where(m => m.Source == MaterialSource.Market || (m.Source == MaterialSource.Vendor && !this.data.VendorsByItem.ContainsKey(m.ItemId))))
        {
            if (fisher == null || !this.data.Fishables.ContainsKey(m.ItemId) || !FishableHere(m.ItemId))
                continue;
            m.Source = MaterialSource.Fish;
            fisher.Materials.Add(m);
        }

        foreach (var g in stage.Gatherers)
            this.BuyExcess(g, o);
        FarmRoute.Assign(this.data, stage.Resolved.Materials.Values, o.CombatLevel, o.Farming);

        foreach (var g in stage.Gatherers)
        {
            g.Materials.Sort((a, b) => this.data.GatherLevel(a.ItemId).CompareTo(this.data.GatherLevel(b.ItemId)));

            g.GathersFromMaterials = g.Materials.Where(m => this.GivesExp(g, m)).Sum(m => Gathers(m, o));
            g.GathersCovered = this.CoveredGathers(g, o);
        }

        stage.Gatherers.RemoveAll(g => g.Target == g.StartLevel && g.Materials.Count == 0);

        foreach (var (job, next) in nextState)
            (levels[job], exps[job]) = next;
    }

    /// <summary>
    /// The gatherer a material goes to: one who can reach its node, with untimed nodes first. With
    /// <paramref name="untimedOnly"/> only gatherers who have an untimed node for it count.
    /// </summary>
    private static GathererWork? Gatherer(IEnumerable<GathererWork> gatherers, GatherSource src, bool untimedOnly) =>
        gatherers
            .Where(g => Math.Max(g.Target, g.StartLevel) >= src.LevelNeeded && src.LocationsFor(g.Job).Any(l => !untimedOnly || !l.Timed))
            .OrderBy(g => src.LocationsFor(g.Job).Any(l => !l.Timed) ? 0 : 1)
            .ThenBy(g => g.Job.ClassJobId)
            .FirstOrDefault();

    /// <summary>
    /// Gathers the materials cover at the levels that need them. A material only counts from the level it can be
    /// gathered at, so a level 10 material cannot pay for the EXP that takes a level 9 gatherer to 10.
    /// </summary>
    private int CoveredGathers(GathererWork g, RoadmapOptions o)
    {
        var pool = 0;
        var covered = 0;
        for (var lv = g.StartLevel; lv < g.Target; lv++)
        {
            // At the start level every material that is already workable counts; after that, the ones that unlock at this level.
            pool += g.Materials
                .Where(m => this.GivesExp(g, m) && (lv == g.StartLevel ? this.data.GatherLevel(m.ItemId) <= lv : this.data.GatherLevel(m.ItemId) == lv))
                .Sum(m => Gathers(m, o));
            var cover = Math.Min(pool, g.NeededAt.GetValueOrDefault(lv));
            pool -= cover;
            covered += cover;
        }

        return covered;
    }

    /// <summary>Only nodes within 5 levels of where the gatherer starts give meaningful EXP.</summary>
    private bool GivesExp(GathererWork g, MaterialNeed m) => this.data.GatherLevel(m.ItemId) >= g.StartLevel - 5;

    private static int Gathers(MaterialNeed m, RoadmapOptions o) => (int)Math.Ceiling(m.Remaining / Math.Max(1.0, o.ItemsPerGather));

    /// <summary>
    /// Gathering what a vendor sells is only worth it while the gatherer needs the EXP. Past that,
    /// buy the cheap ones, starting with the lowest-level (least useful) nodes.
    /// </summary>
    private void BuyExcess(GathererWork g, RoadmapOptions o)
    {
        const int GilPerGatherSaved = 200;
        var covered = this.CoveredGathers(g, o);
        foreach (var m in g.Materials.Where(m => m.AlsoVendor && m.Remaining > 0 && this.data.VendorsByItem.ContainsKey(m.ItemId)).OrderBy(m => this.data.GatherLevel(m.ItemId)).ToList())
        {
            var gathers = Gathers(m, o);
            var price = (long)(this.data.Item(m.ItemId)?.VendorPrice ?? 0) * m.Remaining;
            if (price > (long)gathers * GilPerGatherSaved)
                continue;
            g.Materials.Remove(m);
            if (this.CoveredGathers(g, o) < covered)
            {
                g.Materials.Add(m); // its EXP is needed
                continue;
            }

            m.Source = MaterialSource.Vendor;
        }
    }

    /// <summary>
    /// Crafts of intermediates, quest items and gear that count toward a crafter's own plan: same level = full credit,
    /// up to 3 levels below = half credit (lower recipes give less EXP).
    /// </summary>
    private Dictionary<(uint Job, int Level), int> Creditable(ResolvedList resolved, Dictionary<uint, CrafterWork> crafters, IEnumerable<ShoppingEntry> extras)
    {
        var result = new Dictionary<(uint, int), int>();
        var made = resolved.Crafts.Where(c => c.ForOthers > 0).Select(c => (c.Recipe, c.ForOthers))
            .Concat(extras.Where(e => !e.AsMaterial).Select(e =>
            {
                var recipe = this.data.Recipes[e.RecipeId];
                return (Recipe: recipe, Crafts: (int)Math.Ceiling(e.Quantity / (double)recipe.AmountResult));
            }));
        foreach (var (recipe, crafts) in made)
        {
            var job = this.data.JobByCraftType(recipe.CraftType);
            if (job == null || !crafters.TryGetValue(job.ClassJobId, out var work))
                continue;

            var lr = recipe.Level;
            var slot = work.Steps
                .Where(s => s.Level >= lr && s.Level - lr <= 3)
                .OrderBy(s => s.Level)
                .FirstOrDefault();
            if (slot == null)
                continue;

            var weight = slot.Level == lr ? 1.0 : 0.5;
            var key = (job.ClassJobId, slot.Level);
            result[key] = result.GetValueOrDefault(key) + (int)Math.Floor(crafts * weight);
        }

        return result;
    }
}
