using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

/// <summary>Resolved shopping list, refreshed about once a second so inventory counts stay live.</summary>
internal static class ShoppingCache
{
    private static ResolvedList? cached;
    private static DateTime expires;

    public static ResolvedList Get()
    {
        if (cached != null && DateTime.UtcNow < expires)
            return cached;

        cached = Resolve(Plugin.Config.ShoppingList);
        FarmRoute.Assign(Plugin.Data, cached.Materials.Values, FarmRoute.BestLevel(Plugin.Fighters()), Plugin.Config.Farming);
        expires = DateTime.UtcNow.AddSeconds(1);
        return cached;
    }

    /// <summary>Resolves the given entries with the same options as the shopping list, without caching or assigning farm stops.</summary>
    public static ResolvedList Resolve(IEnumerable<ShoppingEntry> entries)
    {
        var resolver = new ShoppingListResolver(
            Plugin.Data,
            Plugin.InventoryCount,
            Plugin.Config.OnlyExpandCraftable ? CanCraft : null);
        return resolver.Resolve(
            entries,
            Plugin.Config.ExpandIntermediates,
            Plugin.Config.UseInventoryForIntermediates,
            Plugin.Config.PreferVendor);
    }

    public static void Invalidate() => cached = null;

    private static bool CanCraft(RecipeInfo r)
    {
        var job = Plugin.Data.JobByCraftType(r.CraftType);
        return job != null && Plugin.Exp.Level(job.ClassJobId) >= r.Level;
    }
}

public sealed partial class MainWindow
{
    private string search = string.Empty;
    private string lastSearch = string.Empty;
    private List<uint> searchResults = new();
    private int addQuantity = 1;

    // Largest quantity a shopping list line can hold; higher values overflow the planner's craft counts.
    private const int MaxQuantity = 9999;

    private void DrawShopping()
    {
        this.DrawAddItem();
        ImGui.Separator();

        var list = Config.ShoppingList;
        if (list.Count == 0)
        {
            ImGui.TextWrapped("Your shopping list is empty. Build a plan on the Leveling Planner tab and press 'Send plan to shopping list', add leve turn-ins from the Guide tab, or search for an item above.");
            return;
        }

        this.DrawOptions();
        ImGui.TextColored(Grey, "Names in blue drop from monsters: click one to plan farming it.");
        var resolved = ShoppingCache.Get();

        this.DrawTargets();
        this.DrawCraftOrder(resolved);

        var groups = new (MaterialSource Source, string Title, string Hint)[]
        {
            (MaterialSource.Vendor, "Buy from vendors", "Most basic materials are sold by the Material Supplier in each city, and by vendors in many settlements."),
            (MaterialSource.Gather, "Gather (or buy)", "Gatherable materials. See the Gathering tab to level MIN/BTN while collecting them, or flag the node location here."),
            (MaterialSource.Farm, "Farm from monsters", "Dropped by monsters one of your combat jobs can beat. The market board often has them too if you'd rather pay."),
            (MaterialSource.Crystal, "Shards & crystals", "Gathered alongside normal items at nodes, or bought from the market board; you also get them from retainer ventures and desynthesis."),
            (MaterialSource.Market, "Market board / other", "Not sold by NPCs or found at nodes: buy on the market board, or get them from drops, fishing, ventures or other content."),
        };

        foreach (var (source, title, hint) in groups)
        {
            var mats = resolved.Materials.Values
                .Where(m => m.Source == source)
                .OrderBy(m => m.Remaining == 0)
                .ThenBy(m => Data.ItemName(m.ItemId))
                .ToList();
            if (mats.Count == 0)
                continue;

            var left = mats.Count(m => m.Remaining > 0 && !Config.CheckedOff.Contains(m.ItemId));
            var extra = source == MaterialSource.Vendor && resolved.VendorCost > 0 ? $" - about {resolved.VendorCost:N0} gil" : string.Empty;
            if (!ImGui.CollapsingHeader($"{title}: {left} of {mats.Count} still needed{extra}###grp{source}", ImGuiTreeNodeFlags.DefaultOpen))
                continue;
            ImGui.TextColored(Grey, hint);
            if (source == MaterialSource.Gather)
            {
                if (ImGui.SmallButton("Show as a step-by-step gathering route"))
                    this.pendingTab = MainTab.Gathering;
            }

            if (source == MaterialSource.Farm)
            {
                var farm = mats.Where(m => m.Remaining > 0 && !Config.CheckedOff.Contains(m.ItemId)).ToList();
                if (farm.Count > 0 && ImGui.Button("Open these as a checklist"))
                    Plugin.Farming.Add(farm.Select(m => (m.ItemId, m.Needed)));
                DrawFarmStops("list", farm);
            }

            this.DrawMaterialTable(source, mats);
        }
    }

