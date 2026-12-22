using System;
using System.Collections.Generic;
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
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;

    private static GameData? data;

    /// <summary>Game data indexes. Check <see cref="GameData.IsLoaded"/> before using.</summary>
    internal static GameData Data => data ?? EmptyData;

    private static readonly GameData EmptyData = new();

    internal static Configuration Config { get; private set; } = null!;

    internal static ExpTracker Exp { get; private set; } = null!;

    internal static MarketPrices Market { get; private set; } = null!;

    /// <summary>The farming checklist window.</summary>
    internal static FarmWindow Farming { get; private set; } = null!;

    private readonly WindowSystem windows = new("HandMeDowns");
    private readonly MainWindow mainWindow;
    private readonly NextWindow nextWindow;
    private readonly InfoBar infoBar;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Migrate();

        GameData.LoadAsync(DataManager, Log).ContinueWith(t => data = t.Result);

        Exp = new ExpTracker(Framework, PlayerState, Condition, DataManager, Config, () => data);

        Market = new MarketPrices();

        this.mainWindow = new MainWindow();
        this.nextWindow = new NextWindow(this.mainWindow);
        this.windows.AddWindow(this.mainWindow);
        this.windows.AddWindow(this.nextWindow);
        Farming = new FarmWindow();
        this.windows.AddWindow(Farming);

        CommandManager.AddHandler(Command, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open Hand Me Downs. '/handme list' = shopping list, '/handme plan' = planner, '/handme gather' = gathering, '/handme guide' = guide, '/handme roadmap' = level everything together, '/handme next' = small window with the next step, '/handme farm' = farming checklist, '/handme unlocks' = what to unlock, '/handme surplus' = what to sell, '/handme settings' = settings.",
        });
        CommandManager.AddHandler(ShortCommand, new CommandInfo(this.OnCommand) { HelpMessage = "Alias of /handme.", ShowInHelp = false });

        PluginInterface.UiBuilder.Draw += this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi += this.OpenSettings;

        // Last, so the bar only appears once everything it reads from exists.
        this.infoBar = new InfoBar(this.mainWindow, this.nextWindow);
    }

    public void Dispose()
    {
        this.infoBar.Dispose();
        this.nextWindow.MarkUnloading();
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.OpenMain;
        PluginInterface.UiBuilder.OpenConfigUi -= this.OpenSettings;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        this.windows.RemoveAllWindows();
        this.mainWindow.Dispose();
        Exp.Dispose();
        Market.Dispose();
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

    /// <summary>Whether the player has attuned to an aetheryte. False when the game state isn't available.</summary>
    internal static unsafe bool Attuned(uint aetheryteId)
    {
        var ui = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
        return ui != null && ui->IsAetheryteUnlocked(aetheryteId);
    }

    /// <summary>A normal, player-initiated teleport (same as picking it from the Teleport menu).</summary>
    internal static unsafe void Teleport(uint aetheryteId)
    {
        if (!Attuned(aetheryteId))
        {
            ChatGui.PrintError("[Hand Me Downs] You haven't attuned to that aetheryte yet.");
            return;
        }

        var telepo = FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance();
        if (telepo == null || !telepo->Teleport(aetheryteId, 0))
            ChatGui.PrintError("[Hand Me Downs] Couldn't teleport right now.");
    }

    /// <summary>Opens the crafting log at a recipe. The player still does the crafting.</summary>
    internal static unsafe void OpenRecipe(uint recipeId)
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentRecipeNote.Instance();
        if (agent != null && !Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Crafting])
            agent->OpenRecipeByRecipeId(recipeId);
    }

    /// <summary>Opens the gathering log at an item.</summary>
    internal static unsafe void OpenGatheringLog(uint itemId)
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentGatheringNote.Instance();
        if (agent != null && itemId <= ushort.MaxValue)
            agent->OpenGatherableByItemId((ushort)itemId);
    }

    /// <summary>Every finished quest the game data knows. Must be called on the framework/UI thread.</summary>
    internal static HashSet<uint> CompletedQuests()
    {
        var done = new HashSet<uint>();
        if (!PlayerState.IsLoaded)
            return done;
        foreach (var id in Data.Quests.Keys)
        {
            if (QuestManager.IsQuestComplete(id))
                done.Add(id);
        }

        return done;
    }

    /// <summary>The character's starting city and Grand Company; 0 for each when not known. Must be called on the framework/UI thread.</summary>
    internal static PlayerOrigin Origin()
    {
        if (!PlayerState.IsLoaded)
            return new PlayerOrigin(0, 0);
        return new PlayerOrigin(PlayerState.StartTown.RowId, PlayerState.GrandCompany.RowId);
    }

    /// <summary>Leve allowances the player has built up, 0 when not known. Must be called on the framework/UI thread.</summary>
    internal static unsafe int LeveAllowances()
    {
        var quests = QuestManager.Instance();
        return quests == null ? 0 : (int)quests->NumLeveAllowances;
    }

    /// <summary>Status ids on the player (buffs and debuffs) right now. Must be called on the framework/UI thread.</summary>
    internal static HashSet<uint> Buffs()
    {
        var buffs = new HashSet<uint>();
        if (ObjectTable.LocalPlayer is not { } player)
            return buffs;
        foreach (var status in player.StatusList)
        {
            if (status.StatusId != 0)
                buffs.Add(status.StatusId);
        }

        return buffs;
    }

    private static List<CombatJob> fighters = new();
    private static DateTime fightersExpire;

    /// <summary>The player's unlocked combat jobs and their levels, refreshed every couple of seconds.</summary>
    internal static List<CombatJob> Fighters()
    {
        if (DateTime.UtcNow < fightersExpire)
            return fighters;
        fightersExpire = DateTime.UtcNow.AddSeconds(2);
        var jobs = new List<CombatJob>();
        foreach (var job in Data.CombatJobs)
        {
            var level = Exp.Level(job.Info.ClassJobId);
            if (level > 0)
                jobs.Add(job with { Level = level });
        }

        return fighters = FarmRoute.WithoutBaseClasses(jobs, id => QuestManager.IsQuestComplete(id));
    }

    private static readonly InventoryType[] BagContainers =
    {
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    };

    private static readonly InventoryType[] SnapshotContainers =
    {
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.EquippedItems, InventoryType.Crystals,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    };

    /// <summary>
    /// Copy of item counts (NQ+HQ) in the same places <see cref="InventoryCount"/> looks, so work can
    /// run off the game thread. Must be called on the framework/UI thread.
    /// </summary>
    internal static Dictionary<uint, int> InventorySnapshot() => CountItems(SnapshotContainers);

    /// <summary>Only the four main bags: what's loose and could be sold.</summary>
    internal static Dictionary<uint, int> BagSnapshot() => CountItems(BagContainers);

    private static unsafe Dictionary<uint, int> CountItems(InventoryType[] containers)
    {
        var result = new Dictionary<uint, int>();
        var inv = InventoryManager.Instance();
        if (inv == null)
            return result;
        foreach (var type in containers)
        {
            var c = inv->GetInventoryContainer(type);
            if (c == null || !c->IsLoaded)
                continue;
            for (var i = 0; i < c->Size; i++)
            {
                var slot = c->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0)
                    continue;
                var id = slot->GetBaseItemId();
                result[id] = result.GetValueOrDefault(id) + (int)slot->GetQuantity();
            }
        }

        return result;
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("next", StringComparison.OrdinalIgnoreCase))
        {
            this.nextWindow.Toggle();
            return;
        }

        if (args.Trim().Equals("farm", StringComparison.OrdinalIgnoreCase))
        {
            Farming.Toggle();
            return;
        }

        var tab = args.Trim().ToLowerInvariant() switch
        {
            "list" or "shop" or "shopping" => MainTab.Shopping,
            "plan" or "planner" => MainTab.Planner,
            "gather" or "gathering" => MainTab.Gathering,
            "guide" => MainTab.Guide,
            "road" or "roadmap" or "all" => MainTab.Roadmap,
            "unlock" or "unlocks" => MainTab.Unlocks,
            "sell" or "surplus" => MainTab.Surplus,
            "config" or "settings" => MainTab.Settings,
            "" => (MainTab?)null,
            _ => null,
        };

        if (tab == null && args.Trim().Length == 0)
        {
            this.mainWindow.Toggle();
            return;
        }

        // A word we don't know gets a hint, rather than silently opening the guide.
        if (tab == null)
        {
            ChatGui.Print($"[Hand Me Downs] I don't know \"{args.Trim()}\". Try: roadmap, next, list, plan, gather, farm, guide, unlocks, surplus or settings.");
            return;
        }

        this.mainWindow.Show(tab.Value);
    }

    private void OpenMain() => this.mainWindow.Show(null);

    private void OpenSettings() => this.mainWindow.Show(MainTab.Settings);
}
