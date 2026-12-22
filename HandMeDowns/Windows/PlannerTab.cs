using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private uint plannerJob;
    private int plannerFrom;
    private int plannerTo;
    private List<PlanStep>? craftPlan;
    private List<GatherStep>? gatherPlan;
    private LevelingPlanner? planner;

    private LevelingPlanner Planner => this.planner ??= new LevelingPlanner(Data, Plugin.Exp, Config);

    private void BuildPlan()
    {
        var job = Data.JobById(this.plannerJob);
        if (job == null)
            return;

        this.plannerFrom = Math.Clamp(this.plannerFrom, 1, Data.MaxLevel - 1);
        this.plannerTo = Math.Clamp(this.plannerTo, this.plannerFrom + 1, Data.MaxLevel);

        // Only count EXP already earned if we're planning from the job's real level.
        var realLevel = Plugin.Exp.Level(job.ClassJobId);
        var expNow = realLevel == this.plannerFrom ? Plugin.Exp.Exp(job.ClassJobId) : 0;

        if (job.Kind == JobKind.Crafter)
        {
            this.craftPlan = this.Planner.BuildCraftPlan(job, this.plannerFrom, expNow, this.plannerTo);
            this.gatherPlan = null;
        }
        else
        {
            this.gatherPlan = this.Planner.BuildGatherPlan(job, this.plannerFrom, expNow, this.plannerTo);
            this.craftPlan = null;
        }
    }

    private void DrawPlanner()
    {
        if (this.plannerJob == 0)
        {
            this.plannerJob = DefaultJob(j => j.Kind != JobKind.Fisher, 8);
            this.plannerFrom = Math.Max(1, Plugin.Exp.Level(this.plannerJob));
            this.plannerTo = Math.Min(Data.MaxLevel, ((this.plannerFrom / 5) + 1) * 5);
        }

        var changed = JobCombo("##plannerJob", ref this.plannerJob, false);
        if (changed)
        {
            this.plannerFrom = Math.Max(1, Plugin.Exp.Level(this.plannerJob));
            this.plannerTo = Math.Min(Data.MaxLevel, ((this.plannerFrom / 5) + 1) * 5);
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(90));
        changed |= ImGui.InputInt("from##from", ref this.plannerFrom);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(90));
        changed |= ImGui.InputInt("to##to", ref this.plannerTo);
        ImGui.SameLine();
        if (ImGui.Button("Plan it") || changed || (this.craftPlan == null && this.gatherPlan == null))
            this.BuildPlan();

        var job = Data.JobById(this.plannerJob);
        if (job == null)
            return;

        ImGui.Spacing();
        if (this.craftPlan != null)
            this.DrawCraftPlan(job, this.craftPlan);
        else if (this.gatherPlan != null)
            this.DrawGatherPlan(job, this.gatherPlan);
    }

    private void DrawCraftPlan(JobInfo job, List<PlanStep> plan)
    {
        var total = plan.Sum(s => s.Recipe != null ? s.Quantity : 0);
        var anyGuess = plan.Any(s => !s.QuantityIsLearned);
        ImGui.TextWrapped($"{plan.Count} level(s), about {total} crafts. Recipes are picked at your level, favouring vendor and gatherable materials and results that feed later recipes. Swap any recipe from its drop-down.");
        if (anyGuess)
        {
            ImGui.TextColored(Yellow, $"Craft counts marked * are a rough guess ({Config.DefaultCraftsPerLevel}/level).");
            HelpMarker("Hand Me Downs learns how much EXP your crafts give as you play and replaces the guess with a real estimate. HQ results, buffs and rested EXP all make the real number lower. You can change the default in Settings.");
        }

        if (ImGui.Button("Send plan to shopping list"))
        {
            var origin = $"Plan {job.Abbreviation} {this.plannerFrom}-{this.plannerTo}";
            Config.ShoppingList.RemoveAll(e => e.Origin == origin);
            foreach (var s in plan.Where(s => s.Recipe != null && s.Quantity > 0))
                AddToShoppingList(s.Recipe!.ResultItemId, s.Quantity * s.Recipe.AmountResult, origin, s.Recipe.RecipeId);
            this.pendingTab = MainTab.Shopping;
        }

        HelpMarker("Adds every planned craft to the shopping list, which works out the raw materials and where to get them. Re-sending the same plan replaces it rather than doubling it.");

        if (!ImGui.BeginTable("##craftPlan", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, Scaled(28));
        ImGui.TableSetupColumn("Recipe", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthFixed, Scaled(95));
        ImGui.TableSetupColumn("Materials", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableHeadersRow();

        foreach (var step in plan)
        {
            ImGui.PushID(step.Level);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(step.Level.ToString());

            ImGui.TableNextColumn();
            if (step.Recipe == null)
            {
                ImGui.TextColored(Grey, "no normal recipe at this level");
            }
            else
            {
                Icon(Data.Item(step.Recipe.ResultItemId)?.IconId ?? 0);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##recipe", RecipeLabel(step.Recipe)))
                {
                    foreach (var alt in step.Alternatives)
                    {
                        if (ImGui.Selectable(RecipeLabel(alt), alt.RecipeId == step.Recipe.RecipeId))
                        {
                            step.Recipe = alt;
                            step.Why = this.Planner.Explain(alt);
                        }

                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip(this.Planner.Explain(alt));
                    }

                    ImGui.EndCombo();
                }

                if (ImGui.IsItemHovered())
                    ItemTooltip(step.Recipe.ResultItemId);
            }

            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(Scaled(70));
            var q = step.Quantity;
            if (ImGui.InputInt("##qty", ref q, 0, 0))
                step.Quantity = Math.Max(0, q);
            if (!step.QuantityIsLearned)
            {
                ImGui.SameLine();
                ImGui.TextColored(Yellow, "*");
            }

            ImGui.TableNextColumn();
            if (step.Recipe != null)
            {
                ImGui.TextWrapped(string.Join(", ", step.Recipe.Ingredients.Select(i => $"{i.Amount}x {Data.ItemName(i.ItemId)}")));
                DrawFarmable("ingredients", step.Recipe.Ingredients.Select(i => (i.ItemId, i.Amount * Math.Max(1, step.Quantity))));
                ImGui.TextColored(Grey, step.Why);
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private static string RecipeLabel(RecipeInfo r)
    {
        var name = Data.ItemName(r.ResultItemId);
        var amount = r.AmountResult > 1 ? $" (makes {r.AmountResult})" : string.Empty;
        return $"{name}{amount}  [lv {r.Level}]";
    }

    private void DrawGatherPlan(JobInfo job, List<GatherStep> plan)
    {
        ImGui.TextWrapped("Gather at the highest regular node you can reach. Anything on your shopping list is marked - collect your own crafting materials while you level.");
        if (plan.Any(s => !s.GathersIsLearned))
        {
            ImGui.TextColored(Yellow, $"Gather counts marked * are a rough guess ({Config.DefaultGathersPerLevel}/level).");
            HelpMarker("Each item you pick from a node counts as one gather. Hand Me Downs learns the real EXP per gather as you play.");
        }

        var wanted = ShoppingCache.Get().Materials;

        if (!ImGui.BeginTable("##gatherPlan", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, Scaled(28));
        ImGui.TableSetupColumn("Node lv", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
        ImGui.TableSetupColumn("Gathers", ImGuiTableColumnFlags.WidthFixed, Scaled(60));
        ImGui.TableSetupColumn("Good targets (click a zone to flag it)", ImGuiTableColumnFlags.WidthStretch, 4);
        ImGui.TableHeadersRow();

        foreach (var step in plan)
        {
            ImGui.PushID(step.Level);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Text(step.Level.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(step.NodeLevel.ToString());
            ImGui.TableNextColumn();
            ImGui.Text($"{step.Gathers}{(step.GathersIsLearned ? string.Empty : "*")}");
            ImGui.TableNextColumn();

            // Shopping-list items first, then a few others.
            var items = step.Items
                .OrderByDescending(i => wanted.ContainsKey(i.ItemId))
                .Take(4);
            foreach (var g in items)
            {
                ImGui.PushID((int)g.ItemId);
                ItemLabel(g.ItemId);
                if (wanted.TryGetValue(g.ItemId, out var need) && need.Remaining > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Green, $"(need {need.Remaining})");
                }

                var loc = g.Locations.FirstOrDefault(l => !l.Timed && l.NodeLevel == step.NodeLevel);
                if (loc != null)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"{loc.PlaceName} ({loc.MapX:0.0}, {loc.MapY:0.0})"))
                        OpenMap(loc);
                }

                ImGui.PopID();
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }
}
