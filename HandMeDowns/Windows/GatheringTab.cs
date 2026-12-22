using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private uint gatherJob;
    private int browseLevel;
    private List<RouteStop> listRoute = new();
    private System.DateTime listRouteExpires;

    private void DrawGathering()
    {
        if (this.gatherJob == 0)
            this.gatherJob = DefaultJob(j => j.Kind == JobKind.Gatherer, 16);

        JobCombo("##gatherJob", ref this.gatherJob, false, j => j.Kind == JobKind.Gatherer);
        var job = Data.JobById(this.gatherJob);
        if (job == null)
            return;

        var level = Math.Max(1, Plugin.Exp.Level(job.ClassJobId));
        if (this.browseLevel == 0)
            this.browseLevel = level;

        // 0. Route for everything on the shopping list, across both gatherers.
        if (ImGui.CollapsingHeader("Gathering route for your shopping list###route", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (System.DateTime.UtcNow >= this.listRouteExpires)
            {
                var gatherers = LevelableJobs().Where(j => j.Kind == JobKind.Gatherer).ToList();
                var requests = new List<RouteRequest>();
                foreach (var m in ShoppingCache.Get().Materials.Values.Where(m => m.Source == MaterialSource.Gather))
                {
                    var src = Data.Gatherables[m.ItemId];
                    var who = gatherers
                        .Where(g => src.LocationsFor(g).Any())
                        .OrderByDescending(g => Plugin.Exp.Level(g.ClassJobId))
                        .FirstOrDefault();
                    if (who != null)
                        requests.Add(new RouteRequest(m, who, Plugin.Exp.Level(who.ClassJobId)));
                }

                this.listRoute = GatherRoute.Build(Data, requests);
                this.listRouteExpires = System.DateTime.UtcNow.AddSeconds(2);
            }

            DrawRoute("list", this.listRoute);
        }

        // 1. Materials from the shopping list this job can gather.
        var resolved = ShoppingCache.Get();
        var mine = resolved.Materials.Values
            .Where(m => m.Remaining > 0 && Data.Gatherables.TryGetValue(m.ItemId, out var g) && g.LocationsFor(job).Any())
            .Select(m => (Need: m, Src: Data.Gatherables[m.ItemId]))
            .OrderBy(x => x.Src.LevelNeeded)
            .ToList();

        if (ImGui.CollapsingHeader($"{job.Name}: shopping list materials as a table ({mine.Count})###fromList"))
        {
            if (mine.Count == 0)
            {
                ImGui.TextColored(Grey, $"Nothing on your shopping list needs a {job.Name}. Turn off 'Prefer vendors' on the shopping list to gather vendor materials yourself.");
            }
            else if (ImGui.BeginTable("##mine", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Material", ImGuiTableColumnFlags.WidthStretch, 3);
                ImGui.TableSetupColumn("Still need", ImGuiTableColumnFlags.WidthFixed, Scaled(70));
                ImGui.TableSetupColumn("Level", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 4);
                ImGui.TableHeadersRow();
                foreach (var (need, src) in mine)
                {
                    ImGui.PushID((int)need.ItemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ItemLabel(need.ItemId);
                    ImGui.TableNextColumn();
                    ImGui.Text(need.Remaining.ToString());
                    ImGui.TableNextColumn();
                    ImGui.TextColored(level >= src.LevelNeeded ? Green : Red, src.LevelNeeded.ToString());
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Plugin.Exp.Level(job.ClassJobId) == 0 ? $"Unlock {job.Name} first." : level >= src.LevelNeeded ? "You can gather this." : $"Needs level {src.LevelNeeded}.");
                    ImGui.TableNextColumn();
                    this.DrawLocations(src, level, 3);
                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        // 2. Best regular nodes at your level.
        var best = this.Planner.BestNodeLevel(job, level);
        if (ImGui.CollapsingHeader($"Best nodes for level {level} (node level {best})###best", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextColored(Grey, "Regular (non-timed) nodes at the highest level you can work - the fastest EXP per swing.");
            this.DrawNodeList(job, best, level, level);
        }

        // 3. Browse.
        if (ImGui.CollapsingHeader("Browse by level###browse"))
        {
            ImGui.SetNextItemWidth(Scaled(200));
            ImGui.SliderInt("level##browseLevel", ref this.browseLevel, 1, Data.MaxLevel);
            var nodeLevel = this.Planner.BestNodeLevel(job, this.browseLevel);
            ImGui.TextColored(Grey, $"Node level {nodeLevel}");
            this.DrawNodeList(job, nodeLevel, level, this.browseLevel);
        }
    }

    private void DrawNodeList(JobInfo job, int nodeLevel, int playerLevel, int level)
    {
        var wanted = ShoppingCache.Get().Materials;
        var items = this.Planner.GatherablesAtNodeLevel(job, nodeLevel, level);
        if (items.Count == 0)
        {
            ImGui.TextColored(Grey, "No regular nodes found.");
            return;
        }

        if (!ImGui.BeginTable($"##nodes{nodeLevel}", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableHeadersRow();
        foreach (var g in items.OrderByDescending(g => wanted.ContainsKey(g.ItemId)))
        {
            ImGui.PushID((int)g.ItemId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ItemLabel(g.ItemId);
            if (wanted.TryGetValue(g.ItemId, out var need) && need.Remaining > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(Green, $"on your list ({need.Remaining})");
            }

            if (g.Hidden)
            {
                ImGui.SameLine();
                ImGui.TextColored(Yellow, "hidden");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Hidden item: only appears after using a reveal action on the node.");
            }

            ImGui.TableNextColumn();
            this.DrawLocations(g, playerLevel, 4, nodeLevel);
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawLocations(GatherSource g, int playerLevel, int max, int onlyNodeLevel = 0)
    {
        var locs = g.Locations
            .Where(l => onlyNodeLevel == 0 || (l.NodeLevel == onlyNodeLevel && !l.Timed))
            .OrderBy(l => !l.OpenWorld)
            .ThenBy(l => l.Timed)
            .ThenBy(l => l.NodeLevel > playerLevel + GatherSource.NodeReach)
            .ThenBy(l => l.NodeLevel)
            .Take(max)
            .ToList();
        var first = true;
        foreach (var l in locs)
        {
            if (!first)
                ImGui.SameLine();
            first = false;
            ImGui.PushID($"{l.TerritoryId}-{l.PlaceName}-{l.NodeLevel}");
            if (ImGui.SmallButton($"{l.PlaceName} ({l.MapX:0.0}, {l.MapY:0.0}){(l.Timed ? " timed" : string.Empty)}"))
                OpenMap(l);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Node level {l.NodeLevel}{(l.Timed ? " - only up at certain Eorzean times" : string.Empty)}. Click to flag it on your map.{(l.Timed ? "\n" + (l.Spawn != null ? EorzeaTime.Describe(l.Spawn) : "timed node") : string.Empty)}");
            ImGui.PopID();
        }
    }
}
