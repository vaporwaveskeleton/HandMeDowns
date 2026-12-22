using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public enum MainTab
{
    Roadmap,
    Guide,
    Planner,
    Shopping,
    Gathering,
    Surplus,
    Unlocks,
    Settings,
}

public sealed partial class MainWindow : Window, IDisposable
{
    internal static readonly Vector4 Green = new(0.45f, 0.85f, 0.45f, 1f);
    internal static readonly Vector4 Yellow = new(0.95f, 0.8f, 0.3f, 1f);
    internal static readonly Vector4 Blue = new(0.5f, 0.75f, 1f, 1f);
    internal static readonly Vector4 Red = new(0.95f, 0.45f, 0.4f, 1f);
    internal static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);

    private MainTab? pendingTab;
    private MainTab? selectThisFrame;

    public MainWindow()
        : base("Hand Me Downs###HandMeDownsMain")
    {
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(620, 420),
            MaximumSize = new Vector2(4000, 4000),
        };
        this.Size = new Vector2(860, 640);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    private static GameData Data => Plugin.Data;

    private static Configuration Config => Plugin.Config;

    public void Dispose()
    {
    }

    public void Show(MainTab? tab)
    {
        this.IsOpen = true;
        this.pendingTab = tab;
        this.BringToFront();
    }

    public override void Draw()
    {
        if (!Data.IsLoaded)
        {
            if (Data.LoadError != null)
                ImGui.TextColored(Red, $"Could not read game data: {Data.LoadError}");
            else
                ImGui.Text("Reading recipes, nodes and vendors… (only takes a moment)");
            return;
        }

        if (!ImGui.BeginTabBar("##hmdTabs"))
            return;

        // Tabs may request a switch while drawing; that request applies next frame.
        this.selectThisFrame = this.pendingTab;
        this.pendingTab = null;

        this.Tab(MainTab.Roadmap, "Roadmap", this.DrawRoadmap);
        this.Tab(MainTab.Guide, "Guide", this.DrawGuide);
        this.Tab(MainTab.Planner, "Leveling Planner", this.DrawPlanner);
        this.Tab(MainTab.Shopping, $"Shopping List ({Config.ShoppingList.Count})###shop", this.DrawShopping);
        this.Tab(MainTab.Gathering, "Gathering", this.DrawGathering);
        this.Tab(MainTab.Surplus, "Surplus", this.DrawSurplus);
        this.Tab(MainTab.Unlocks, "Unlocks", this.DrawUnlocks);
        this.Tab(MainTab.Settings, "Settings", this.DrawSettings);

        ImGui.EndTabBar();
    }

    private void Tab(MainTab tab, string label, Action draw)
    {
        var flags = this.selectThisFrame == tab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (!ImGui.BeginTabItem(label, flags))
            return;
        ImGui.BeginChild($"##tab{tab}", Vector2.Zero, false, ImGuiWindowFlags.None);
        try
        {
            draw();
        }
        catch (Exception ex)
        {
            ImGui.TextColored(Red, $"Something went wrong drawing this tab: {ex.Message}");
            Plugin.Log.Error(ex, $"Error drawing tab {tab}");
        }

        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    // ------------------------------------------------------------------ helpers

    internal static void Icon(uint iconId, float size = 0)
    {
        if (size <= 0)
            size = ImGui.GetTextLineHeight() * 1.3f;
        var vec = new Vector2(size, size);
        if (iconId == 0)
        {
            ImGui.Dummy(vec);
            return;
        }

        var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, vec);
    }

    /// <param name="wanted">How many the player needs to hold, offered as the amount to farm.</param>
    internal static void ItemLabel(uint itemId, bool hq = false, int wanted = 0)
    {
        var farmable = Data.FarmSpots.ContainsKey(itemId);
        var item = Data.Item(itemId);
        Icon(item?.IconId ?? 0);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        if (farmable)
            ImGui.TextColored(Blue, item?.Name ?? $"Item #{itemId}");
        else
            ImGui.Text(item?.Name ?? $"Item #{itemId}");
        if (ImGui.IsItemHovered())
        {
            ItemTooltip(itemId);
            if (farmable)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (farmable && ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            farmAmount = SuggestedFarmTarget(itemId, wanted);
            ImGui.OpenPopup($"##farmask{itemId}");
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##itemctx{itemId}");
        FarmPrompt(itemId);
        ItemContextMenu(itemId);
    }

    internal static void ItemTooltip(uint itemId)
    {
        ImGui.BeginTooltip();
        var item = Data.Item(itemId);
        ImGui.Text(item?.Name ?? $"Item #{itemId}");
        if (Data.VendorItems.Contains(itemId))
            ImGui.TextColored(Green, $"Sold by vendors for {item?.VendorPrice ?? 0:N0} gil");
        if (Data.Gatherables.TryGetValue(itemId, out var g))
        {
            ImGui.TextColored(Green, $"Gatherable ({GatherJobs(g)} lv {g.LevelNeeded})");
            foreach (var l in g.Locations.Take(4))
                ImGui.Text($"  {l.PlaceName} ({l.MapX:0.0}, {l.MapY:0.0}) node lv {l.NodeLevel}{(l.Timed ? " - timed" : string.Empty)}");
        }

        if (Data.RecipesByResult.TryGetValue(itemId, out var recipes))
        {
            foreach (var r in recipes.Take(3))
                ImGui.Text($"Crafted by {Data.JobByCraftType(r.CraftType)?.Abbreviation} lv {r.Level}");
        }

        if (Data.FarmSpots.TryGetValue(itemId, out var spots))
            ImGui.TextColored(Green, $"Dropped by monsters (level {spots.Min(s => s.MinLevel)}+): click to farm it");

        ImGui.TextColored(Grey, $"In inventory: {Plugin.InventoryCount(itemId)}   (right-click for options)");
        ImGui.EndTooltip();
    }

    internal static void ItemContextMenu(uint itemId)
    {
        if (!ImGui.BeginPopup($"##itemctx{itemId}"))
            return;
        var name = Data.ItemName(itemId);
        if (ImGui.Selectable("Copy name (for market board search)"))
            ImGui.SetClipboardText(name);
        if (ImGui.Selectable("Open on Universalis (market prices)"))
            Util.OpenLink($"https://universalis.app/market/{itemId}");
        if (ImGui.Selectable("Open on Garland Tools"))
            Util.OpenLink($"https://www.garlandtools.org/db/#item/{itemId}");
        if (Data.IsCraftable(itemId) && ImGui.Selectable("Add 1 to shopping list"))
            AddToShoppingList(itemId, 1, "Manual");
        if (Data.Gatherables.TryGetValue(itemId, out var g) && g.Locations.Count > 0 && ImGui.Selectable("Flag a gathering spot on the map"))
            OpenMap(GatherSpotToFlag(g));
        ImGui.EndPopup();
    }

    /// <summary>The spot to flag: one in the zone the player is in, else the best one for their gatherer.</summary>
    private static NodeLocation GatherSpotToFlag(GatherSource g)
    {
        var here = g.Locations.FirstOrDefault(l => l.OpenWorld && l.TerritoryId == Plugin.ClientState.TerritoryType);
        return here ?? BestGatherSpot(g).Location ?? g.Locations[0];
    }

    internal static string GatherJobs(GatherSource g)
    {
        var mining = g.GatheringTypes.Contains(0) || g.GatheringTypes.Contains(1);
        var botany = g.GatheringTypes.Contains(2) || g.GatheringTypes.Contains(3);
        return mining && botany ? "MIN/BTN" : mining ? "MIN" : "BTN";
    }

    internal static void OpenMap(NodeLocation l)
    {
        if (!Plugin.GameGui.OpenMapWithMapLink(l.TerritoryId, l.MapId, new Vector3(l.WorldX, 0, l.WorldZ)))
            Plugin.ChatGui.PrintError("[Hand Me Downs] Couldn't open the map for that location.");
    }

    internal static void OpenMap(PlaceInfo p)
    {
        if (!Plugin.GameGui.OpenMapWithMapLink(p.TerritoryId, p.MapId, new Vector3(p.WorldX, 0, p.WorldZ)))
            Plugin.ChatGui.PrintError("[Hand Me Downs] Couldn't open the map for that location.");
    }

    /// <summary>Teleport and map-flag buttons for a place.</summary>
    internal static void TravelButtons(PlaceInfo place)
    {
        // Offer an aetheryte the player has attuned to; when there is none, name the nearest one to attune to.
        if ((Data.NearestAetheryte(place, Plugin.Attuned) ?? Data.NearestAetheryte(place)) is { } aetheryte)
        {
            TeleportButton(aetheryte, place.TerritoryId, "One click = one normal teleport.");
            ImGui.SameLine();
        }

        if (ImGui.SmallButton($"Flag on map ({place.MapX:0.0}, {place.MapY:0.0})"))
            OpenMap(place);
    }

    /// <summary>
    /// Teleport button to an aetheryte, or grey text asking the player to attune to it first. Says
    /// "You're in this zone" before it when the place is the zone the player is in.
    /// </summary>
    internal static void TeleportButton(AetheryteInfo aetheryte, uint territoryId, string tooltip)
    {
        if (territoryId == Plugin.ClientState.TerritoryType)
        {
            ImGui.TextColored(Grey, "You're in this zone");
            ImGui.SameLine();
        }

        if (!Plugin.Attuned(aetheryte.AetheryteId))
        {
            ImGui.TextColored(Grey, $"Attune to {aetheryte.Name} first");
            return;
        }

        if (ImGui.SmallButton($"Teleport: {aetheryte.Name}"))
            Plugin.Teleport(aetheryte.AetheryteId);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    internal static void OpenMap(LeveInfo leve)
    {
        if (leve.TerritoryId == 0)
            return;
        Plugin.GameGui.OpenMapWithMapLink(leve.TerritoryId, leve.MapId, new Vector3(leve.WorldX, 0, leve.WorldZ));
    }

    internal static void AddToShoppingList(uint itemId, int quantity, string origin, uint recipeId = 0)
    {
        var existing = Config.ShoppingList.FirstOrDefault(e => e.ItemId == itemId && e.Origin == origin && e.RecipeId == recipeId);
        if (existing != null)
            existing.Quantity += quantity;
        else
            Config.ShoppingList.Add(new ShoppingEntry { ItemId = itemId, Quantity = quantity, Origin = origin, RecipeId = recipeId });
        Config.Save();
        ShoppingCache.Invalidate();
    }

    internal static void HelpMarker(string text)
    {
        ImGui.SameLine();
        ImGui.TextColored(Grey, "(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    internal static float Scaled(float f) => f * ImGuiHelpers.GlobalScale;

    internal static IEnumerable<JobInfo> LevelableJobs(bool includeFisher = false) =>
        Data.Jobs.Where(j => includeFisher || j.Kind != JobKind.Fisher);

    internal static bool JobCombo(string label, ref uint jobId, bool includeFisher, Func<JobInfo, bool>? filter = null)
    {
        var current = Data.JobById(jobId);
        var changed = false;
        ImGui.SetNextItemWidth(Scaled(170));
        if (ImGui.BeginCombo(label, current != null ? $"{current.Name} (lv {Plugin.Exp.Level(current.ClassJobId)})" : "Choose a job"))
        {
            foreach (var j in LevelableJobs(includeFisher))
            {
                if (filter != null && !filter(j))
                    continue;
                if (ImGui.Selectable($"{j.Name} (lv {Plugin.Exp.Level(j.ClassJobId)})", j.ClassJobId == jobId))
                {
                    jobId = j.ClassJobId;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    /// <summary>The job you're on if it's DoH/DoL, otherwise the fallback.</summary>
    internal static uint DefaultJob(Func<JobInfo, bool> filter, uint fallback)
    {
        var cur = Data.JobById(Plugin.Exp.CurrentJob);
        if (cur != null && filter(cur))
            return cur.ClassJobId;
        var first = Data.Jobs.FirstOrDefault(filter);
        return fallback != 0 ? fallback : first?.ClassJobId ?? 8;
    }
}
