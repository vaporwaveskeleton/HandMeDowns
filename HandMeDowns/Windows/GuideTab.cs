using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

public sealed partial class MainWindow
{
    private uint guideJob;

    private void DrawGuide()
    {
        if (this.guideJob == 0)
            this.guideJob = DefaultJob(_ => true, 0);

        ImGui.TextWrapped("Your Disciples of the Hand and Land at a glance. Click a row for class quests, leves and tips for that job.");
        ImGui.Spacing();

        if (ImGui.BeginTable("##jobs", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, Scaled(32));
            ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthStretch, 3);
            ImGui.TableSetupColumn("To next level", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, Scaled(60));
            ImGui.TableHeadersRow();

            foreach (var job in LevelableJobs(true))
            {
                var level = Plugin.Exp.Level(job.ClassJobId);
                var exp = Plugin.Exp.Exp(job.ClassJobId);
                var need = Data.ExpForLevel(level);

                ImGui.PushID((int)job.ClassJobId);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                Icon(job.IconId);
                ImGui.SameLine();
                if (ImGui.Selectable(job.Name, this.guideJob == job.ClassJobId, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap))
                    this.guideJob = job.ClassJobId;

                ImGui.TableNextColumn();
                ImGui.Text(level > 0 ? level.ToString() : "-");

                ImGui.TableNextColumn();
                if (level <= 0)
                    ImGui.TextColored(Grey, "not unlocked");
                else if (need <= 0)
                    ImGui.TextColored(Green, "max level!");
                else
                    ImGui.ProgressBar(exp / (float)need, new Vector2(-1, 0), $"{exp:N0} / {need:N0}");

                ImGui.TableNextColumn();
                if (level > 0 && need > 0 && job.Kind != JobKind.Fisher)
                {
                    var (n, learned) = Plugin.Exp.AverageFraction(job.ClassJobId, level) is { } f && f > 0
                        ? ((int)Math.Ceiling((1 - (exp / (double)need)) / f), true)
                        : (0, false);
                    var verb = job.Kind == JobKind.Crafter ? "crafts" : "gathers";
                    if (learned)
                        ImGui.Text($"≈ {n} {verb}");
                    else
                        ImGui.TextColored(Grey, $"{verb} - learning");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Estimated from the EXP your own recent crafts/gathers gave on this job. Craft or gather a few times and it appears.");
                }

                ImGui.TableNextColumn();
                if (job.Kind != JobKind.Fisher && level > 0 && need > 0 && ImGui.SmallButton("Plan"))
                {
                    this.plannerJob = job.ClassJobId;
                    this.plannerFrom = level;
                    this.plannerTo = Math.Min(Data.MaxLevel, ((level / 5) + 1) * 5);
                    this.BuildPlan();
                    this.pendingTab = MainTab.Planner;
                }

                ImGui.PopID();
            }

            ImGui.EndTable();
        }

        var job2 = Data.JobById(this.guideJob);
        if (job2 == null)
            return;

        var lv = Math.Max(1, Plugin.Exp.Level(job2.ClassJobId));
        ImGui.Spacing();
        ImGui.Separator();
        Icon(job2.IconId, Scaled(28));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text(Plugin.Exp.Level(job2.ClassJobId) > 0 ? $"{job2.Name} - level {lv}" : $"{job2.Name} - not unlocked");

        this.UpdateRoadmap();
        this.DrawClassQuests(job2, lv);
        this.DrawLeves(job2, lv);

        if (ImGui.CollapsingHeader($"Tips for level {lv}", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var tip in Guidance.For(job2.Kind, lv))
            {
                ImGui.Bullet();
                ImGui.TextColored(Yellow, tip.Title);
                ImGui.Indent();
                ImGui.TextWrapped(tip.Body);
                ImGui.Unindent();
            }
        }
    }

    private void DrawLeves(JobInfo job, int level)
    {
        var leves = Data.Leves.Where(l => l.ClassJobCategoryId == job.ClassJobCategoryId).ToList();
        if (leves.Count == 0)
            return;

        // Leves come in brackets (1, 5, 10, 15 ...). Show the best one you can take, plus the next.
        var current = leves.Where(l => l.Level <= level).Select(l => l.Level).DefaultIfEmpty(0).Max();
        var next = leves.Where(l => l.Level > level).Select(l => l.Level).DefaultIfEmpty(0).Min();

        if (!ImGui.CollapsingHeader($"Levequests (level {current}{(next > 0 ? $", next at {next}" : string.Empty)})###leves", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        ImGui.TextColored(Grey, $"You have {Plugin.LeveAllowances()} of {Daily.LeveAllowanceCap} allowances.");
        if (current == 0)
        {
            ImGui.TextColored(Grey, $"Your first levequests unlock at level {next}.");
            return;
        }

        ImGui.TextColored(Grey, "Leves at your bracket. Flag = show the levemete on the map. Add = put turn-in items on your shopping list.");

        if (!ImGui.BeginTable("##leves", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Leve", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, Scaled(28));
        ImGui.TableSetupColumn("Issued in", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Turn in", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, Scaled(80));
        ImGui.TableHeadersRow();

        foreach (var leve in leves.Where(l => l.Level == current))
        {
            ImGui.PushID((int)leve.LeveId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextWrapped(leve.Name);
            ImGui.TableNextColumn();
            ImGui.Text(leve.Level.ToString());
            ImGui.TableNextColumn();
            ImGui.TextWrapped(leve.IssuedAt);
            ImGui.TableNextColumn();
            if (leve.TurnIns.Count == 0)
                ImGui.TextColored(Grey, job.Kind == JobKind.Crafter ? "-" : "gather in the field");
            foreach (var t in leve.TurnIns)
            {
                var have = Plugin.InventoryCount(t.ItemId);
                ItemLabel(t.ItemId);
                ImGui.SameLine();
                ImGui.TextColored(have >= t.Amount ? Green : Grey, $"x{t.Amount} (have {have})");
            }

            if (leve.Repeats > 0)
                ImGui.TextColored(Grey, $"repeatable turn-in (up to {leve.Repeats + 1}x)");

            ImGui.TableNextColumn();
            if (leve.TerritoryId != 0 && ImGui.SmallButton("Flag"))
                OpenMap(leve);
            if (leve.TurnIns.Count > 0)
            {
                ImGui.SameLine();
                var origin = $"Leve: {leve.Name}";
                if (leve.TurnIns.All(t => Config.ShoppingList.Any(e => e.ItemId == t.ItemId && e.Origin == origin)))
                    ImGui.TextColored(Grey, "on your list");
                else
                {
                    if (ImGui.SmallButton("Add"))
                    {
                        foreach (var t in leve.TurnIns)
                            AddToShoppingList(t.ItemId, t.Amount, origin);
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Put the turn-in items on your shopping list.");
                }
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }
}
