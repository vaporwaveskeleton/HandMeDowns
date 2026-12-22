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
            foreach (var (itemId, amount) in stop.Items)
            {
                ItemLabel(itemId, wanted: Plugin.InventoryCount(itemId) + amount);
                ImGui.SameLine();
                ImGui.TextColored(Grey, $"x{amount}");
            }

            ImGui.TextWrapped(FarmRoute.Strategy(Data, stop, job));
            TravelButtons(stop.Spot.Place);
            ImGui.Unindent();
            ImGui.PopID();
        }

        ImGui.PopID();
    }

    // Amount typed in the open "farm this" prompt; only one can be open at a time.
    private static int farmAmount;

    /// <summary>The stage being worked on, for how many of an item the plan needs.</summary>
    private static RoadmapStage? currentStage;

    private static int SuggestedFarmTarget(uint itemId, int wanted)
    {
        if (currentStage != null && currentStage.Resolved.Materials.TryGetValue(itemId, out var planned))
            wanted = Math.Max(wanted, planned.Needed);
        if (ShoppingCache.Get().Materials.TryGetValue(itemId, out var listed))
            wanted = Math.Max(wanted, listed.Needed);
        var have = Plugin.InventoryCount(itemId);
        return wanted > have ? wanted : have + 10;
    }

    /// <summary>Opened by clicking a farmable item: where it drops, and a button to put it on the checklist.</summary>
    private static void FarmPrompt(uint itemId)
    {
        if (!ImGui.BeginPopup($"##farmask{itemId}"))
            return;
        var fighters = Plugin.Fighters();
        var spot = FarmRoute.Best(Data, itemId, FarmRoute.BestLevel(fighters));
        var shown = spot ?? Data.FarmSpots[itemId].OrderBy(s => s.MaxLevel).First();
        ImGui.TextColored(Yellow, $"Farm {Data.ItemName(itemId)}?");
        ImGui.Text($"{Data.MonsterNames(shown)} (level {shown.LevelText}), {shown.Place.Zone} ({shown.Place.MapX:0.0}, {shown.Place.MapY:0.0})");
        if (spot == null)
            ImGui.TextColored(Red, $"You need a combat job at level {shown.MaxLevel} or higher.");
        else if (FarmRoute.PickJob(fighters, spot) is { } job)
            ImGui.TextColored(Grey, $"Best on {job.Info.Name} (level {job.Level})");
        TravelButtons(shown.Place);

        ImGui.SetNextItemWidth(Scaled(110));
        ImGui.InputInt($"in my bags (now {Plugin.InventoryCount(itemId)})###farmamount", ref farmAmount);
        farmAmount = Math.Clamp(farmAmount, 1, 9999);
        if (ImGui.Button(Plugin.Config.FarmTasks.Any(t => t.ItemId == itemId) ? "Update the checklist" : "Farm this"))
        {
            Plugin.Farming.Add(new[] { (itemId, farmAmount) });
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    /// <summary>Clickable labels for the farmable items among some others, for places that list items as text.</summary>
    private static void DrawFarmable(string id, IEnumerable<(uint ItemId, int Amount)> items)
    {
        ImGui.PushID(id);
        foreach (var (itemId, amount) in items.Where(i => Data.FarmSpots.ContainsKey(i.ItemId)))
        {
            ItemLabel(itemId, wanted: Plugin.InventoryCount(itemId) + amount);
            ImGui.SameLine();
            ImGui.TextColored(Grey, $"x{amount} can be farmed");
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
