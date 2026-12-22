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

    // The character the plan was last built for.
    private ulong roadmapCharacter;
    private string? roadmapError;
    private RoadmapStage? routeStage;
    private List<RouteStop> stageRoute = new();
    private bool routeByGatherer;

    private HashSet<uint> completed = new();
    private PlayerOrigin origin = new(0, 0);
    private QuestProgress? progress;
    private Dictionary<uint, int> held = new();
    private DateTime nextStatePoll = DateTime.MinValue;
    private int stateHash;
    private int builtStateHash;
    private DateTime lastBuild = DateTime.MinValue;
    private List<NextAction> nextActions = new();

    /// <summary>The next things to do, from the current stage and what the player holds.</summary>
    internal IReadOnlyList<NextAction> NextActions => this.nextActions;

    internal bool RoadmapBusy => this.roadmap == null;

    /// <summary>The jobs still below the first stage's target with their levels, lowest first, e.g. "CRP 12, BSM 13"; null when there is no stage.</summary>
    internal string? StageLine
    {
        get
        {
            if (this.roadmap is not { Count: > 0 } stages)
                return null;
            var stage = stages[0];
            var jobs = stage.Crafters.Select(c => c.Job)
                .Concat(stage.Gatherers.Where(g => g.Target > g.StartLevel).Select(g => g.Job))
                .Select(j => (j.Abbreviation, Level: Plugin.Exp.Level(j.ClassJobId)))
                .Where(j => j.Level < stage.Target)
                .OrderBy(j => j.Level)
                .Select(j => j.Level > 0 ? $"{j.Abbreviation} {j.Level}" : $"{j.Abbreviation} locked")
                .ToList();
            return jobs.Count == 0 ? null : $"Stage to level {stage.Target}: {string.Join(", ", jobs)}";
        }
    }

    /// <summary>Kept until the next poll, so its answers are only worked out once.</summary>
    internal QuestProgress Progress => this.progress ??= new QuestProgress(Data, this.completed, this.origin);

    /// <summary>
    /// Keeps the plan in step with the game: rebuilds when options, levels, quests, EXP or inventory
    /// change, but not in the middle of a craft, a gathering node or a fight. Call every frame a window needs it.
    /// </summary>
    internal void UpdateRoadmap()
    {
        this.CollectRoadmap();
        var now = DateTime.UtcNow;
        if (now >= this.nextStatePoll)
        {
            this.nextStatePoll = now.AddSeconds(2);
            this.completed = Plugin.CompletedQuests();
            this.origin = Plugin.Origin();
            this.progress = null;
            this.held = Plugin.InventorySnapshot();
            var hash = new HashCode();
            hash.Add(this.completed.Count);
            hash.Add(this.origin);
            foreach (var (id, n) in this.held.OrderBy(kv => kv.Key))
            {
                hash.Add(id);
                hash.Add(n);
            }

            foreach (var job in Data.Jobs)
                hash.Add(Plugin.Exp.Exp(job.ClassJobId));
            this.stateHash = hash.ToHashCode();
            this.RefreshNextActions();
        }

        var signature = this.RoadmapSignature();
        var optionsChanged = signature != this.roadmapSignature && signature != this.roadmapTaskSignature;
        var busy = Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Crafting]
            || Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Gathering]
            || Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        var stateChanged = this.stateHash != this.builtStateHash && !busy && now - this.lastBuild > TimeSpan.FromSeconds(5);
        if (optionsChanged || stateChanged || (this.roadmap == null && this.roadmapError == null))
            this.BuildRoadmap();
    }

    private void RefreshNextActions()
    {
        this.nextActions = this.roadmap is { Count: > 0 } stages
            ? new NextSteps(Data, stages[0], this.Progress, Plugin.Exp.Level, id => this.held.GetValueOrDefault(id), Plugin.Fighters(), Plugin.ClientState.TerritoryType).Build()
            : new List<NextAction>();
    }

    private string RoadmapSignature()
    {
        // Rebuild when options or any selected job's level change.
        var levels = string.Join(",", Config.RoadmapJobs.OrderBy(j => j).Select(j => $"{j}:{Plugin.Exp.Level(j)}"));
        return $"{Plugin.PlayerState.ContentId}|{Config.RoadmapGoal}|{Config.RoadmapBracket}|{Config.RoadmapGatherVendorItems}|{Config.RoadmapGear}|{Config.ItemsPerGather}|{Config.DefaultCraftsPerLevel}|{Config.DefaultGathersPerLevel}|{Config.AllowCraftedIngredientsInPlan}|{Config.Farming}|{FarmRoute.BestLevel(Plugin.Fighters())}|{levels}";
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
            CompletedQuests = this.completed,
            Origin = this.origin,
            IncludeGear = Config.RoadmapGear,
            Farming = Config.Farming,
            CombatLevel = FarmRoute.BestLevel(Plugin.Fighters()),
        };
        var planner = this.Planner;
        this.roadmapTaskSignature = this.RoadmapSignature();
        this.roadmapCharacter = Plugin.PlayerState.ContentId;
        this.builtStateHash = this.stateHash;
        this.lastBuild = DateTime.UtcNow;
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

        // Only the current stage's ticks are kept, so a later pass over the same level starts unticked.
        var first = this.roadmap.FirstOrDefault();
        // Other characters' ticks are left alone; keys from before ticks were kept per character start with "t".
        var prefix = first != null ? $"{TickScope(first)}:" : null;
        var mine = $"c{Plugin.PlayerState.ContentId}:";
        var stale = Config.RoadmapDone
            .Where(k => k.StartsWith('t') || (k.StartsWith(mine, StringComparison.Ordinal) && (prefix == null || !k.StartsWith(prefix, StringComparison.Ordinal))))
            .ToList();
        if (stale.Count > 0 && Plugin.PlayerState.IsLoaded && this.roadmapCharacter == Plugin.PlayerState.ContentId)
        {
            Config.RoadmapDone.ExceptWith(stale);
            Config.Save();
        }

        currentStage = first;
        this.roadmapSignature = this.roadmapTaskSignature;
        this.RefreshNextActions();
    }

    private void DrawRoadmap()
    {
        ImGui.TextWrapped("Level all your crafters and gatherers together, lowest first. Each stage ends on a class quest level and brings every job below it up to that level: buy, gather, craft, then hand in the quests. Materials you gather and intermediates you craft are used by the other jobs, so little goes to waste.");
        ImGui.TextColored(Grey, "Names in blue drop from monsters: click one to plan farming it.");
        ImGui.Spacing();

        this.DrawRoadmapOptions();
        this.UpdateRoadmap();
        ImGui.SameLine();
        if (ImGui.SmallButton("Refresh") && this.roadmapTask == null)
            this.BuildRoadmap();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Re-plan from your current levels and inventory. It also refreshes on its own as you level, craft, gather and finish quests.");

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

        this.DrawNextSteps(4);
        ImGui.Separator();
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

    private void DrawRoadmapOptions()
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

        ImGui.SameLine();
        var gear = Config.RoadmapGear;
        if (ImGui.Checkbox("Plan gear", ref gear))
        {
            Config.RoadmapGear = gear;
            changed = true;
        }

        HelpMarker("Adds gear upgrades to each stage. Your crafters make them where they can, and those crafts count toward the EXP they need.");

        ImGui.Text("Jobs:");
        foreach (var job in LevelableJobs(true))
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
        foreach (var job in LevelableJobs(true).Where(j => Config.RoadmapJobs.Contains(j.ClassJobId)))
        {
            var lv = Plugin.Exp.Level(job.ClassJobId);
            var exp = Plugin.Exp.Exp(job.ClassJobId);
            var need = Math.Max(1, Data.ExpForLevel(lv));
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            Icon(job.IconId);
            ImGui.SameLine();
            ImGui.Text($"{job.Abbreviation} {lv}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(job.Name);
            ImGui.TableNextColumn();
            var overall = Config.RoadmapGoal > 1 ? Math.Clamp((lv - 1 + (exp / (float)need)) / (Config.RoadmapGoal - 1), 0, 1) : 1;
            ImGui.ProgressBar(overall, new Vector2(-1, ImGui.GetTextLineHeight()), lv == 0 ? "not unlocked" : $"{lv} / {Config.RoadmapGoal}");
            ImGui.TableNextColumn();
            if (lv >= Config.RoadmapGoal)
                ImGui.TextColored(Green, "done");
            else if (lv == 0)
            {
                ImGui.TextColored(Grey, "unlock it first");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("The next-step list shows the guild quest that unlocks it.");
            }
            else if (current.Waiting.Contains(job))
                ImGui.TextColored(Grey, $"waiting for others at {lv}");
            else
                ImGui.Text($"this stage: → {current.Target}");
        }

        ImGui.EndTable();
    }

    /// <summary>Where a stage's ticks are kept: per character, so an alt at the same stage starts with its own.</summary>
    private static string TickScope(RoadmapStage stage) => $"c{Plugin.PlayerState.ContentId}:t{stage.Target}";

    private bool StepCheck(RoadmapStage stage, string step, string label)
    {
        var key = $"{TickScope(stage)}:{step}";
        var done = Config.RoadmapDone.Contains(key);
        if (ImGui.Checkbox($"##{key}", ref done))
        {
            if (done)
                Config.RoadmapDone.Add(key);
            else
                Config.RoadmapDone.Remove(key);
            Config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Tick when you've done this step. It folds away, and the ticks reset with the next stage.");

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
            Config.ShoppingList.RemoveAll(e => e.Origin.StartsWith("Roadmap", StringComparison.Ordinal));
            Config.ShoppingList.AddRange(stage.ToEntries());
            Config.Save();
            ShoppingCache.Invalidate();
        }

        HelpMarker("Replaces any earlier roadmap stage on the Shopping List, so you get live inventory tracking and the other list tools for this stage.");

        foreach (var note in stage.Notes)
            ImGui.TextColored(Red, note);

        foreach (var (quest, blocker) in stage.BlockedQuests)
        {
            var job = Data.JobById(quest.ClassJobId);
            ImGui.TextWrapped($"{job?.Abbreviation} quest \"{quest.Name}\" (level {quest.Level}) needs \"{blocker.Name}\" first, so its EXP isn't counted.");
        }

        if (stage.Quests.Count > 0 && this.StepCheck(stage, "quests", $"Class quests in this stage ({stage.Quests.Count})"))
            this.DrawStageQuests(stage);
        if (stage.Gear.Count > 0 && this.StepCheck(stage, "gear", $"Gear upgrades ({stage.Gear.Count(g => g.Recipe != null)} to craft, {stage.Gear.Count(g => g.Recipe == null)} to buy)"))
            this.DrawStageGear(stage);

        // Step 1 - buy
        var buy = stage.ToBuy.Where(m => m.Remaining > 0).OrderBy(m => m.Source).ThenBy(m => Data.ItemName(m.ItemId)).ToList();
        var gil = buy.Where(m => m.Source == MaterialSource.Vendor).Sum(m => (long)m.Remaining * (Data.Item(m.ItemId)?.VendorPrice ?? 0));
        if (this.StepCheck(stage, "buy", $"1. Buy ({buy.Count} items, about {gil:N0} gil from vendors)"))
        {
            if (buy.Count == 0)
                ImGui.TextColored(Grey, "Nothing to buy.");
            else
                this.DrawMaterialTable(MaterialSource.Vendor, buy, TickScope(stage));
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

                DrawRoute($"stage{stage.Index}", this.stageRoute, TickScope(stage));
                foreach (var g in stage.Gatherers)
                {
                    if (g.Job.Kind == JobKind.Fisher)
                        this.DrawGathererWork(g);
                    else if (g.Target > g.StartLevel)
                        this.DrawGatherTopUp(g);
                }
            }
            else
            {
                foreach (var g in stage.Gatherers)
                    this.DrawGathererWork(g);
            }
            var crystals = stage.Crystals.Where(m => m.Remaining > 0).ToList();
            if (crystals.Count > 0)
            {
                ImGui.TextColored(Grey, "Shards and crystals (also on the route above; buy them if you'd rather not gather):");
                this.DrawMaterialTable(MaterialSource.Crystal, crystals, TickScope(stage));
            }
        }

        // Monster drops, on a combat job
        var farm = stage.ToFarm.Where(m => m.Remaining > 0).ToList();
        if (farm.Count > 0 && this.StepCheck(stage, "farm", $"Farm monsters ({farm.Count} items, on a combat job)"))
        {
            if (ImGui.Button("Open these as a checklist"))
                Plugin.Farming.Add(farm.Select(m => (m.ItemId, m.Needed)));
            HelpMarker("Opens a small window you can keep on screen while you fight. Items are ticked off as you loot them.");
            DrawFarmStops($"stage{stage.Index}", farm);
        }

        // Step 3 - intermediates
        var inter = stage.Resolved.Crafts.Where(c => c.ForOthers > 0).ToList();
        if (inter.Count > 0 && this.StepCheck(stage, "inter", $"3. Craft intermediates ({inter.Sum(c => c.ForOthers)} crafts)"))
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
            ImGui.BulletText("Turn in Grand Company supply/provisioning missions daily (HQ = double EXP).");
            ImGui.BulletText("Use leve allowances on your lowest jobs - see the Guide tab for leves at each job's level.");
            ImGui.BulletText("Equip the new gear you made: open the Character window and use Recommended Gear on each job.");
            ImGui.BulletText("Spare crafts and materials: the Surplus tab says what to keep, hand in, sell or list.");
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
                ImGui.TableSetupColumn("Level", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
                ImGui.TableSetupColumn("Where (click to flag)", ImGuiTableColumnFlags.WidthStretch, 4);
                foreach (var m in g.Materials)
                {
                    var nodeLevel = Data.GatherLevel(m.ItemId);
                    ImGui.PushID((int)m.ItemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ItemLabel(m.ItemId);
                    ImGui.TableNextColumn();
                    ImGui.TextColored(m.Remaining == 0 ? Green : m.Have > 0 ? Yellow : Red, $"{m.Needed} / {m.Have}");
                    ImGui.TableNextColumn();
                    var reachable = Plugin.Exp.Level(g.Job.ClassJobId) >= nodeLevel;
                    ImGui.TextColored(reachable ? Green : Yellow, nodeLevel.ToString());
                    if (!reachable && ImGui.IsItemHovered())
                        ImGui.SetTooltip($"Unlocks when {g.Job.Abbreviation} reaches {nodeLevel} during this stage - gather the others first.");
                    ImGui.TableNextColumn();
                    if (Data.Gatherables.TryGetValue(m.ItemId, out var src))
                        this.DrawLocations(src, Plugin.Exp.Level(g.Job.ClassJobId), 2);
                    else if (Data.Fishables.TryGetValue(m.ItemId, out var holes))
                        DrawHoles(holes, 2);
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
                ImGui.TextColored(Yellow, $"Materials cover ≈ {g.GathersCovered} of the ≈ {g.GathersNeeded}{star} gathers {g.Job.Abbreviation} needs. Top up with ≈ {g.TopUp} more at your best {(g.Job.Kind == JobKind.Fisher ? "fishing hole" : "node")}.");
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
            ImGui.SameLine();
            if (ImGui.SmallButton("Log"))
                Plugin.OpenRecipe(c.Recipe.RecipeId);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Open this recipe in the crafting log.");
            ImGui.TableNextColumn();
            ImGui.Text(c.ForOthers.ToString());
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
        var credited = c.Credited > 0 ? $" ({c.Credited} more covered by intermediates, gear and quest items)" : string.Empty;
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
                ImGui.SameLine();
                if (ImGui.SmallButton("Log"))
                    Plugin.OpenRecipe(s.Recipe.RecipeId);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Open this recipe in the crafting log.");
                ImGui.PopID();
                ImGui.TableNextColumn();
                var star = s.QuantityIsLearned ? string.Empty : "*";
                if (s.CoveredByQuest)
                    ImGui.TextColored(Green, "covered by class quest EXP");
                else if (s.Quantity == 0 && s.Credited > 0)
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
        var gil = stage.ToBuy.Where(m => m.Source == MaterialSource.Vendor).Sum(m => (long)m.Remaining * (Data.Item(m.ItemId)?.VendorPrice ?? 0));
        if (ImGui.TreeNode($"Stage {stage.Index}: to level {stage.Target}###st{stage.Index}"))
        {
            foreach (var g in stage.Gatherers.Where(g => g.Target > g.StartLevel))
                ImGui.BulletText($"{g.Job.Abbreviation} {g.StartLevel} → {g.Target}: {g.Materials.Sum(m => m.Remaining)} materials (≈ {g.GathersFromMaterials} gathers) + ≈ {g.TopUp} top-up");
            foreach (var c in stage.Crafters)
                ImGui.BulletText($"{c.Job.Abbreviation} {c.StartLevel} → {c.Target}: {c.Crafts} crafts{(c.Credited > 0 ? $" (+{c.Credited} via intermediates)" : string.Empty)}");
            if (stage.Quests.Count > 0)
                ImGui.BulletText($"Class quests: {string.Join(", ", stage.Quests.Select(q => $"{q.Job.Abbreviation} {q.Quest.Level}"))}");
            if (stage.Gear.Count > 0)
                ImGui.BulletText($"Gear: {stage.Gear.Count(g => g.Recipe != null)} pieces to craft, {stage.Gear.Count(g => g.Recipe == null)} to buy");
            if (stage.ToFarm.Any(m => m.Remaining > 0))
                ImGui.BulletText($"Farm: {string.Join(", ", stage.ToFarm.Where(m => m.Remaining > 0).Select(m => $"{m.Remaining} {Data.ItemName(m.ItemId)}"))}");
            ImGui.BulletText($"Buy: {stage.ToBuy.Count(m => m.Remaining > 0)} items, about {gil:N0} gil from vendors");
            if (stage.Waiting.Count > 0)
                ImGui.TextColored(Grey, $"Waiting: {string.Join(", ", stage.Waiting.Select(j => j.Abbreviation))}");
            ImGui.TreePop();
        }

        ImGui.PopID();
    }
}
