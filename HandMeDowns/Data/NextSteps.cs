using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum StepKind
{
    Quest,
    Buy,
    Market,
    Gather,
    Fish,
    Farm,
    Craft,
}

/// <summary>One thing to do now, and where to do it.</summary>
public sealed record NextAction(StepKind Kind, string Title, string Detail)
{
    public PlaceInfo? Place { get; init; }
    public JobInfo? Job { get; init; }

    /// <summary>Items to buy or farm, with how many are still missing.</summary>
    public IReadOnlyList<(uint ItemId, int Amount)> Items { get; init; } = Array.Empty<(uint, int)>();

    /// <summary>Opens the crafting log here.</summary>
    public uint RecipeId { get; init; }

    /// <summary>Opens the gathering log here.</summary>
    public uint GatherItemId { get; init; }
}

/// <summary>
/// Turns the current stage into an ordered to-do list from what the player holds right now:
/// quests that are ready, then shopping, gathering and crafting.
/// </summary>
public sealed class NextSteps
{
    public const uint MeldingQuest = 66175;

    private readonly GameData data;
    private readonly RoadmapStage stage;
    private readonly QuestProgress progress;
    private readonly Func<uint, int> level;
    private readonly Func<uint, int> count;
    private readonly IReadOnlyList<CombatJob> fighters;
    private readonly uint here;

    public NextSteps(GameData data, RoadmapStage stage, QuestProgress progress, Func<uint, int> level, Func<uint, int> count, IReadOnlyList<CombatJob>? fighters = null, uint here = 0)
    {
        this.data = data;
        this.stage = stage;
        this.progress = progress;
        this.level = level;
        this.count = count;
        this.fighters = fighters ?? Array.Empty<CombatJob>();
        this.here = here;
    }

    public List<NextAction> Build() =>
        this.Unlocks()
            .Concat(this.ReadyQuests())
            .Concat(this.Shopping())
            .Concat(this.Gathering())
            .Concat(this.Farming())
            .Concat(this.Crafting())
            .Concat(this.TopUps())
            .ToList();

    private NextAction QuestAction(string title, string detail, uint questId, JobInfo? job)
    {
        var node = this.data.Quests[questId];
        var place = this.data.QuestPlace(node);
        var who = this.data.NpcNames.GetValueOrDefault(node.IssuerId, "the quest giver");
        return new NextAction(StepKind.Quest, title, $"Talk to {who}{(place != null ? $" in {place.Zone} ({place.MapX:0.0}, {place.MapY:0.0})" : string.Empty)}. {detail}".TrimEnd()) { Place = place, Job = job };
    }

    private IEnumerable<NextAction> Unlocks()
    {
        foreach (var job in this.stage.Crafters.Select(c => c.Job).Concat(this.stage.Gatherers.Select(g => g.Job)))
        {
            if (this.level(job.ClassJobId) > 0)
                continue;
            var first = this.data.ProfessionQuests.FirstOrDefault(q => q.ClassJobId == job.ClassJobId && !this.progress.IsDone(q.QuestId));
            if (first != null && this.progress.NextFor(first.QuestId) is { } next)
                yield return this.QuestAction($"Unlock {job.Name}: \"{next.Quest.Name}\"", "This starts the profession. Equip the tool you're given to switch to it.", next.Quest.QuestId, job);
        }

        var needsMelding = this.stage.Quests.Any(q => q.Job.Kind == JobKind.Crafter && q.Quest.Level == 20 && this.level(q.Job.ClassJobId) >= 19);
        if (needsMelding && this.progress.NextFor(MeldingQuest) is { } meld)
            yield return this.QuestAction($"Unlock materia melding: \"{meld.Quest.Name}\"", "The level 20 crafter quests need an item with materia in it.", meld.Quest.QuestId, null);
    }

    private IEnumerable<NextAction> ReadyQuests()
    {
        // Items are shared between quests, so count what earlier quests will use up.
        var used = new Dictionary<uint, int>();
        var waiting = new HashSet<uint>();
        foreach (var step in this.stage.Quests)
        {
            var quest = step.Quest;
            if (waiting.Contains(step.Job.ClassJobId) || this.progress.IsDone(quest.QuestId))
                continue;
            var carried = quest.Items.Where(i => i.Source != QuestItemSource.DuringQuest).ToList();
            if (this.level(step.Job.ClassJobId) < Math.Max(1, quest.Level) ||
                carried.Any(i => this.count(i.ItemId) - used.GetValueOrDefault(i.ItemId) < i.Amount))
            {
                waiting.Add(step.Job.ClassJobId); // later quests of this job need this one first
                continue;
            }

            foreach (var i in carried)
                used[i.ItemId] = used.GetValueOrDefault(i.ItemId) + i.Amount;

            var bring = carried.Count > 0 ? $"Bring {string.Join(", ", carried.Select(i => $"{i.Amount} {this.data.ItemName(i.ItemId)}"))}. " : string.Empty;
            var during = quest.Items.Count > carried.Count ? "The remaining items are handed out or found during the quest. " : string.Empty;
            var advice = carried.Count > 0 ? QuestHandIns.Advice(step.Job.Kind, quest.Level) : null;
            yield return this.QuestAction(
                $"{step.Job.Name} quest (level {quest.Level}): \"{quest.Name}\"",
                $"{bring}{during}{(quest.Exp > 0 ? $"Pays {quest.Exp:N0} EXP. " : string.Empty)}Be on {step.Job.Name} when you accept and finish it. {advice}",
                quest.QuestId,
                step.Job);
        }
    }

