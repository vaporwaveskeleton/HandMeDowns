using System;
using System.Linq;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin.Services;

namespace HandMeDowns.Windows;

/// <summary>Shows the next step in the server info bar (the bar with the clock), so it is visible without a window.</summary>
public sealed class InfoBar : IDisposable
{
    private const int MaxTitleLength = 40;
    private const string ClickHint = "Click to open or close the next-step window.";

    private readonly MainWindow main;
    private readonly NextWindow next;
    private readonly IDtrBarEntry entry;
    private DateTime nextUpdate = DateTime.MinValue;
    private string? shownText;
    private string? shownTooltip;

    public InfoBar(MainWindow main, NextWindow next)
    {
        this.main = main;
        this.next = next;
        this.entry = Plugin.DtrBar.Get("Hand Me Downs");
        this.entry.OnClick = _ => this.next.Toggle();
        Plugin.Framework.Update += this.OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= this.OnUpdate;
        this.entry.Remove();
    }

    /// <summary>Runs on the framework thread, so the game state can be read here. Checks every two seconds.</summary>
    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        if (now < this.nextUpdate)
            return;
        this.nextUpdate = now.AddSeconds(2);

        try
        {
            this.Refresh();
        }
        catch (Exception ex)
        {
            // Try again later rather than logging the same thing every two seconds.
            this.nextUpdate = now.AddMinutes(5);
            this.entry.Shown = false;
            Plugin.Log.Error(ex, "The server info bar couldn't update");
        }
    }

    private void Refresh()
    {
        if (!Plugin.Config.ShowInfoBar || !Plugin.Data.IsLoaded || !Plugin.PlayerState.IsLoaded)
        {
            this.entry.Shown = false;
            return;
        }

        this.main.UpdateRoadmap();
        if (this.main.RoadmapBusy)
        {
            this.entry.Shown = false;
            return;
        }

        var first = this.main.NextActions.FirstOrDefault();
        if (first == null)
        {
            this.Show("HMD: all caught up", $"Nothing is waiting right now.\n{ClickHint}");
            return;
        }

        var title = first.Title.Length > MaxTitleLength ? first.Title[..MaxTitleLength] + "…" : first.Title;
        this.Show($"HMD: {title}", $"{first.Title}\n{first.Detail}\n{ClickHint}");
    }

    private void Show(string text, string tooltip)
    {
        this.entry.Shown = true;
        if (text != this.shownText)
        {
            this.entry.Text = text;
            this.shownText = text;
        }

        if (tooltip != this.shownTooltip)
        {
            this.entry.Tooltip = tooltip;
            this.shownTooltip = tooltip;
        }
    }
}
