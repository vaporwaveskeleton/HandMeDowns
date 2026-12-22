using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum JobKind
{
    Crafter,
    Gatherer,
    Fisher,

    /// <summary>A Disciple of War or Magic, used to farm monster drops.</summary>
    Combat,
}

public sealed record JobInfo(
    uint ClassJobId,
    string Abbreviation,
    string Name,
    JobKind Kind,
    int CraftType,               // Recipe.CraftType row for crafters, -1 otherwise
    uint ClassJobCategoryId,     // single-job category used by levequests, 0 if unknown
    int[] GatheringTypes)        // GatheringType rows this gatherer can work
{
    public uint IconId => 62100 + this.ClassJobId;
}

public sealed record RecipeInfo(
    uint RecipeId,
    uint ResultItemId,
    int AmountResult,
    int CraftType,
    int Level,
    int Stars,
    bool IsExpert,
    bool IsSpecialist,
    bool NeedsBook,
    bool NeedsQuest,
    bool ExpRewarded,
    bool CanHq,
    IReadOnlyList<Ingredient> Ingredients)
{
    /// <summary>Needs a certain item equipped or a status active, as allied society quest recipes do.</summary>
    public bool NeedsSpecialGear { get; init; }

    /// <summary>
    /// Made for a quest or a custom delivery client: it uses a material that can't be traded, or makes
    /// something that can't be traded and isn't a collectable.
    /// </summary>
    public bool ForDelivery { get; init; }

    /// <summary>A plain recipe anyone of the right level can make for EXP.</summary>
    public bool IsOrdinary => this.ExpRewarded && !this.IsExpert && !this.IsSpecialist && !this.NeedsBook && !this.NeedsQuest && this.Stars == 0
        && !this.NeedsSpecialGear && !this.ForDelivery;
}

public readonly record struct Ingredient(uint ItemId, int Amount);

public sealed record ItemInfo(
    uint ItemId,
    string Name,
    uint IconId,
    uint VendorPrice,
    bool IsCrystal,
    bool IsUntradable,
    bool CanBeHq,
    uint SellPrice = 0,          // what an NPC pays for one
    bool IsMarketable = false);

public sealed record NodeLocation(
    uint TerritoryId,
    uint MapId,
    string PlaceName,
    float WorldX,
    float WorldZ,
    float MapX,
    float MapY,
    int NodeLevel,
    int GatheringType,           // 0 mining, 1 quarrying, 2 logging, 3 harvesting
    bool OpenWorld,              // false in places like the Diadem that have to be entered first
    bool Timed,
    SpawnInfo? Spawn = null);

/// <summary>When a timed node appears, in Eorzean minutes after midnight, and how long each window stays up (0 = not known).</summary>
public sealed record SpawnInfo(int[] StartMinutes, int? EndMinutes, int DurationMinutes = 0);

public sealed record AetheryteInfo(uint AetheryteId, string Name, uint TerritoryId, float MapX, float MapY);

public sealed class GatherSource
{
    /// <summary>How far above their own level a gatherer can work a node.</summary>
    public const int NodeReach = 4;

    public required uint ItemId { get; init; }
    public int ItemLevel { get; set; }
    public bool Hidden { get; set; }
    public HashSet<int> GatheringTypes { get; } = new();
    public List<NodeLocation> Locations { get; } = new();

    /// <summary>Lowest node level that yields the item.</summary>
    public int MinNodeLevel { get; set; } = int.MaxValue;

    /// <summary>The level a gatherer needs for the item: its own level when known, else the lowest node level.</summary>
    public int LevelNeeded => this.ItemLevel > 0 ? this.ItemLevel : this.MinNodeLevel;

    /// <summary>Nodes this job can work that are in the open world (not behind an entrance such as the Diadem).</summary>
    public IEnumerable<NodeLocation> LocationsFor(JobInfo job) =>
        this.Locations.Where(l => l.OpenWorld && job.GatheringTypes.Contains(l.GatheringType));

    /// <summary>
    /// The nodes a gatherer of this level should use: those within reach, or the lowest ones when none are.
    /// Untimed nodes are preferred when there are any.
    /// </summary>
    public List<NodeLocation> BestLocations(JobInfo job, int level)
    {
        var all = this.LocationsFor(job).ToList();
        if (all.Count == 0)
            return all;

        var reach = all.Where(l => l.NodeLevel <= level + NodeReach).ToList();
        if (reach.Count == 0)
        {
            var lowest = all.Min(l => l.NodeLevel);
            reach = all.Where(l => l.NodeLevel == lowest).ToList();
        }

        var untimed = reach.Where(l => !l.Timed).ToList();
        return untimed.Count > 0 ? untimed : reach;
    }

    /// <summary>True when every open-world node for the item is timed, so it is only up at certain hours.</summary>
    public bool TimedOnly => !this.Locations.Any(l => l.OpenWorld && !l.Timed);
}

/// <summary>A fishing hole. Coordinates are for its centre.</summary>
public sealed record FishingHole(string Name, int Level, PlaceInfo Place, IReadOnlyList<uint> Fish);

public sealed record VendorInfo(uint NpcId, string Name, PlaceInfo Place);

public sealed record CustomDelivery(string Name, int Level, uint QuestId);

public sealed record LeveInfo(
    uint LeveId,
    string Name,
    int Level,
    uint ClassJobCategoryId,
    string IssuedAt,
    uint ExpReward,
    uint GilReward,
    uint TerritoryId,
    uint MapId,
    float WorldX,
    float WorldZ,
    IReadOnlyList<Ingredient> TurnIns,
    int Repeats);
