using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private List<SurplusRow> surplus = new();
    private DateTime nextSurplus = DateTime.MinValue;

    /// <summary>What the player's own shopping list still uses: the items on it and everything that goes into them.</summary>
    private static Dictionary<uint, int> ShoppingListDemand()
    {
        var demand = new Dictionary<uint, int>();
        void Need(uint id, int n) => demand[id] = demand.GetValueOrDefault(id) + n;

        // Roadmap entries are already part of the roadmap's own demand, so they must not be counted here either.
        var own = Config.ShoppingList.Where(e => !e.Origin.StartsWith("Roadmap", StringComparison.Ordinal)).ToList();
        foreach (var e in own)
            Need(e.ItemId, e.Quantity);
        var list = ShoppingCache.Resolve(own);
        foreach (var c in list.Crafts)
        {
            foreach (var i in c.Recipe.Ingredients)
                Need(i.ItemId, i.Amount * c.Crafts);
        }

        return demand;
    }

    private void DrawSurplus()
    {
        this.UpdateRoadmap();
        ImGui.TextWrapped("Things you've made or gathered that no stage of your roadmap needs, and the quickest sensible way to turn them into gil. Anything a later stage uses is left out, so what's listed here is safe to part with.");

        if (this.roadmap == null)
        {
            if (this.roadmapError != null)
                ImGui.TextColored(Red, $"Couldn't build the plan: {this.roadmapError}");
            else
                ImGui.TextColored(Grey, "Working out your plan…");
            return;
        }

        if (DateTime.UtcNow >= this.nextSurplus)
        {
            this.nextSurplus = DateTime.UtcNow.AddSeconds(2);
            this.surplus = SurplusAdvisor.Build(
                Data,
                this.roadmap,
                Plugin.BagSnapshot(),
                id => this.held.GetValueOrDefault(id),
                Plugin.Exp.Level,
                Plugin.Market.Prices,
                Config.MinListingProfit,
                Config.MaxListings,
                ShoppingListDemand());
        }

        if (Plugin.Market.Busy)
        {
            ImGui.TextColored(Grey, "Checking prices…");
        }
        else if (ImGui.Button("Check market prices"))
        {
            Plugin.Market.Fetch(Plugin.PlayerState.HomeWorld.RowId, this.surplus.Select(r => r.ItemId).Where(id => Data.Item(id)?.IsMarketable == true));
        }

        HelpMarker("Asks universalis.app, a community price site, for prices on your home world. It sends only the item ids and the world. Without prices, the advice is to sell to a vendor.");
        if (Plugin.Market.Error != null)
            ImGui.TextColored(Red, $"Couldn't get prices: {Plugin.Market.Error}");
        else if (Plugin.Market.Updated is { } at)
        {
            // Prices go stale quickly, so an old check is flagged before the player lists anything.
            var stale = DateTime.Now - at > TimeSpan.FromHours(6);
            ImGui.TextColored(stale ? Yellow : Grey, $"Prices checked at {at:g}.{(stale ? " Check again before you list anything." : string.Empty)}");
        }

        if (this.surplus.Count == 0)
        {
            ImGui.TextColored(Green, "Nothing to spare right now.");
            return;
        }

        foreach (var group in this.surplus.GroupBy(r => r.Use))
        {
            var (title, hint) = group.Key switch
            {
                SurplusUse.Leve => ("Hand in for levequests", "Best use: pays EXP as well as gil. Each leve costs one allowance."),
                SurplusUse.Market => ("List on the market board", "Do these in one go at a retainer. Match the lowest price instead of checking back on it."),
                SurplusUse.Vendor => ("Sell to a vendor", "Sell these in one visit to any shop. Not worth a retainer slot."),
                _ => ("No sale value", "Clear these out when you need the space."),
            };
            // Gil for what's in the bags now comes first; what's still coming is only mentioned when it adds more.
            var gilNow = group.Sum(r => r.GilNow);
            var gilAll = group.Sum(r => r.Gil);
            var coming = gilAll > gilNow ? $", {gilAll:N0} with what's coming" : string.Empty;
            if (!ImGui.CollapsingHeader($"{title} ({group.Count()}, about {gilNow:N0} gil now{coming})###surplus{group.Key}", ImGuiTreeNodeFlags.DefaultOpen))
                continue;
            ImGui.TextColored(Grey, hint);
            if (!ImGui.BeginTable($"##s{group.Key}", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
                continue;
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3);
            ImGui.TableSetupColumn("Spare", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
            ImGui.TableSetupColumn("Coming", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
            ImGui.TableSetupColumn("What to do", ImGuiTableColumnFlags.WidthStretch, 5);
            ImGui.TableHeadersRow();
            foreach (var r in group)
            {
                ImGui.PushID((int)r.ItemId);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ItemLabel(r.ItemId);
                ImGui.TableNextColumn();
                ImGui.Text(r.InBags.ToString());
                ImGui.TableNextColumn();
                ImGui.TextColored(Grey, r.Coming > 0 ? $"+{r.Coming}" : string.Empty);
                ImGui.TableNextColumn();
                ImGui.TextWrapped(r.Advice);
                ImGui.PopID();
            }

            ImGui.EndTable();
        }

        ImGui.TextColored(Grey, "Coming = extra this stage's crafting will leave you with.");
    }
}
