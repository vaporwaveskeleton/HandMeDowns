using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    /// <summary>The to-do list: the first action in full, then what follows it.</summary>
    internal void DrawNextSteps(int max, bool showMoreLine = true)
    {
        ImGui.TextColored(Yellow, "What to do next");
        if (this.nextActions.Count == 0)
        {
            if (this.roadmap == null && this.roadmapError != null)
                ImGui.TextColored(Red, $"Couldn't build the plan: {this.roadmapError}");
            else
                ImGui.TextWrapped(this.roadmap == null
                    ? "Working out your plan…"
                    : "Nothing is waiting. If you've just crafted or gathered, the plan refreshes in a few seconds.");
            if (this.roadmap != null)
                this.DrawDailyHints();
            return;
        }

        var n = 0;
        foreach (var a in this.nextActions.Take(max))
        {
            n++;
            ImGui.PushID($"next{n}");
            if (a.Job != null)
            {
                Icon(a.Job.IconId);
                ImGui.SameLine();
            }

            ImGui.TextColored(n == 1 ? Green : Grey, $"{n}. {a.Title}");
            ImGui.Indent();
            ImGui.TextWrapped(a.Detail);
            DrawFarmable("items", a.Items);
            if (a.Place != null)
                TravelButtons(a.Place);
            if (a.RecipeId != 0 && ImGui.SmallButton("Open in crafting log"))
                Plugin.OpenRecipe(a.RecipeId);
            if (a.GatherItemId != 0)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Open in gathering log"))
                    Plugin.OpenGatheringLog(a.GatherItemId);
            }

            ImGui.Unindent();
            ImGui.PopID();
        }

        if (showMoreLine && this.nextActions.Count > max)
            ImGui.TextColored(Grey, $"…and {this.nextActions.Count - max} more after that.");
        this.DrawDailyHints();
    }

    private List<string> dailyHints = new();
    private DateTime dailyHintsExpire = DateTime.MinValue;

    /// <summary>Grey reminders below the steps: manuals, food, leve allowances and supply missions.</summary>
    private void DrawDailyHints()
    {
        if (!Plugin.PlayerState.IsLoaded || !Config.DailyHints)
            return;

        // Bags, buffs and the clock change slowly, so the list is rebuilt at most every two seconds.
        if (DateTime.UtcNow >= this.dailyHintsExpire)
        {
            this.dailyHintsExpire = DateTime.UtcNow.AddSeconds(2);
            var bags = Plugin.BagSnapshot();
            var job = Data.JobById(Plugin.Exp.CurrentJob);

            // At the level cap there is no EXP left to miss.
            var earning = job != null && Plugin.Exp.Level(job.ClassJobId) < Data.MaxLevel;
            var state = new DailyState(
                earning ? job!.Kind : null,
                Plugin.LeveAllowances(),
                Plugin.PlayerState.GrandCompany.RowId != 0,
                Plugin.Buffs(),
                id => bags.GetValueOrDefault(id),
                DateTime.UtcNow);
            this.dailyHints = Daily.Hints(state, Data.ItemName);
        }

        foreach (var hint in this.dailyHints)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Grey);
            ImGui.TextWrapped(hint);
            ImGui.PopStyleColor();
        }
    }

    private void DrawStageQuests(RoadmapStage stage)
    {
        ImGui.TextWrapped("Hand these in as soon as you reach the level. Up to level 45 each one pays about a whole level, and the plan already counts that EXP. You must be on the matching job to accept and finish it.");
        foreach (var step in stage.Quests)
            this.DrawQuestRow(step.Quest, step.Job);
    }

    private void DrawQuestRow(ProfessionQuest quest, JobInfo job)
    {
        ImGui.PushID($"q{quest.QuestId}");
        Icon(job.IconId);
        ImGui.SameLine();
        // The quest that unlocks a job is level 1 and open before the job has a level.
        var ready = Math.Max(1, Plugin.Exp.Level(job.ClassJobId)) >= quest.Level;
        ImGui.TextColored(ready ? Green : Grey, $"{job.Abbreviation} {quest.Level}: {quest.Name}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(ready ? "You're high enough for this one." : $"Opens at level {quest.Level}.");
        ImGui.SameLine();
        ImGui.TextColored(Grey, quest.Exp > 0 ? $"{quest.Exp:N0} EXP" : "unlocks the job");
        ImGui.Indent();
        foreach (var item in quest.Items)
        {
            ItemLabel(item.ItemId);
            ImGui.SameLine();
            if (item.Source == QuestItemSource.DuringQuest)
            {
                ImGui.TextColored(Grey, $"x{item.Amount}, handed out or found during the quest");
                continue;
            }

            var have = this.held.GetValueOrDefault(item.ItemId);
            var how = item.Source switch
            {
                QuestItemSource.Craft => "craft",
                QuestItemSource.Gather => "gather",
                QuestItemSource.Fish => "fish",
                _ => "buy",
            };
            ImGui.TextColored(have >= item.Amount ? Green : Yellow, $"{have}/{item.Amount} ({how})");
        }

        if (quest.Items.Count > 0 && QuestHandIns.Advice(job.Kind, quest.Level) is { } advice)
            ImGui.TextWrapped(advice);
        if (Data.Quests.TryGetValue(quest.QuestId, out var node) && Data.QuestPlace(node) is { } place)
        {
            ImGui.TextColored(Grey, $"{Data.NpcNames.GetValueOrDefault(node.IssuerId, "Quest giver")}, {place.Zone}");
            ImGui.SameLine();
            TravelButtons(place);
        }

        ImGui.Unindent();
        ImGui.PopID();
    }

    private void DrawStageGear(RoadmapStage stage)
    {
        ImGui.TextWrapped("Better gear makes crafts succeed at higher quality and nodes easier. Pieces your crafters can make are part of this stage's crafting.");
        if (!ImGui.BeginTable("##gear", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Gear", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Level", ImGuiTableColumnFlags.WidthFixed, Scaled(45));
        ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("How", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableHeadersRow();
        foreach (var g in stage.Gear)
        {
            ImGui.PushID((int)g.Gear.ItemId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ItemLabel(g.Gear.ItemId);
            if (g.Quantity > 1)
            {
                ImGui.SameLine();
                ImGui.Text($"x{g.Quantity}");
            }

            ImGui.TableNextColumn();
            ImGui.Text(g.Gear.LevelEquip.ToString());
            ImGui.TableNextColumn();
            ImGui.TextWrapped(g.For.Count > 8 ? "all jobs" : string.Join(", ", g.For.Select(j => j.Abbreviation)));
            ImGui.TableNextColumn();
            if (g.Recipe != null)
            {
                if (ImGui.SmallButton($"Craft: {Data.JobByCraftType(g.Recipe.CraftType)?.Abbreviation} {g.Recipe.Level}"))
                    Plugin.OpenRecipe(g.Recipe.RecipeId);
            }
            else if (Data.VendorsByItem.TryGetValue(g.Gear.ItemId, out var vendors))
            {
                if (ImGui.SmallButton($"Buy: {vendors[0].Place.Zone}"))
                    OpenMap(vendors[0].Place);
            }
            else
            {
                ImGui.TextColored(Grey, "Buy: city gear vendor");
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawClassQuests(JobInfo job, int level)
    {
        var (open, blocked) = this.Progress.Pending(job.ClassJobId, Data.MaxLevel);
        var ready = open.Count(q => q.Level <= level);
        var label = open.Count == 0 && blocked == null ? "Class quests: all done" : $"Class quests ({ready} ready now)";
        if (!ImGui.CollapsingHeader($"{label}###classquests", ImGuiTreeNodeFlags.DefaultOpen))
            return;
        var shown = Math.Max(3, ready);
        foreach (var q in open.Take(shown))
            this.DrawQuestRow(q, job);
        if (open.Count > shown)
            ImGui.TextColored(Grey, $"…and {open.Count - shown} more at higher levels.");
        if (blocked is { } b)
            ImGui.TextWrapped($"\"{b.Quest.Name}\" (level {b.Quest.Level}) opens after the quest \"{b.Blocker.Name}\".");
    }

    private static void DrawHoles(List<FishingHole> holes, int max)
    {
        foreach (var h in holes.OrderBy(h => h.Level).Take(max))
        {
            if (ImGui.SmallButton($"{h.Name}, {h.Place.Zone} ({h.Place.MapX:0.0}, {h.Place.MapY:0.0})##{h.Level}"))
                OpenMap(h.Place);
        }
    }
}
