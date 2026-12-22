using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.Toast;
using Dalamud.Interface.Windowing;
using HandMeDowns.Data;

namespace HandMeDowns.Windows;

/// <summary>
/// Pop-up checklist of ingredients the player chose to farm, grouped by where to go. It doesn't
/// block the game, so it can stay open while fighting.
/// </summary>
public sealed class FarmWindow : Window
{
    private List<FarmStop> stops = new();
    private DateTime nextUpdate = DateTime.MinValue;

    public FarmWindow()
        : base("Farming checklist###HandMeDownsFarm")
    {
        this.Size = new Vector2(420, 340);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    private static GameData Data => Plugin.Data;

    private static FarmChecklist Checklist => new(Plugin.Config.FarmTasks, Plugin.InventoryCount);

    /// <summary>Adds items (total to hold, not extra) and opens the checklist.</summary>
    internal void Add(IEnumerable<(uint ItemId, int Target)> items)
    {
        var list = Checklist;
        foreach (var (id, target) in items)
            list.Set(id, target);
        this.Changed();
        this.IsOpen = true;
        this.BringToFront();
    }

    /// <summary>Runs every frame, open or not, so items are ticked off as they're looted.</summary>
    public override void PreOpenCheck()
    {
        if (!Data.IsLoaded || Plugin.Config.FarmTasks.Count == 0 || DateTime.UtcNow < this.nextUpdate)
            return;
        this.nextUpdate = DateTime.UtcNow.AddSeconds(1);
        var list = Checklist;
        var reached = list.Update();
        if (reached.Count > 0)
        {
            Plugin.Config.Save();
            var names = string.Join(", ", reached.Select(id => Data.ItemName(id)));
            var allDone = Plugin.Config.FarmTasks.All(t => t.Done);
            Plugin.ToastGui.ShowQuest($"Farmed: {names}{(allDone ? ". Checklist done!" : string.Empty)}", new QuestToastOptions { DisplayCheckmark = true, PlaySound = true });
        }

        this.stops = FarmRoute.Build(Data, list.Remaining(), FarmRoute.BestLevel(Plugin.Fighters()));
    }

    public override void Draw()
    {
        if (!Data.IsLoaded)
        {
            NextWindow.ShowLoading();
            return;
        }

        var tasks = Plugin.Config.FarmTasks.ToDictionary(t => t.ItemId);
        if (tasks.Count == 0)
        {
            ImGui.TextWrapped("Nothing to farm yet. Click any ingredient shown in blue and choose Farm this.");
            return;
        }

        var fighters = Plugin.Fighters();
        var shown = new HashSet<uint>();
        for (var i = 0; i < this.stops.Count; i++)
        {
            var stop = this.stops[i];
            var here = stop.Items.Select(x => tasks.GetValueOrDefault(x.ItemId)).OfType<FarmTask>().Where(t => !t.Done).ToList();
            if (here.Count == 0)
                continue;
            var job = FarmRoute.PickJob(fighters, stop.Spot);
            ImGui.PushID(i);
            if (job != null)
            {
                MainWindow.Icon(job.Info.IconId);
                ImGui.SameLine();
            }

            ImGui.TextColored(MainWindow.Yellow, $"{Data.MonsterNames(stop.Spot)} (level {stop.Spot.LevelText}), {stop.Spot.Place.Zone}");
            ImGui.Indent();
            foreach (var t in here)
            {
                shown.Add(t.ItemId);
                this.DrawTask(t);
            }

            MainWindow.TravelButtons(stop.Spot.Place);
            if (ImGui.TreeNode("How to farm it"))
            {
                ImGui.TextWrapped(FarmRoute.Strategy(Data, stop, job));
                ImGui.TreePop();
            }

            ImGui.Unindent();
            ImGui.PopID();
            ImGui.Spacing();
        }

        // Anything without a stop: monsters too strong, or added since the last refresh.
        foreach (var t in tasks.Values.Where(t => !t.Done && !shown.Contains(t.ItemId)))
        {
            this.DrawTask(t);
            if (FarmRoute.Best(Data, t.ItemId, FarmRoute.BestLevel(fighters)) == null && Data.FarmSpots.TryGetValue(t.ItemId, out var spots))
                ImGui.TextColored(MainWindow.Red, $"Needs a combat job at level {spots.Min(s => s.MaxLevel)} or higher.");
        }

        var done = tasks.Values.Where(t => t.Done).ToList();
        if (done.Count > 0)
        {
            ImGui.Separator();
            ImGui.TextColored(MainWindow.Green, $"Done ({done.Count})");
            foreach (var t in done)
                this.DrawTask(t);
            if (ImGui.SmallButton("Clear done"))
            {
                Checklist.RemoveDone();
                this.Changed();
            }

            ImGui.SameLine();
        }

        if (ImGui.SmallButton("Clear all") && ImGui.GetIO().KeyCtrl)
        {
            Checklist.Clear();
            this.Changed();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to empty the checklist.");
    }

    private void DrawTask(FarmTask t)
    {
        ImGui.PushID((int)t.ItemId);
        var ticked = t.Done;
        if (ImGui.Checkbox("##done", ref ticked))
        {
            t.Done = ticked;
            this.Changed();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Tick to call it done. It's ticked for you when you have enough.");

        ImGui.SameLine();
        MainWindow.ItemLabel(t.ItemId, wanted: t.Target);
        ImGui.SameLine();
        var have = Plugin.InventoryCount(t.ItemId);
        ImGui.TextColored(have >= t.Target ? MainWindow.Green : MainWindow.Yellow, $"{have} / {t.Target}");
        ImGui.SameLine();
        if (ImGui.SmallButton("x"))
        {
            Checklist.Remove(t.ItemId);
            this.Changed();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Take it off the checklist.");
        ImGui.PopID();
    }

    private void Changed()
    {
        Plugin.Config.Save();
        this.nextUpdate = DateTime.MinValue;
    }
}
