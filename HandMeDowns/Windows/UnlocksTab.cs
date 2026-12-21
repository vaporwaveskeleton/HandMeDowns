using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private bool showLaterUnlocks;

    private void DrawUnlocks()
    {
        this.UpdateRoadmap();
        ImGui.TextWrapped("New to crafting and gathering? These are the features worth unlocking, what each one is for, and the exact quest to do next. If a feature sits behind other quests, you're shown the first one you can do right now.");
        ImGui.Checkbox("Show ones for higher levels too", ref this.showLaterUnlocks);

        var top = Data.Jobs.Select(j => Plugin.Exp.Level(j.ClassJobId)).DefaultIfEmpty(0).Max();
        var lowest = Data.Jobs.Where(j => Config.RoadmapJobs.Contains(j.ClassJobId)).Select(j => Plugin.Exp.Level(j.ClassJobId)).DefaultIfEmpty(0).Min();
        var progress = this.Progress;
        var all = Unlocks.All(Data).ToList();
        var done = all.Count(u => u.Quests.Any(progress.IsDone));

        foreach (var weight in Enum.GetValues<UnlockWeight>())
        {
            var list = all
                .Where(u => u.Weight == weight && !u.Quests.Any(progress.IsDone))
                .Where(u => this.showLaterUnlocks || (u.Level <= top + 5 && u.MaxLevel >= lowest))
                .OrderBy(u => u.Level)
                .ToList();
            if (list.Count == 0)
                continue;
            ImGui.Spacing();
            ImGui.TextColored(Yellow, weight switch
            {
                UnlockWeight.Needed => "Needed for the plan",
                UnlockWeight.Worthwhile => "Worth doing",
                _ => "Optional extras",
            });
            foreach (var u in list)
                DrawUnlock(u, progress);
        }

        ImGui.Spacing();
        ImGui.TextColored(Grey, $"{done} of {all.Count} already unlocked.");
    }

    private static void DrawUnlock(Unlock u, QuestProgress progress)
    {
        if (!ImGui.CollapsingHeader($"{u.Name} (from level {u.Level})###unlock{u.Name}", u.Weight == UnlockWeight.Needed ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
            return;
        ImGui.PushID(u.Name);
        ImGui.Indent();
        ImGui.TextWrapped(u.What);
        if (progress.NextForAny(u.Quests) is { } next)
        {
            var q = next.Quest;
            var place = Data.QuestPlace(q);
            var who = Data.NpcNames.GetValueOrDefault(q.IssuerId, "the quest giver");
            ImGui.TextColored(Green, $"Do now: \"{q.Name}\"");
            ImGui.TextWrapped($"Level {q.Level}, {(q.Classes.Length > 0 ? q.Classes : "any class")}. Talk to {who}{(place != null ? $" in {place.Zone}" : string.Empty)}.");
            if (place != null)
                TravelButtons(place);
            if (next.Remaining > 1)
                ImGui.TextWrapped($"About {next.Remaining} quests to go in total{(next.Remaining > 20 ? ", mostly the main story. Follow the main scenario guide at the top left of your screen" : string.Empty)}.");
        }

        ImGui.TextColored(Grey, "Once it's open:");
        ImGui.TextWrapped(u.HowToUse);
        ImGui.Unindent();
        ImGui.PopID();
    }
}
