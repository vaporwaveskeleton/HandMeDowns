using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public sealed record RouteRequest(MaterialNeed Need, JobInfo Job, int LevelCap);

public sealed class RouteItem
{
    public required MaterialNeed Need { get; init; }
    public required JobInfo Job { get; init; }
    public required NodeLocation Location { get; init; }

    /// <summary>The node is above the gatherer's level for now (unlocks later in the stage).</summary>
    public bool AboveLevel { get; init; }
}

public sealed class RouteStop
{
    public required uint TerritoryId { get; init; }
    public required string Zone { get; init; }
    public AetheryteInfo? Aetheryte { get; set; }
    public List<RouteItem> Items { get; } = new();
    public int MinLevel => this.Items.Min(i => i.Location.NodeLevel);
    public bool HasTimed => this.Items.Any(i => i.Location.Timed);
}

/// <summary>
/// Turns "gather these materials" into a short list of zone stops: as few zones as possible,
/// lowest node level first, each with the nearest aetheryte and map flags.
/// </summary>
public static class GatherRoute
{
    public static List<RouteStop> Build(GameData data, IEnumerable<RouteRequest> requests)
    {
        var options = new List<(RouteRequest Req, List<NodeLocation> Locs, bool Above)>();
        foreach (var r in requests)
        {
            if (r.Need.Remaining <= 0 || !data.Gatherables.TryGetValue(r.Need.ItemId, out var src))
                continue;

            // The nodes this gatherer should use at their level; the item is above them when it needs a higher level.
            var locs = src.BestLocations(r.Job, r.LevelCap);
            if (locs.Count == 0)
                continue;

            options.Add((r, locs, src.LevelNeeded > r.LevelCap));
        }

        // Greedy set cover: repeatedly take the zone that serves the most remaining materials.
        var stops = new Dictionary<uint, RouteStop>();
        var left = options.ToList();
        while (left.Count > 0)
        {
            var bestZone = left
                .SelectMany(o => o.Locs.Select(l => l.TerritoryId).Distinct())
                .GroupBy(t => t)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => left.Where(o => o.Locs.Any(l => l.TerritoryId == g.Key)).Min(o => o.Locs.Where(l => l.TerritoryId == g.Key).Min(l => l.NodeLevel)))
                .First().Key;

            foreach (var o in left.Where(o => o.Locs.Any(l => l.TerritoryId == bestZone)).ToList())
            {
                // Highest usable node level in that zone = most EXP.
                var loc = o.Locs.Where(l => l.TerritoryId == bestZone).OrderByDescending(l => l.NodeLevel).First();
                if (!stops.TryGetValue(bestZone, out var stop))
                {
                    stops[bestZone] = stop = new RouteStop { TerritoryId = bestZone, Zone = ZoneName(loc.PlaceName) };
                }

                stop.Items.Add(new RouteItem { Need = o.Req.Need, Job = o.Req.Job, Location = loc, AboveLevel = o.Above });
                left.Remove(o);
            }
        }

        foreach (var stop in stops.Values)
        {
            stop.Items.Sort((a, b) => a.Location.NodeLevel != b.Location.NodeLevel
                ? a.Location.NodeLevel.CompareTo(b.Location.NodeLevel)
                : string.CompareOrdinal(data.ItemName(a.Need.ItemId), data.ItemName(b.Need.ItemId)));

            // Aetheryte nearest to the middle of the stop's nodes.
            var cx = stop.Items.Average(i => i.Location.MapX);
            var cy = stop.Items.Average(i => i.Location.MapY);
            var centre = stop.Items[0].Location with { MapX = cx, MapY = cy };
            stop.Aetheryte = data.NearestAetheryte(centre)?.Aetheryte;
        }

        return stops.Values
            .OrderBy(s => s.Items.All(i => i.AboveLevel))
            .ThenBy(s => s.HasTimed)
            .ThenBy(s => s.MinLevel)
            .ThenBy(s => s.Zone)
            .ToList();
    }

    internal static string ZoneName(string label)
    {
        var i = label.IndexOf(" — ", StringComparison.Ordinal);
        return i > 0 ? label[..i] : label;
    }
}
