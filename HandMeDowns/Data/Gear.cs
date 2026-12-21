using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum GearSlot
{
    MainHand,
    OffHand,
    Head,
    Body,
    Hands,
    Legs,
    Feet,
    Ears,
    Neck,
    Wrists,
    Ring,
}

/// <summary>Equipment with crafting or gathering stats.</summary>
public sealed record GearInfo(uint ItemId, GearSlot Slot, int LevelEquip, int ItemLevel, bool IsUnique, IReadOnlySet<uint> Jobs);

public sealed class GearPick
{
    public required GearInfo Gear { get; init; }

    /// <summary>Jobs in the stage that will wear it.</summary>
    public List<JobInfo> For { get; } = new();

    public int Quantity { get; set; } = 1;

    /// <summary>Set when one of the player's own crafters makes it; otherwise it's bought from a vendor.</summary>
    public RecipeInfo? Recipe { get; init; }

    public int ReplacesItemLevel { get; init; }
}

/// <summary>
/// Picks the gear each job should wear next. Prefers what the player can craft (those crafts give
/// EXP), shares one piece between jobs where the game allows it, and skips tiny upgrades.
/// </summary>
public sealed class GearAdvisor
{
    private const int WorthwhileGain = 4;

    private readonly GameData data;

    public GearAdvisor(GameData data) => this.data = data;

    public List<GearPick> Pick(
        IReadOnlyList<JobInfo> jobs,
        Func<uint, int> level,
        Func<uint, int> owned,
        Func<RecipeInfo, bool> canCraftNow,
        Func<RecipeInfo, double> recipeCost)
    {
        var picks = new Dictionary<uint, GearPick>();
        foreach (var family in jobs.GroupBy(j => j.Kind == JobKind.Crafter))
        {
            // One shared set for the whole family, wearable by its lowest job.
            var sharedLevel = family.Min(j => level(j.ClassJobId));
            foreach (var job in family)
            {
                foreach (var slot in Enum.GetValues<GearSlot>())
                {
                    var cap = slot is GearSlot.MainHand or GearSlot.OffHand ? level(job.ClassJobId) : sharedLevel;
                    var wearable = this.data.GearFor(job.ClassJobId, slot).Where(g => g.LevelEquip <= cap).ToList();
                    if (wearable.Count == 0)
                        continue;

                    var wanted = slot == GearSlot.Ring ? 2 : 1;
                    var current = this.data.GearFor(job.ClassJobId, slot)
                        .Where(g => g.LevelEquip <= level(job.ClassJobId))
                        .SelectMany(g => Enumerable.Repeat(g.ItemLevel, Math.Min(owned(g.ItemId), g.IsUnique ? 1 : wanted)))
                        .OrderByDescending(x => x)
                        .Take(wanted)
                        .ToList();
                    var have = current.Count == wanted ? current[^1] : 0;

                    var upgrades = wearable.Where(g => g.ItemLevel >= have + WorthwhileGain).ToList();
                    var craft = upgrades
                        .Select(g => (Gear: g, Recipe: this.Craftable(g, canCraftNow)))
                        .Where(x => x.Recipe != null)
                        .OrderByDescending(x => picks.ContainsKey(x.Gear.ItemId) && x.Gear.LevelEquip >= cap - 5)
                        .ThenByDescending(x => x.Gear.ItemLevel)
                        .ThenBy(x => recipeCost(x.Recipe!))
                        .FirstOrDefault();
                    var gear = craft.Gear ?? upgrades
                        .Where(g => this.data.VendorItems.Contains(g.ItemId))
                        .OrderByDescending(g => g.ItemLevel)
                        .ThenBy(g => this.data.Item(g.ItemId)?.VendorPrice ?? 0)
                        .FirstOrDefault();
                    if (gear == null)
                        continue;

                    if (!picks.TryGetValue(gear.ItemId, out var pick))
                    {
                        var need = gear.IsUnique ? 1 : wanted;
                        picks[gear.ItemId] = pick = new GearPick
                        {
                            Gear = gear,
                            Recipe = craft.Recipe,
                            Quantity = Math.Max(1, need - owned(gear.ItemId)),
                            ReplacesItemLevel = have,
                        };
                    }

                    pick.For.Add(job);
                }
            }
        }

        return picks.Values.OrderBy(p => p.Gear.Slot).ThenBy(p => p.Gear.ItemId).ToList();
    }

    private RecipeInfo? Craftable(GearInfo g, Func<RecipeInfo, bool> canCraftNow) =>
        this.data.RecipesByResult.TryGetValue(g.ItemId, out var list)
            ? list.FirstOrDefault(r => r.IsOrdinary && canCraftNow(r))
            : null;
}