    private void DrawAddItem()
    {
        ImGui.SetNextItemWidth(Scaled(260));
        ImGui.InputTextWithHint("##search", "Search an item to craft / buy…", ref this.search, 100);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(90));
        ImGui.InputInt("qty##addqty", ref this.addQuantity);
        this.addQuantity = Math.Clamp(this.addQuantity, 1, MaxQuantity);

        if (this.search != this.lastSearch)
        {
            this.lastSearch = this.search;
            this.searchResults.Clear();
            if (this.search.Trim().Length >= 2)
            {
                var q = this.search.Trim();
                this.searchResults = Data.Items.Values
                    .Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(i => Data.IsCraftable(i.ItemId))
                    .ThenBy(i => i.Name.Length)
                    .Take(30)
                    .Select(i => i.ItemId)
                    .ToList();
            }
        }

        if (this.searchResults.Count == 0)
            return;

        ImGui.BeginChild("##searchResults", new System.Numerics.Vector2(-1, Scaled(150)), true, ImGuiWindowFlags.None);
        foreach (var id in this.searchResults)
        {
            ImGui.PushID((int)id);
            if (ImGui.SmallButton("Add"))
            {
                AddToShoppingList(id, this.addQuantity, "Manual");
                this.search = string.Empty;
            }

            ImGui.SameLine();
            ItemLabel(id);
            ImGui.SameLine();
            if (Data.RecipesByResult.TryGetValue(id, out var recipes))
                ImGui.TextColored(Grey, string.Join(", ", recipes.Select(r => $"{Data.JobByCraftType(r.CraftType)?.Abbreviation} {r.Level}").Distinct()));
            else
                ImGui.TextColored(Grey, "not craftable - added as a material");
            ImGui.PopID();
        }