    private int StillNeeded(MaterialNeed m) => Math.Max(0, m.Needed - this.count(m.ItemId));

    private string Listing(IEnumerable<(uint ItemId, int Amount)> items) =>
        string.Join(", ", items.Select(i => $"{i.Amount} {this.data.ItemName(i.ItemId)}"));

    private IEnumerable<NextAction> Shopping()
    {
        var vendor = this.stage.Resolved.Materials.Values
            .Where(m => m.Source == MaterialSource.Vendor)
            .Select(m => (m.ItemId, Amount: this.StillNeeded(m)));
        var (stops, unplaced) = VendorRoute.Build(this.data, vendor, this.here);
        foreach (var s in stops)
        {
            yield return new NextAction(StepKind.Buy, $"Buy from {s.Vendor.Name} in {s.Vendor.Place.Zone}", this.Listing(s.Items)) { Place = s.Vendor.Place, Items = s.Items };
        }

        if (unplaced.Count > 0)
            yield return new NextAction(StepKind.Buy, "Buy from a material supplier", $"{this.Listing(unplaced)}. Their shops have no known spot on the map. Try the material suppliers in the housing wards (Mist, the Lavender Beds, the Goblet), or buy them on the market board.") { Items = unplaced };

        var market = this.stage.Resolved.Materials.Values
            .Where(m => m.Source is MaterialSource.Market)
            .Select(m => (m.ItemId, Amount: this.StillNeeded(m)))
            .Where(m => m.Amount > 0)
            .ToList();
        if (market.Count > 0)
            yield return new NextAction(StepKind.Market, "Buy on the market board", $"{this.Listing(market)}. No open vendor sells these, and gathering or farming them isn't practical yet.") { Items = market };
    }

    private IEnumerable<NextAction> Gathering()
    {
        var requests = new List<RouteRequest>();
        foreach (var g in this.stage.Gatherers.Where(g => g.Job.Kind == JobKind.Gatherer))
        {
            var lv = this.level(g.Job.ClassJobId);
            requests.AddRange(g.Materials
                .Where(m => lv >= this.data.GatherLevel(m.ItemId) && this.StillNeeded(m) > 0)
                .Select(m => new RouteRequest(new MaterialNeed { ItemId = m.ItemId, Needed = m.Needed, Have = this.count(m.ItemId), Source = m.Source }, g.Job, lv)));
        }

        foreach (var stop in GatherRoute.Build(this.data, requests))
        {
            // One job per action, so there's one tool to equip and one flag to follow.
            foreach (var byJob in stop.Items.GroupBy(i => i.Job))
            {
                var first = byJob.First();
                yield return new NextAction(
                    StepKind.Gather,
                    $"Gather in {stop.Zone} as {byJob.Key.Name}",
                    string.Join(", ", byJob.Select(i => $"{i.Need.Remaining} {this.data.ItemName(i.Need.ItemId)} ({i.Location.MapX:0.0}, {i.Location.MapY:0.0}{TimedNote(i.Location)})")) + ".")
                {
                    Place = ToPlace(first.Location, stop.Zone),
                    Job = byJob.Key,
                    GatherItemId = first.Need.ItemId,
                };
            }
        }

        foreach (var g in this.stage.Gatherers.Where(g => g.Job.Kind == JobKind.Fisher))
        {
            foreach (var m in g.Materials.Where(m => this.StillNeeded(m) > 0 && this.level(g.Job.ClassJobId) >= this.data.GatherLevel(m.ItemId)))
            {
                var hole = this.data.Fishables[m.ItemId].OrderBy(h => h.Level).First();
                yield return new NextAction(StepKind.Fish, $"Catch {this.StillNeeded(m)} {this.data.ItemName(m.ItemId)}", $"Fish at {hole.Name} in {hole.Place.Zone} ({hole.Place.MapX:0.0}, {hole.Place.MapY:0.0}). The fishing log shows which bait works; some fish need a certain time or weather.")
                {
                    Place = hole.Place,
                    Job = g.Job,
                };
            }
        }
    }

    /// <summary>Says when a timed node is up, so the player knows whether to wait for it.</summary>
    private static string TimedNote(NodeLocation l) =>
        !l.Timed ? string.Empty : l.Spawn != null ? $", timed node: {EorzeaTime.Describe(l.Spawn)}" : ", timed node";

