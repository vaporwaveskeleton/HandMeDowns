using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private void DrawSettings()
    {
        ImGui.TextColored(Yellow, "Windows");
        var infoBar = Config.ShowInfoBar;
        if (ImGui.Checkbox("Show the next step in the server info bar", ref infoBar))
        {
            Config.ShowInfoBar = infoBar;
            Config.Save();
        }

        HelpMarker("The bar at the top of the screen with the clock. Click the entry to open or close the next-step window.");

        var dailyHints = Config.DailyHints;
        if (ImGui.Checkbox("Remind me of manuals, food, leve allowances and supply missions", ref dailyHints))
        {
            Config.DailyHints = dailyHints;
            Config.Save();
        }

        ImGui.Spacing();
        ImGui.TextColored(Yellow, "Estimates");
        var crafts = Config.DefaultCraftsPerLevel;
        ImGui.SetNextItemWidth(Scaled(120));
        if (ImGui.InputInt("Crafts per level (until learned)", ref crafts))
        {
            Config.DefaultCraftsPerLevel = Math.Clamp(crafts, 1, 200);
            Config.Save();
        }

        var gathers = Config.DefaultGathersPerLevel;
        ImGui.SetNextItemWidth(Scaled(120));
        if (ImGui.InputInt("Gathers per level (until learned)", ref gathers))
        {
            Config.DefaultGathersPerLevel = Math.Clamp(gathers, 1, 1000);
            Config.Save();
        }

        var allowCrafted = Config.AllowCraftedIngredientsInPlan;
        if (ImGui.Checkbox("Planner may pick recipes that need crafted ingredients", ref allowCrafted))
        {
            Config.AllowCraftedIngredientsInPlan = allowCrafted;
            Config.Save();
            this.planner = null;
        }

        HelpMarker("Off: the planner strongly prefers recipes made only from vendor and gathered materials. On: recipes using ingots, lumber etc. are fine, since you'll craft those for EXP too.");

        var farming = (int)Config.Farming;
        ImGui.SetNextItemWidth(Scaled(260));
        if (ImGui.Combo("Monster drops", ref farming, FarmModeLabels, FarmModeLabels.Length))
        {
            Config.Farming = (FarmMode)farming;
            Config.Save();
            ShoppingCache.Invalidate();
        }

        HelpMarker("Whether to farm ingredients that monsters drop on one of your combat jobs. Buying from a vendor is nearly always quicker, so by default only drops that no vendor sells are farmed.");

        var profit = Config.MinListingProfit;
        ImGui.SetNextItemWidth(Scaled(120));
        if (ImGui.InputInt("Least extra gil worth a market listing", ref profit))
        {
            Config.MinListingProfit = Math.Clamp(profit, 0, 10_000_000);
            Config.Save();
        }

        HelpMarker("The Surplus tab suggests listing an item only if it earns at least this much more than selling it to a vendor.");

        var listings = Config.MaxListings;
        ImGui.SetNextItemWidth(Scaled(120));
        if (ImGui.InputInt("Most market listings to suggest", ref listings))
        {
            Config.MaxListings = Math.Clamp(listings, 0, 200);
            Config.Save();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Yellow, "What Hand Me Downs has learned");
        ImGui.TextWrapped("Every craft or gather you do on a DoH/DoL job is recorded as a fraction of a level, so plans can tell you how many actions are left. Quest, leve and delivery rewards are ignored.");

        if (Plugin.Exp.LastGain is { } last)
        {
            var job = Data.JobById(last.Job);
            ImGui.TextColored(Grey, $"Last gain: {last.Exp:N0} EXP on {job?.Abbreviation} ({last.Fraction:P1} of a level)");
        }

        if (!ImGui.BeginTable("##samples", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Job");
        ImGui.TableSetupColumn("Samples");
        ImGui.TableSetupColumn("Per action at your level");
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, Scaled(60));
        ImGui.TableHeadersRow();
        foreach (var job in LevelableJobs(true))
        {
            ImGui.PushID((int)job.ClassJobId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Text(job.Name);
            ImGui.TableNextColumn();
            ImGui.Text(Plugin.Exp.SampleCount(job.ClassJobId).ToString());
            ImGui.TableNextColumn();
            var f = Plugin.Exp.AverageFraction(job.ClassJobId, Plugin.Exp.Level(job.ClassJobId));
            ImGui.Text(f is > 0 ? $"{f.Value:P1} of a level" : "-");
            ImGui.TableNextColumn();
            if (Plugin.Exp.SampleCount(job.ClassJobId) > 0 && ImGui.SmallButton("Forget"))
                Plugin.Exp.Forget(job.ClassJobId);
            ImGui.PopID();
        }

        ImGui.EndTable();
    }
}
