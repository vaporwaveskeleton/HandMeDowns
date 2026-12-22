using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public sealed record VendorStop(VendorInfo Vendor, List<(uint ItemId, int Amount)> Items);

public static class VendorRoute
{
    /// <summary>
    /// As few vendors as possible for a shopping list, staying in zones already on the route when
    /// there's a choice, then in the player's own zone, then in their region. Items nobody with a
    /// known location sells come back separately.
    /// </summary>
    /// <param name="here">The territory the player is in, 0 when not known.</param>
    public static (List<VendorStop> Stops, List<(uint ItemId, int Amount)> Unplaced) Build(GameData data, IEnumerable<(uint ItemId, int Amount)> items, uint here = 0)
    {
        var left = items.Where(i => i.Amount > 0).ToList();
        var unplaced = left.Where(i => !data.VendorsByItem.ContainsKey(i.ItemId)).ToList();
        left.RemoveAll(i => !data.VendorsByItem.ContainsKey(i.ItemId));

        // A zone with no region, or an unknown player zone, is never "near".
        var hereRegion = here != 0 ? data.TerritoryRegions.GetValueOrDefault(here) : 0;

        var stops = new List<VendorStop>();
        while (left.Count > 0)
        {
            var best = left
                .SelectMany(i => data.VendorsByItem[i.ItemId])
                .GroupBy(v => v)
                .OrderByDescending(g => g.Count())
                .ThenByDescending(g => stops.Any(s => s.Vendor.Place.TerritoryId == g.Key.Place.TerritoryId))
                .ThenByDescending(g => here != 0 && g.Key.Place.TerritoryId == here)
                .ThenByDescending(g => hereRegion != 0 && data.TerritoryRegions.GetValueOrDefault(g.Key.Place.TerritoryId) == hereRegion)
                .ThenBy(g => g.Key.Place.TerritoryId)
                .ThenBy(g => g.Key.NpcId)
                .First().Key;
            var sold = left.Where(i => data.VendorsByItem[i.ItemId].Contains(best)).ToList();
            stops.Add(new VendorStop(best, sold));
            left.RemoveAll(sold.Contains);
        }

        return (stops, unplaced);
    }
}
