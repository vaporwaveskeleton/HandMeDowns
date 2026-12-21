using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    /// <summary>Step-by-step gathering route: one block per zone, in order.</summary>
    internal static void DrawRoute(string id, List<RouteStop> route)
    {
        if (route.Count == 0)
        {
            ImGui.TextColored(Green, "Nothing left to gather.");
            return;
        }

        ImGui.TextColored(Grey, $"{route.Count} stop(s). Teleport, flag the node on your map, gather, tick it off. Lowest-level stops come first so your gatherer levels into the later ones.");

        var n = 0;
        foreach (var stop in route)
        {
            n++;
            ImGui.PushID($"{id}-{stop.TerritoryId}");
            var count = stop.Items.Sum(i => i.Need.Remaining);
            var done = stop.Items.All(i => i.Need.Remaining == 0 || Config.CheckedOff.Contains(i.Need.ItemId));
            ImGui.TextColored(done ? Green : Yellow, $"Stop {n}: {stop.Zone}");
            ImGui.SameLine();
            ImGui.TextColored(Grey, $"({stop.Items.Count} materials, {count} items)");

            if (stop.Aetheryte != null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"Teleport: {stop.Aetheryte.Name}"))
                    Plugin.Teleport(stop.Aetheryte.AetheryteId);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"Nearest aetheryte to these nodes ({stop.Aetheryte.MapX:0.0}, {stop.Aetheryte.MapY:0.0}). One click = one normal teleport.");
            }
            else
            {
                ImGui.SameLine();
                ImGui.TextColored(Grey, "(no aetheryte in this zone - travel from a neighbouring one)");
            }

            ImGui.Indent();
            foreach (var item in stop.Items)
            {
                ImGui.PushID((int)item.Need.ItemId);
                var ticked = Config.CheckedOff.Contains(item.Need.ItemId);
                if (ImGui.Checkbox("##t", ref ticked))
                {
                    if (ticked)
                        Config.CheckedOff.Add(item.Need.ItemId);
                    else
                        Config.CheckedOff.Remove(item.Need.ItemId);
                    Config.Save();
                }

                ImGui.SameLine();
                Icon(item.Job.IconId);
                ImGui.SameLine();
                ItemLabel(item.Need.ItemId);
                ImGui.SameLine();
                ImGui.TextColored(item.Need.Remaining == 0 ? Green : Yellow, $"{item.Need.Have}/{item.Need.Needed}");
                ImGui.SameLine();
                var l = item.Location;
                if (ImGui.SmallButton($"Flag ({l.MapX:0.0}, {l.MapY:0.0})"))
                    OpenMap(l);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{l.PlaceName}, node level {l.NodeLevel}. Click to put a flag on your map.");
                ImGui.SameLine();
                ImGui.TextColored(item.AboveLevel ? Red : Grey, $"{item.Job.Abbreviation} lv {l.NodeLevel}");
                if (item.AboveLevel && ImGui.IsItemHovered())
                    ImGui.SetTooltip($"Your {item.Job.Name} isn't high enough for this node yet. Do the earlier stops first, or buy it.");
                if (l.Timed)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Yellow, l.Spawn != null ? EorzeaTime.Describe(l.Spawn) : "timed node");
                }

                ImGui.PopID();
            }

            ImGui.Unindent();
            ImGui.Spacing();
            ImGui.PopID();
        }
    }
}
