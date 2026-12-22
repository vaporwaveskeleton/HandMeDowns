using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace HandMeDowns.Windows;

/// <summary>A small window to keep on screen while playing: just the next few things to do.</summary>
public sealed class NextWindow : Window
{
    private const int ShownByDefault = 3;

    private readonly MainWindow main;
    private bool showAll;
    private bool unloading;

    public NextWindow(MainWindow main)
        : base("Hand Me Downs: next###HandMeDownsNext")
    {
        this.main = main;
        this.Size = new Vector2(380, 220);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.IsOpen = Plugin.Config.NextWindowOpen;
    }

    /// <summary>Called as the plugin unloads, so closing the window then is not saved as the player's choice.</summary>
    internal void MarkUnloading() => this.unloading = true;

    /// <summary>It may be left open, but there is nothing to show at the title screen.</summary>
    public override bool DrawConditions() => Plugin.PlayerState.IsLoaded;

    /// <summary>What the small windows show until the game data is ready.</summary>
    internal static void ShowLoading()
    {
        if (Plugin.Data.LoadError != null)
            ImGui.TextWrapped($"Could not read game data: {Plugin.Data.LoadError}");
        else
            ImGui.Text("Reading game data…");
    }

    public override void OnOpen() => this.SaveOpen(true);

    public override void OnClose() => this.SaveOpen(false);

    private void SaveOpen(bool open)
    {
        if (this.unloading)
            return;
        Plugin.Config.NextWindowOpen = open;
        Plugin.Config.Save();
    }

    public override void Draw()
    {
        if (!Plugin.Data.IsLoaded)
        {
            ShowLoading();
            return;
        }

        this.main.UpdateRoadmap();

        var stage = this.main.StageLine;
        if (stage != null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, MainWindow.Grey);
            ImGui.TextWrapped(stage);
            ImGui.PopStyleColor();
        }

        this.main.DrawNextSteps(this.showAll ? int.MaxValue : ShownByDefault, showMoreLine: false);
        var count = this.main.NextActions.Count;
        if (count > ShownByDefault && ImGui.SmallButton(this.showAll ? "Show fewer" : $"Show all {count}"))
            this.showAll = !this.showAll;
    }
}