    private IEnumerable<NextAction> Farming()
    {
        var wanted = this.stage.ToFarm.Select(m => (m.ItemId, Amount: this.StillNeeded(m)));
        foreach (var stop in FarmRoute.Build(this.data, wanted, FarmRoute.BestLevel(this.fighters)))
        {
            var job = FarmRoute.PickJob(this.fighters, stop.Spot);
            var title = $"Farm {this.data.MonsterNames(stop.Spot)} in {stop.Spot.Place.Zone}{(job != null ? $" as {job.Info.Name}" : string.Empty)}";
            yield return new NextAction(StepKind.Farm, title, $"{this.Listing(stop.Items)}. {FarmRoute.Strategy(this.data, stop, job)}") { Place = stop.Spot.Place, Job = job?.Info, Items = stop.Items };
        }
    }

    private IEnumerable<NextAction> Crafting()
    {
        // Deepest intermediates come first in the resolved list. Reserve ingredients as we go so
        // the same materials aren't promised to two recipes.
        var used = new Dictionary<uint, int>();
        foreach (var c in this.stage.Resolved.Crafts)
        {
            var job = this.data.JobByCraftType(c.Recipe.CraftType);
            if (job == null || this.level(job.ClassJobId) < c.Recipe.Level)
                continue;
            var possible = c.Recipe.Ingredients.Min(i => (this.count(i.ItemId) - used.GetValueOrDefault(i.ItemId)) / i.Amount);
            var n = Math.Min(c.Crafts, possible);
            if (n <= 0)
                continue;
            foreach (var i in c.Recipe.Ingredients)
                used[i.ItemId] = used.GetValueOrDefault(i.ItemId) + (i.Amount * n);
            var wearers = this.stage.Gear.FirstOrDefault(g => g.Recipe?.RecipeId == c.Recipe.RecipeId)?.For;
            var purpose = wearers != null ? $"New gear for {string.Join(", ", wearers.Select(w => w.Abbreviation))}: equip it when done." : c.IsTarget ? "For EXP or a class quest." : "Used by a later craft.";
            yield return new NextAction(StepKind.Craft, $"Craft {n} x {this.data.ItemName(c.Recipe.ResultItemId)} as {job.Name}", $"Level {c.Recipe.Level} recipe. {purpose}") { Job = job, RecipeId = c.Recipe.RecipeId };
        }
    }

    private IEnumerable<NextAction> TopUps()
    {
        foreach (var g in this.stage.Gatherers)
        {
            var lv = this.level(g.Job.ClassJobId);
            if (lv <= 0 || lv >= g.Target || g.TopUp <= 0)
                continue;
            if (g.Job.Kind == JobKind.Fisher)
            {
                var hole = this.data.FishingHoles.Where(h => h.Level <= lv).OrderByDescending(h => h.Level).FirstOrDefault();
                if (hole != null)
                    yield return new NextAction(StepKind.Fish, $"Level Fisher to {g.Target} at {hole.Name}", $"Level {hole.Level} fishing hole in {hole.Place.Zone} ({hole.Place.MapX:0.0}, {hole.Place.MapY:0.0}). First catches of each fish pay extra EXP.") { Place = hole.Place, Job = g.Job };
                continue;
            }

            var ahead = g.GetAhead.Select(m => m.ItemId).Where(id => this.data.GatherLevel(id) <= lv).ToHashSet();
            var spot = this.data.Gatherables.Values
                .Where(s => s.LevelNeeded <= lv)
                .SelectMany(s => s.LocationsFor(g.Job).Where(l => !l.Timed && l.NodeLevel <= lv + GatherSource.NodeReach).Select(l => (Source: s, Location: l)))
                .OrderByDescending(x => x.Location.NodeLevel >= lv - 5 && ahead.Contains(x.Source.ItemId))
                .ThenByDescending(x => x.Location.NodeLevel)
                .ThenByDescending(x => x.Source.ItemLevel)
                .ThenBy(x => x.Source.ItemId)
                .FirstOrDefault();
            if (spot.Source == null)
                continue;
            var why = ahead.Contains(spot.Source.ItemId) ? " You'll need it in the next stage." : string.Empty;
            var zone = GatherRoute.ZoneName(spot.Location.PlaceName);
            yield return new NextAction(StepKind.Gather, $"Level {g.Job.Name} to {g.Target} in {zone}", $"Gather {this.data.ItemName(spot.Source.ItemId)} at the level {spot.Location.NodeLevel} nodes ({spot.Location.MapX:0.0}, {spot.Location.MapY:0.0}).{why}")
            {
                Place = ToPlace(spot.Location, zone),
                Job = g.Job,
                GatherItemId = spot.Source.ItemId,
            };
        }
    }

    private static PlaceInfo ToPlace(NodeLocation l, string zone) => new(zone, l.TerritoryId, l.MapId, l.WorldX, l.WorldZ, l.MapX, l.MapY);
}
