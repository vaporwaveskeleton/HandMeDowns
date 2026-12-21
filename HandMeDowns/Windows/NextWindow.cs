using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace HandMeDowns.Windows;

/// <summary>A small window to keep on screen while playing: just the next few things to do.</summary>
public sealed class NextWindow : Window
{
    private readonly MainWindow main;

    public NextWindow(MainWindow main)
        : base("Hand Me Downs: next###HandMeDownsNext")
    {
        this.main = main;
        this.Size = new Vector2(380, 220);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        if (!Plugin.Data.IsLoaded)
        {
            ImGui.Text("Reading game data…");
            return;
        }

        this.main.UpdateRoadmap();
        this.main.DrawNextSteps(3);
    }
}
