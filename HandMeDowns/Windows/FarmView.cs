using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

/// <summary>Where and how to farm ingredients that monsters drop.</summary>
public sealed partial class MainWindow
{
    // In the order of FarmMode.
    private static readonly string[] FarmModeLabels = { "Farm what vendors don't sell", "Farm everything I can", "Always buy" };

    private static readonly Dictionary<string, (DateTime Expires, List<FarmStop> Stops)> FarmStopCache = new();

    private static void DrawFarmStops(string id, IEnumerable<MaterialNeed> needs)
    {
        var fighters = Plugin.Fighters();
        if (!FarmStopCache.TryGetValue(id, out var cached) || DateTime.UtcNow >= cached.Expires)
        {
            cached = (DateTime.UtcNow.AddSeconds(1), FarmRoute.Build(Data, needs.Select(m => (m.ItemId, m.Remaining)), FarmRoute.BestLevel(fighters)));
            FarmStopCache[id] = cached;
        }

        var stops = cached.Stops;
        ImGui.PushID($"farm{id}");
        for (var i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            var job = FarmRoute.PickJob(fighters, stop.Spot);
            ImGui.PushID(i);
            if (job != null)
            {
                Icon(job.Info.IconId);
                ImGui.SameLine();
            }

            ImGui.TextColored(Yellow, $"{Data.MonsterNames(stop.Spot)} (level {stop.Spot.LevelText}), {stop.Spot.Place.Zone}");
            ImGui.Indent();
            ImGui.TextWrapped(string.Join(", ", stop.Items.Select(x => $"{x.Amount} {Data.ItemName(x.ItemId)}")));
            ImGui.TextWrapped(FarmRoute.Strategy(Data, stop, job));
            TravelButtons(stop.Spot.Place);
            ImGui.Unindent();
            ImGui.PopID();
        }

        ImGui.PopID();
    }

    /// <summary>A small button to the best farming spot, for items a monster drops.</summary>
    private static void DrawFarmHint(MaterialNeed m)
    {
        if (!Data.FarmSpots.ContainsKey(m.ItemId))
            return;
        var fighters = Plugin.Fighters();
        var spot = FarmRoute.Best(Data, m.ItemId, FarmRoute.BestLevel(fighters));
        var needed = spot ?? Data.FarmSpots[m.ItemId].OrderBy(s => s.MaxLevel).First();
        if (m.Source != MaterialSource.Farm)
            ImGui.SameLine();
        if (spot == null)
            ImGui.TextColored(Grey, $"drops from level {needed.LevelText} monsters");
        else if (ImGui.SmallButton($"{(m.Source == MaterialSource.Farm ? string.Empty : "or farm: ")}{spot.Place.Zone} ({spot.Place.MapX:0.0}, {spot.Place.MapY:0.0})"))
            OpenMap(spot.Place);
        if (ImGui.IsItemHovered())
        {
            var stop = new FarmStop(needed, new List<(uint, int)> { (m.ItemId, m.Remaining) });
            ImGui.SetTooltip($"{Data.MonsterNames(needed)}, level {needed.LevelText}, {needed.Place.Zone}\n{FarmRoute.Strategy(Data, stop, FarmRoute.PickJob(fighters, needed)).Replace(". ", ".\n")}");
        }
    }
}
