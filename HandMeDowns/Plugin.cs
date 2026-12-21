using System;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using HandMeDowns.Data;
using HandMeDowns.Windows;

namespace HandMeDowns;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/handme";
    private const string ShortCommand = "/hmd";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private static GameData? data;

    /// <summary>Game data indexes. Check <see cref="GameData.IsLoaded"/> before using.</summary>
    internal static GameData Data => data ?? EmptyData;

    private static readonly GameData EmptyData = new();

    internal static Configuration Config { get; private set; } = null!;

    internal static ExpTracker Exp { get; private set; } = null!;

    private readonly WindowSystem windows = new("HandMeDowns");
    private readonly MainWindow mainWindow;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        GameData.LoadAsync(DataManager, Log).ContinueWith(t => data = t.Result);

        Exp = new ExpTracker(Framework, PlayerState, Condition, DataManager, Config, () => data);

        this.mainWindow = new MainWindow();
        this.windows.AddWindow(this.mainWindow);

        CommandManager.AddHandler(Command, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open Hand Me Downs. '/handme list' = shopping list, '/handme plan' = planner, '/handme gather' = gathering, '/handme guide' = guide.",
        });
        CommandManager.AddHandler(ShortCommand, new CommandInfo(this.OnCommand) { HelpMessage = "Alias of /handme.", ShowInHelp = false });

        PluginInterface.UiBuilder.Draw += this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenSettings;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenSettings;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        this.windows.RemoveAllWindows();
        this.mainWindow.Dispose();
        Exp.Dispose();
        Config.Save();
    }

    /// <summary>Count in bags, equipped and armoury chest (NQ + HQ).</summary>
    internal static unsafe int InventoryCount(uint itemId)
    {
        var inv = InventoryManager.Instance();
        if (inv == null)
            return 0;
        return inv->GetInventoryItemCount(itemId, false, true, true, 0)
             + inv->GetInventoryItemCount(itemId, true, true, true, 0);
    }

    private void OnCommand(string command, string args)
    {
        var tab = args.Trim().ToLowerInvariant() switch
        {
            "list" or "shop" or "shopping" => MainTab.Shopping,
            "plan" or "planner" => MainTab.Planner,
            "gather" or "gathering" => MainTab.Gathering,
            "guide" => MainTab.Guide,
            "config" or "settings" => MainTab.Settings,
            "" => (MainTab?)null,
            _ => null,
        };

        if (tab == null && args.Trim().Length == 0)
        {
            this.mainWindow.Toggle();
            return;
        }

        this.mainWindow.Show(tab ?? MainTab.Guide);
    }

    private void OpenMain() => this.mainWindow.Show(null);

    private void OpenSettings() => this.mainWindow.Show(MainTab.Settings);
}