        ImGui.EndChild();
    }

    private void DrawOptions()
    {
        var changed = false;
        var expand = Config.ExpandIntermediates;
        if (ImGui.Checkbox("Craft intermediates myself", ref expand))
        {
            Config.ExpandIntermediates = expand;
            changed = true;
        }

        HelpMarker("On: ingots, lumber, cloth and other crafted ingredients are broken down into raw materials (more EXP, less gil). Off: buy them as-is.");
        ImGui.SameLine();
        var useInv = Config.UseInventoryForIntermediates;
        if (ImGui.Checkbox("Use what I already have", ref useInv))
        {
            Config.UseInventoryForIntermediates = useInv;
            changed = true;
        }

        HelpMarker("Crafted ingredients already in your bags/armoury are used before planning to craft more of them.");
        var onlyMine = Config.OnlyExpandCraftable;
        if (ImGui.Checkbox("Only ones I can craft", ref onlyMine))
        {
            Config.OnlyExpandCraftable = onlyMine;
            changed = true;
        }

        HelpMarker("Intermediates needing a crafter you haven't levelled far enough are bought instead of broken down.");
        ImGui.SameLine();
        var vendor = Config.PreferVendor;
        if (ImGui.Checkbox("Prefer vendors", ref vendor))
        {
            Config.PreferVendor = vendor;
            changed = true;
        }

        HelpMarker("Materials that are both sold by NPCs and gatherable go under 'Buy from vendors'. Turn off to gather them instead (good for levelling MIN/BTN).");
        ImGui.SameLine();
        var hide = Config.HideCompleted;
        if (ImGui.Checkbox("Hide done", ref hide))
        {
            Config.HideCompleted = hide;
            changed = true;
        }

        if (ImGui.Button("Copy list as text"))
            ImGui.SetClipboardText(ToText(ShoppingCache.Get()));
        ImGui.SameLine();
        if (ImGui.Button("Clear ticks"))
        {
            Config.CheckedOff.Clear();
            changed = true;
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new System.Numerics.Vector4(0.5f, 0.2f, 0.2f, 1));
        if (ImGui.Button("Clear list") && ImGui.GetIO().KeyCtrl)
        {
            Config.ShoppingList.Clear();
            Config.CheckedOff.Clear();
            changed = true;
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to clear everything.");

        if (changed)
        {
            Config.Save();
            ShoppingCache.Invalidate();
        }
    }

    private void DrawTargets()
    {
        if (!ImGui.CollapsingHeader($"What you're making ({Config.ShoppingList.Count})###targets"))
            return;

        ShoppingEntry? remove = null;
        string? removeOrigin = null;
        foreach (var group in Config.ShoppingList.GroupBy(e => e.Origin).ToList())
        {
            ImGui.TextColored(Yellow, group.Key);
            ImGui.SameLine();
            if (ImGui.SmallButton($"remove all##{group.Key}"))
                removeOrigin = group.Key;
            ImGui.Indent();
            foreach (var e in group)
            {
                ImGui.PushID(e.GetHashCode());
                if (ImGui.SmallButton("x"))
                    remove = e;
                ImGui.SameLine();
                ImGui.SetNextItemWidth(Scaled(80));
                var q = e.Quantity;
                if (ImGui.InputInt("##q", ref q))
                {
                    e.Quantity = Math.Clamp(q, 1, MaxQuantity);
                    Config.Save();
                    ShoppingCache.Invalidate();
                }

                ImGui.SameLine();
                ItemLabel(e.ItemId);
                ImGui.PopID();
            }

            ImGui.Unindent();
        }

        if (remove != null)
            Config.ShoppingList.Remove(remove);
        if (removeOrigin != null)
            Config.ShoppingList.RemoveAll(e => e.Origin == removeOrigin);
        if (remove != null || removeOrigin != null)
        {
            Config.Save();
            ShoppingCache.Invalidate();
        }
    }

    private void DrawCraftOrder(ResolvedList resolved)
    {
        if (resolved.Crafts.Count == 0)
            return;
        var crafts = resolved.Crafts.Sum(c => c.Crafts);
        if (!ImGui.CollapsingHeader($"Crafting order ({crafts} crafts)###order"))
            return;

        ImGui.TextColored(Grey, "Intermediates first, then the items from your plan. Have = how many are already in your inventory.");
        if (!ImGui.BeginTable("##order", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(60));
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableHeadersRow();

        foreach (var c in resolved.Crafts)
        {
            var job = Data.JobByCraftType(c.Recipe.CraftType);
            var jobLevel = job != null ? Plugin.Exp.Level(job.ClassJobId) : 0;
            ImGui.PushID((int)c.Recipe.RecipeId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (job != null)
            {
                Icon(job.IconId);
                ImGui.SameLine();
            }

            ImGui.TextColored(jobLevel >= c.Recipe.Level ? Green : Red, $"{c.Recipe.Level}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(jobLevel >= c.Recipe.Level ? $"{job?.Name} {jobLevel} - you can craft this." : $"Needs {job?.Name} {c.Recipe.Level} (you're {jobLevel}). Buy it instead, or level {job?.Abbreviation} first.");

            ImGui.TableNextColumn();
            ItemLabel(c.Recipe.ResultItemId);
            ImGui.SameLine();
            if (ImGui.SmallButton("Log"))
                Plugin.OpenRecipe(c.Recipe.RecipeId);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open this recipe in the crafting log.");
            if (!c.IsTarget)
            {
                ImGui.SameLine();
                ImGui.TextColored(Grey, "(intermediate)");
            }

            ImGui.TableNextColumn();
            ImGui.Text($"{c.Crafts}");
            ImGui.TableNextColumn();
            ImGui.Text($"{Plugin.InventoryCount(c.Recipe.ResultItemId)}");
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawMaterialTable(MaterialSource source, List<MaterialNeed> mats, string scope = "")
    {
        if (!ImGui.BeginTable($"##mats{source}", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, Scaled(24));
        ImGui.TableSetupColumn("Material", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Need / Have", ImGuiTableColumnFlags.WidthFixed, Scaled(95));
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableHeadersRow();

        foreach (var m in mats)
        {
            var ticked = IsTicked(scope, m.ItemId);
            var done = m.Remaining == 0 || ticked;
            if (done && Config.HideCompleted)
                continue;

            ImGui.PushID((int)m.ItemId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (ImGui.Checkbox("##tick", ref ticked))
                SetTicked(scope, m.ItemId, ticked);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Tick when you've dealt with this one.");

            ImGui.TableNextColumn();
            if (done)
                ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 0.5f);
            ItemLabel(m.ItemId, wanted: m.Needed);
            if (done)
                ImGui.PopStyleVar();

            ImGui.TableNextColumn();
            ImGui.TextColored(m.Remaining == 0 ? Green : m.Have > 0 ? Yellow : Red, $"{m.Needed} / {m.Have}");

            ImGui.TableNextColumn();
            this.DrawWhere(m);

            ImGui.TableNextColumn();
            ImGui.TextColored(Grey, string.Join(", ", m.UsedFor.Take(2)) + (m.UsedFor.Count > 2 ? $" +{m.UsedFor.Count - 2}" : string.Empty));
            if (m.UsedFor.Count > 2 && ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", m.UsedFor));
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    /// <summary>The gatherer the player levels best among those who can work the item, and the node they should use.</summary>
    private static (JobInfo? Job, NodeLocation? Location) BestGatherSpot(GatherSource g)
    {
        var best = LevelableJobs().Where(j => g.LocationsFor(j).Any()).OrderByDescending(j => Plugin.Exp.Level(j.ClassJobId)).FirstOrDefault();
        var myLevel = best != null ? Plugin.Exp.Level(best.ClassJobId) : 0;
        return (best, best != null ? g.BestLocations(best, Math.Max(myLevel, 1)).FirstOrDefault() : null);
    }

    private void DrawWhere(MaterialNeed m)
    {
        var item = Data.Item(m.ItemId);
        switch (m.Source)
        {
            case MaterialSource.Vendor:
                ImGui.Text($"{item?.VendorPrice ?? 0:N0} gil each");
                if (m.AlsoGather)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Grey, "(also gatherable)");
                }

                DrawFarmHint(m);

                break;

            case MaterialSource.Gather:
            case MaterialSource.Crystal:
                if (Data.Gatherables.TryGetValue(m.ItemId, out var g) && g.Locations.Count > 0)
                {
                    var jobs = GatherJobs(g);
                    var (best, bestLoc) = BestGatherSpot(g);
                    var myLevel = best != null ? Plugin.Exp.Level(best.ClassJobId) : 0;
                    var loc = bestLoc ?? g.Locations[0];
                    ImGui.TextColored(myLevel >= g.LevelNeeded ? Green : Red, $"{jobs} {g.LevelNeeded}");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(myLevel >= g.LevelNeeded ? "You can gather this." : $"Your gatherer is level {myLevel}; this needs {g.LevelNeeded}. Buy it on the market board or level up first.");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"{loc.PlaceName}{(loc.Timed ? " (timed)" : string.Empty)}"))
                        OpenMap(loc);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"({loc.MapX:0.0}, {loc.MapY:0.0}) - click to flag on the map.");
                    if (m.AlsoVendor)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Grey, $"or {item?.VendorPrice ?? 0:N0} gil");
                    }
                }
                else
                {
                    ImGui.TextColored(Grey, "market board");
                }

                break;

            case MaterialSource.Farm:
                DrawFarmHint(m);
                if (m.AlsoVendor && Data.VendorsByItem.ContainsKey(m.ItemId))
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Grey, $"or {item?.VendorPrice ?? 0:N0} gil");
                }

                break;

            default:
                if (item?.IsUntradable == true)
                    ImGui.TextColored(Yellow, "untradable - obtain yourself");
                else if (ImGui.SmallButton("Universalis"))
                    Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{m.ItemId}");
                ImGui.SameLine();
                if (ImGui.SmallButton("Copy name"))
                    ImGui.SetClipboardText(Data.ItemName(m.ItemId));
                DrawFarmHint(m);
                break;
        }
    }

    private static string ToText(ResolvedList resolved)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Hand Me Downs shopping list");
        foreach (var group in resolved.Materials.Values.Where(m => m.Remaining > 0).GroupBy(m => m.Source).OrderBy(g => g.Key))
        {
            sb.AppendLine();
            sb.AppendLine($"[{group.Key}]");
            foreach (var m in group.OrderBy(m => Plugin.Data.ItemName(m.ItemId)))
                sb.AppendLine($"{m.Remaining}x {Plugin.Data.ItemName(m.ItemId)}");
        }

        if (resolved.Crafts.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[Crafting order]");
            foreach (var c in resolved.Crafts)
                sb.AppendLine($"{c.Crafts}x {Plugin.Data.ItemName(c.Recipe.ResultItemId)} ({Plugin.Data.JobByCraftType(c.Recipe.CraftType)?.Abbreviation} {c.Recipe.Level})");
        }

        return sb.ToString();
    }
}
