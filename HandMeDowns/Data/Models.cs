using System.Collections.Generic;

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
    /// <summary>A plain recipe anyone of the right level can make for EXP.</summary>
    public bool IsOrdinary => this.ExpRewarded && !this.IsExpert && !this.IsSpecialist && !this.NeedsBook && !this.NeedsQuest && this.Stars == 0;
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
    bool Timed,
    SpawnInfo? Spawn = null);

/// <summary>When a timed node appears, in Eorzean minutes after midnight.</summary>
public sealed record SpawnInfo(int[] StartMinutes, int? EndMinutes);

public sealed record AetheryteInfo(uint AetheryteId, string Name, uint TerritoryId, float MapX, float MapY);

public sealed class GatherSource
{
    public required uint ItemId { get; init; }
    public int ItemLevel { get; set; }
    public bool Hidden { get; set; }
    public HashSet<int> GatheringTypes { get; } = new();
    public List<NodeLocation> Locations { get; } = new();

    /// <summary>Lowest node level that yields the item: the level you need to gather it.</summary>
    public int MinNodeLevel { get; set; } = int.MaxValue;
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
