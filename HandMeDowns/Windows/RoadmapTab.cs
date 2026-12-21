using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private List<RoadmapStage>? roadmap;
    private string roadmapSignature = string.Empty;
    private System.Threading.Tasks.Task<List<RoadmapStage>>? roadmapTask;
    private string roadmapTaskSignature = string.Empty;
    private string? roadmapError;
    private RoadmapStage? routeStage;
    private List<RouteStop> stageRoute = new();
    private bool routeByGatherer;

    private string RoadmapSignature()
    {
        // Rebuild when options or any selected job's level change.
        var levels = string.Join(",", Config.RoadmapJobs.OrderBy(j => j).Select(j => $"{j}:{Plugin.Exp.Level(j)}"));
        return $"{Config.RoadmapGoal}|{Config.RoadmapBracket}|{Config.RoadmapGatherVendorItems}|{Config.ItemsPerGather}|{Config.DefaultCraftsPerLevel}|{Config.DefaultGathersPerLevel}|{levels}";
    }

    /// <summary>
    /// Starts a background rebuild. Game state (levels, EXP, inventory) is copied here on the
    /// UI thread; the planner itself only touches those copies.
    /// </summary>
    private void BuildRoadmap()
    {
        if (this.roadmapTask is { IsCompleted: false })
            return;

        var allJobs = Data.Jobs.Select(j => j.ClassJobId).ToList();
        var levels = allJobs.ToDictionary(j => j, j => Plugin.Exp.Level(j));
        var exps = allJobs.ToDictionary(j => j, j => Plugin.Exp.Exp(j));
        var inv = Plugin.InventorySnapshot();
        var options = new RoadmapOptions
        {
            Goal = Config.RoadmapGoal,
            Jobs = Config.RoadmapJobs.ToList(),
            Bracket = Config.RoadmapBracket,
            GatherVendorItems = Config.RoadmapGatherVendorItems,
            ItemsPerGather = Config.ItemsPerGather,
        };
        var planner = this.Planner;
        this.roadmapTaskSignature = this.RoadmapSignature();
        this.roadmapError = null;
        this.roadmapTask = System.Threading.Tasks.Task.Run(() =>
            new RoadmapPlanner(
                Data,
                planner,
                Config,
                j => levels.GetValueOrDefault(j),
                j => exps.GetValueOrDefault(j),
                i => inv.GetValueOrDefault(i)).Build(options));
    }

    private void CollectRoadmap()
    {
        if (this.roadmapTask is not { IsCompleted: true } task)
            return;
        this.roadmapTask = null;
        if (task.IsFaulted)
        {
            this.roadmapError = task.Exception?.GetBaseException().Message;
            Plugin.Log.Error(task.Exception!, "Roadmap build failed");
            return;
        }

        this.roadmap = task.Result;
        this.roadmapSignature = this.roadmapTaskSignature;
    }

    private void DrawRoadmap()
    {
        ImGui.TextWrapped("Level all your crafters and gatherers together, lowest first. Each stage brings every job below the stage target up to it: buy, gather, craft intermediates, then craft at level. Materials you gather and intermediates you craft are used by the other jobs, so little goes to waste.");
        ImGui.Spacing();

        this.CollectRoadmap();
        var optionsChanged = this.DrawRoadmapOptions();
        var signature = this.RoadmapSignature();
        if (optionsChanged || (signature != this.roadmapSignature && signature != this.roadmapTaskSignature))
            this.BuildRoadmap();
        else if (this.roadmapTask == null && this.roadmap == null && this.roadmapError == null)
            this.BuildRoadmap();

        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh") && this.roadmapTask == null)
            this.BuildRoadmap();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Re-plan from your current levels and inventory. It also refreshes on its own when a selected job levels up.");

        if (this.roadmapError != null)
            ImGui.TextColored(Red, $"Couldn't build the roadmap: {this.roadmapError}");
        if (this.roadmapTask != null)
            ImGui.TextColored(Grey, "Working out the best route…");
        if (this.roadmap == null)
            return;

        if (this.roadmap.Count == 0)
        {
            ImGui.TextColored(Green, $"Every selected job is already level {Config.RoadmapGoal} or higher. Raise the goal to keep going.");
            return;
        }

        this.DrawRoadmapOverview(this.roadmap);
        ImGui.Separator();

        var current = this.roadmap[0];
        this.DrawStage(current, true);

        if (this.roadmap.Count > 1 && ImGui.CollapsingHeader($"Later stages ({this.roadmap.Count - 1})###later"))
        {
            foreach (var stage in this.roadmap.Skip(1))
                this.DrawStageSummary(stage);
        }
    }

    private bool DrawRoadmapOptions()
    {
        var changed = false;
        var goal = Config.RoadmapGoal;
        ImGui.SetNextItemWidth(Scaled(100));
        if (ImGui.InputInt("Goal level##rmGoal", ref goal))
        {
            Config.RoadmapGoal = Math.Clamp(goal, 2, Data.MaxLevel);
            changed = true;
        }

        ImGui.SameLine();
        var bracket = Config.RoadmapBracket;
        ImGui.SetNextItemWidth(Scaled(100));
        if (ImGui.InputInt("Stage size##rmBracket", ref bracket))
        {
            Config.RoadmapBracket = Math.Clamp(bracket, 1, 20);
            changed = true;
        }

        HelpMarker("Stages end on multiples of this many levels. 5 matches gear upgrades, leve brackets and gathering node tiers.");
        ImGui.SameLine();
        var gatherVendor = Config.RoadmapGatherVendorItems;
        if (ImGui.Checkbox("Gather vendor items too", ref gatherVendor))
        {
            Config.RoadmapGatherVendorItems = gatherVendor;
            changed = true;
        }

        HelpMarker("Gather materials yourself even when an NPC sells them. Slower than buying, but levels your gatherers with the same effort.");

        ImGui.Text("Jobs:");
        foreach (var job in LevelableJobs())
        {
            ImGui.SameLine();
            var on = Config.RoadmapJobs.Contains(job.ClassJobId);
            if (ImGui.Checkbox($"{job.Abbreviation}##rmjob{job.ClassJobId}", ref on))
            {
                if (on)
                    Config.RoadmapJobs.Add(job.ClassJobId);
                else
                    Config.RoadmapJobs.Remove(job.ClassJobId);
                changed = true;
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{job.Name} - level {Plugin.Exp.Level(job.ClassJobId)}");
        }

        if (changed)
            Config.Save();
        return changed;
    }

    private void DrawRoadmapOverview(List<RoadmapStage> stages)
    {
        var current = stages[0];
        var totalCrafts = stages.Sum(s => s.Crafters.Sum(c => c.Crafts));
        var totalGathers = stages.Sum(s => s.Gatherers.Sum(g => g.GathersFromMaterials + g.TopUp));
        ImGui.TextColored(Yellow, $"{stages.Count} stage(s) to level {Config.RoadmapGoal}: about {totalCrafts:N0} crafts and {totalGathers:N0} gathers in total.");

        if (!ImGui.BeginTable("##rmJobs", 3, ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(140));
        ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, Scaled(170));
        foreach (var job in LevelableJobs().Where(j => Config.RoadmapJobs.Contains(j.ClassJobId)))
        {
            var lv = Plugin.Exp.Level(job.ClassJobId);
            var exp = Plugin.Exp.Exp(job.ClassJobId);
            var need = Math.Max(1, Data.ExpForLevel(lv));
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            Icon(job.IconId);
            ImGui.SameLine();
            ImGui.Text($"{job.Abbreviation} {lv}");
            ImGui.TableNextColumn();
            var overall = Config.RoadmapGoal > 1 ? Math.Clamp((lv - 1 + (exp / (float)need)) / (Config.RoadmapGoal - 1), 0, 1) : 1;
            ImGui.ProgressBar(overall, new Vector2(-1, ImGui.GetTextLineHeight()), $"{lv} / {Config.RoadmapGoal}");
            ImGui.TableNextColumn();
            if (lv >= Config.RoadmapGoal)
                ImGui.TextColored(Green, "done");
            else if (current.Waiting.Contains(job))
                ImGui.TextColored(Grey, $"waiting for others at {lv}");
            else
                ImGui.Text($"this stage: → {current.Target}");
        }

        ImGui.EndTable();
    }

    private bool StepCheck(RoadmapStage stage, string step, string label)
    {
        var key = $"t{stage.Target}:{step}";
        var done = Config.RoadmapDone.Contains(key);
        if (ImGui.Checkbox($"##{key}", ref done))
        {
            if (done)
                Config.RoadmapDone.Add(key);
            else
                Config.RoadmapDone.Remove(key);
            Config.Save();
        }

        ImGui.SameLine();
        return ImGui.CollapsingHeader($"{label}###{key}", done ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen);
    }

    private void DrawStage(RoadmapStage stage, bool isCurrent)
    {
        var jobs = string.Join(", ", stage.Gatherers.Where(g => g.Target > g.StartLevel).Select(g => g.Job.Abbreviation)
            .Concat(stage.Crafters.Select(c => c.Job.Abbreviation)));
        ImGui.TextColored(Yellow, $"Stage {stage.Index}: bring {jobs} to level {stage.Target}");

        if (ImGui.Button("Send this stage to the Shopping List"))
        {
            Config.ShoppingList.RemoveAll(e => e.Origin.StartsWith("Roadmap stage", StringComparison.Ordinal));
            Config.ShoppingList.AddRange(stage.ToEntries());
            Config.Save();
            ShoppingCache.Invalidate();
        }

        HelpMarker("Replaces any earlier roadmap stage on the Shopping List, so you get live inventory tracking and the other list tools for this stage.");

        foreach (var note in stage.Notes)
            ImGui.TextColored(Red, note);

        // Step 1 - buy
        var buy = stage.ToBuy.Where(m => m.Remaining > 0).OrderBy(m => m.Source).ThenBy(m => Data.ItemName(m.ItemId)).ToList();
        var gil = buy.Where(m => m.Source == MaterialSource.Vendor).Sum(m => (long)m.Remaining * (Data.Item(m.ItemId)?.VendorPrice ?? 0));
        if (this.StepCheck(stage, "buy", $"1. Buy ({buy.Count} items, about {gil:N0} gil from vendors)"))
        {
            if (buy.Count == 0)
                ImGui.TextColored(Grey, "Nothing to buy.");
            else
                this.DrawMaterialTable(MaterialSource.Vendor, buy);
        }

        // Step 2 - gather
        var gatherLabel = string.Join(", ", stage.Gatherers.Select(g => $"{g.Job.Abbreviation} {g.Materials.Sum(m => m.Remaining)} items"));
        if (this.StepCheck(stage, "gather", $"2. Gather ({gatherLabel})"))
        {
            if (ImGui.RadioButton("Route by zone", !this.routeByGatherer))
                this.routeByGatherer = false;
            ImGui.SameLine();
            if (ImGui.RadioButton("List by gatherer", this.routeByGatherer))
                this.routeByGatherer = true;

            if (!this.routeByGatherer)
            {
                if (this.routeStage != stage)
                {
                    this.routeStage = stage;
                    this.stageRoute = GatherRoute.Build(Data, stage.Gatherers.SelectMany(g =>
                        g.Materials.Select(m => new RouteRequest(m, g.Job, System.Math.Max(g.Target, g.StartLevel)))));
                }

                DrawRoute($"stage{stage.Index}", this.stageRoute);
                foreach (var g in stage.Gatherers.Where(g => g.Target > g.StartLevel))
                    this.DrawGatherTopUp(g);
            }
            else
            {
                foreach (var g in stage.Gatherers)
                    this.DrawGathererWork(g);
            }
            var crystals = stage.Crystals.Where(m => m.Remaining > 0).ToList();
            if (crystals.Count > 0)
            {
                ImGui.TextColored(Grey, "Shards and crystals (you'll pick many up while gathering; buy the rest):");
                this.DrawMaterialTable(MaterialSource.Crystal, crystals);
            }
        }

        // Step 3 - intermediates
        var inter = stage.Resolved.Crafts.Where(c => !c.IsTarget).ToList();
        if (inter.Count > 0 && this.StepCheck(stage, "inter", $"3. Craft intermediates ({inter.Sum(c => c.Crafts)} crafts)"))
        {
            ImGui.TextColored(Grey, "These feed the next step, and they give EXP to the crafter who makes them (already counted below).");
            this.DrawCraftList(inter);
        }

        // Step 4 - craft at level
        if (this.StepCheck(stage, "craft", $"{(inter.Count > 0 ? 4 : 3)}. Craft at level ({stage.Crafters.Sum(c => c.Crafts)} crafts)"))
        {
            foreach (var c in stage.Crafters.OrderBy(c => c.StartLevel))
                this.DrawCrafterWork(c);
        }

        // Step 5 - extras
        if (isCurrent && this.StepCheck(stage, "extra", $"{(inter.Count > 0 ? 5 : 4)}. Extra EXP and gear for level {stage.Target}"))
        {
            ImGui.BulletText("Do any class/job quests that unlocked in this bracket - they're big EXP.");
            ImGui.BulletText("Turn in Grand Company supply/provisioning missions daily (HQ = double EXP).");
            ImGui.BulletText("Use leve allowances on your lowest jobs - see the Guide tab for leves at each job's level.");
            ImGui.BulletText($"Upgrade DoH/DoL gear to level {stage.Target} pieces before the next stage.");
        }
    }

    private void DrawGathererWork(GathererWork g)
    {
        ImGui.PushID((int)g.Job.ClassJobId);
        Icon(g.Job.IconId);
        ImGui.SameLine();
        var levelText = g.Target > g.StartLevel ? $"{g.StartLevel} → {g.Target}" : $"{g.StartLevel} (helping out)";
        ImGui.TextColored(Yellow, $"{g.Job.Name} {levelText}");

        if (g.Materials.Count > 0)
        {
            if (ImGui.BeginTable("##gw", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Material", ImGuiTableColumnFlags.WidthStretch, 3);
                ImGui.TableSetupColumn("Need / Have", ImGuiTableColumnFlags.WidthFixed, Scaled(90));
                ImGui.TableSetupColumn("Node lv", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
                ImGui.TableSetupColumn("Where (click to flag)", ImGuiTableColumnFlags.WidthStretch, 4);
                foreach (var m in g.Materials)
                {
                    var src = Data.Gatherables[m.ItemId];
                    ImGui.PushID((int)m.ItemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ItemLabel(m.ItemId);
                    ImGui.TableNextColumn();
                    ImGui.TextColored(m.Remaining == 0 ? Green : m.Have > 0 ? Yellow : Red, $"{m.Needed} / {m.Have}");
                    ImGui.TableNextColumn();
                    var reachable = Plugin.Exp.Level(g.Job.ClassJobId) >= src.MinNodeLevel;
                    ImGui.TextColored(reachable ? Green : Yellow, src.MinNodeLevel.ToString());
                    if (!reachable && ImGui.IsItemHovered())
                        ImGui.SetTooltip($"Unlocks when {g.Job.Abbreviation} reaches {src.MinNodeLevel} during this stage - gather the others first.");
                    ImGui.TableNextColumn();
                    this.DrawLocations(src, Plugin.Exp.Level(g.Job.ClassJobId), 2);
                    ImGui.PopID();
                }

                ImGui.EndTable();
            }
        }

        this.DrawGatherTopUp(g);
        ImGui.Spacing();
        ImGui.PopID();
    }

    private void DrawGatherTopUp(GathererWork g)
    {
        if (g.Target > g.StartLevel)
        {
            Icon(g.Job.IconId);
            ImGui.SameLine();
            var star = g.GathersLearned ? string.Empty : "*";
            if (g.TopUp > 0)
            {
                ImGui.TextColored(Yellow, $"Materials cover ≈ {g.GathersFromMaterials} of the ≈ {g.GathersNeeded}{star} gathers {g.Job.Abbreviation} needs. Top up with ≈ {g.TopUp} more at your best node.");
                if (g.GetAhead.Count > 0)
                {
                    ImGui.TextColored(Grey, "Best top-up: get ahead on next stage's materials:");
                    foreach (var m in g.GetAhead)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Green, $"{Data.ItemName(m.ItemId)} x{m.Needed}");
                    }
                }
            }
            else
            {
                ImGui.TextColored(Green, $"Gathering these materials should take {g.Job.Abbreviation} to {g.Target} (≈ {g.GathersNeeded}{star} gathers).");
            }
        }
    }

    private void DrawCraftList(List<CraftStep> crafts)
    {
        if (!ImGui.BeginTable("##rmCrafts", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(70));
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        foreach (var c in crafts)
        {
            var job = Data.JobByCraftType(c.Recipe.CraftType);
            var lv = job != null ? Plugin.Exp.Level(job.ClassJobId) : 0;
            ImGui.PushID((int)c.Recipe.RecipeId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (job != null)
            {
                Icon(job.IconId);
                ImGui.SameLine();
            }

            ImGui.TextColored(lv >= c.Recipe.Level ? Green : Yellow, c.Recipe.Level.ToString());
            if (lv < c.Recipe.Level && ImGui.IsItemHovered())
                ImGui.SetTooltip($"Craft once {job?.Abbreviation} reaches {c.Recipe.Level} (part of this stage).");
            ImGui.TableNextColumn();
            ItemLabel(c.Recipe.ResultItemId);
            ImGui.TableNextColumn();
            ImGui.Text(c.Crafts.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(Plugin.InventoryCount(c.Recipe.ResultItemId).ToString());
            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawCrafterWork(CrafterWork c)
    {
        ImGui.PushID((int)c.Job.ClassJobId);
        Icon(c.Job.IconId);
        ImGui.SameLine();
        var credited = c.Credited > 0 ? $" ({c.Credited} more covered by intermediates)" : string.Empty;
        ImGui.TextColored(Yellow, $"{c.Job.Name} {c.StartLevel} → {c.Target}: {c.Crafts} crafts{credited}");

        if (ImGui.BeginTable("##cw", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, Scaled(28));
            ImGui.TableSetupColumn("Recipe", ImGuiTableColumnFlags.WidthStretch, 3);
            ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthStretch, 2);
            foreach (var s in c.Steps)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text(s.Level.ToString());
                ImGui.TableNextColumn();
                if (s.Recipe == null)
                {
                    ImGui.TextColored(Grey, "no normal recipe");
                    continue;
                }

                ImGui.PushID(s.Level);
                ItemLabel(s.Recipe.ResultItemId);
                ImGui.PopID();
                ImGui.TableNextColumn();
                var star = s.QuantityIsLearned ? string.Empty : "*";
                if (s.Quantity == 0 && s.Credited > 0)
                    ImGui.TextColored(Green, $"covered by intermediates ({s.Credited})");
                else
                    ImGui.Text($"{s.Quantity}{star}{(s.Credited > 0 ? $"  (+{s.Credited} from intermediates)" : string.Empty)}");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.PopID();
    }

    private void DrawStageSummary(RoadmapStage stage)
    {
        ImGui.PushID(stage.Index);
        var gil = stage.ToBuy.Where(m => m.Source == MaterialSource.Vendor).Sum(m => (long)m.Needed * (Data.Item(m.ItemId)?.VendorPrice ?? 0));
        if (ImGui.TreeNode($"Stage {stage.Index}: to level {stage.Target}###st{stage.Index}"))
        {
            foreach (var g in stage.Gatherers.Where(g => g.Target > g.StartLevel))
                ImGui.BulletText($"{g.Job.Abbreviation} {g.StartLevel} → {g.Target}: {g.Materials.Sum(m => m.Needed)} materials (≈ {g.GathersFromMaterials} gathers) + ≈ {g.TopUp} top-up");
            foreach (var c in stage.Crafters)
                ImGui.BulletText($"{c.Job.Abbreviation} {c.StartLevel} → {c.Target}: {c.Crafts} crafts{(c.Credited > 0 ? $" (+{c.Credited} via intermediates)" : string.Empty)}");
            ImGui.BulletText($"Buy: {stage.ToBuy.Count()} items, about {gil:N0} gil from vendors");
            if (stage.Waiting.Count > 0)
                ImGui.TextColored(Grey, $"Waiting: {string.Join(", ", stage.Waiting.Select(j => j.Abbreviation))}");
            ImGui.TreePop();
        }

        ImGui.PopID();
    }
}
