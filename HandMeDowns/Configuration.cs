using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using HandMeDowns.Data;
using Newtonsoft.Json;

namespace HandMeDowns;

/// <summary>One line the player wants to end up holding (usually crafted for EXP).</summary>
[Serializable]
public sealed class ShoppingEntry
{
    public uint ItemId { get; set; }

    /// <summary>Specific recipe to use; 0 = pick automatically.</summary>
    public uint RecipeId { get; set; }

    public int Quantity { get; set; }

    /// <summary>Get the item itself (gather or buy it) even if a recipe exists.</summary>
    public bool AsMaterial { get; set; }

    /// <summary>Where the entry came from, e.g. "Plan CRP 12" or "Manual".</summary>
    public string Origin { get; set; } = "Manual";
}

/// <summary>EXP gained by one craft/gather, as a fraction of the level it was earned at.</summary>
[Serializable]
public sealed class ExpSample
{
    public int Level { get; set; }
    public float Fraction { get; set; }
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Brings settings saved by older versions up to date.</summary>
    public void Migrate()
    {
        if (this.Version < 2)
        {
            this.RoadmapJobs.Add(18); // Fisher joined the roadmap
            this.Version = 2;
            this.Save();
        }
    }

    // ---- Shopping list ----
    public List<ShoppingEntry> ShoppingList { get; set; } = new();

    /// <summary>Raw-material item ids the player has ticked off by hand.</summary>
    public HashSet<uint> CheckedOff { get; set; } = new();

    /// <summary>Expand crafted ingredients (ingots, lumber, cloth...) into their own materials.</summary>
    public bool ExpandIntermediates { get; set; } = true;

    /// <summary>Use intermediates already in your inventory before planning to craft more.</summary>
    public bool UseInventoryForIntermediates { get; set; } = true;

    /// <summary>Only expand intermediates whose crafter is high enough level; buy the rest.</summary>
    public bool OnlyExpandCraftable { get; set; } = true;

    /// <summary>When a material is sold by a vendor and also gatherable, list it under vendor.</summary>
    public bool PreferVendor { get; set; } = true;

    public bool HideCompleted { get; set; }

    /// <summary>When to farm monster drops on a combat job instead of buying them.</summary>
    public FarmMode Farming { get; set; } = FarmMode.WhenNotSold;

    /// <summary>The farming checklist.</summary>
    public List<FarmTask> FarmTasks { get; set; } = new();

    // ---- Planner ----
    /// <summary>Used when no EXP has been observed yet for a job.</summary>
    public int DefaultCraftsPerLevel { get; set; } = 6;

    public int DefaultGathersPerLevel { get; set; } = 25;

    /// <summary>Recipes whose ingredients include other crafted items are penalised less when true.</summary>
    public bool AllowCraftedIngredientsInPlan { get; set; } = true;

    // ---- Roadmap ----
    public int RoadmapGoal { get; set; } = 50;

    /// <summary>Jobs levelled together by the roadmap (all crafters and gatherers by default).</summary>
    // Replace, not merge: otherwise the default set would be added back to the saved jobs on load.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public HashSet<uint> RoadmapJobs { get; set; } = new() { 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 };

    public int RoadmapBracket { get; set; } = 5;

    public bool RoadmapGatherVendorItems { get; set; } = true;

    /// <summary>Plan gear upgrades, crafting them where possible.</summary>
    public bool RoadmapGear { get; set; } = true;

    public float ItemsPerGather { get; set; } = 1.5f;

    /// <summary>Roadmap ticks for the current stage only: "c{character}:t{target}:{step}" for step checkboxes and "c{character}:t{target}:item{itemId}" for route ticks. A character's keys of other stages are removed when the roadmap is rebuilt.</summary>
    public HashSet<string> RoadmapDone { get; set; } = new();

    // ---- Surplus ----
    /// <summary>A market listing has to beat the vendor by this much gil to be worth the time.</summary>
    public int MinListingProfit { get; set; } = 3000;

    /// <summary>Most items to suggest listing at once (a retainer holds 20).</summary>
    public int MaxListings { get; set; } = 10;

    // ---- Windows ----
    /// <summary>Shows the next step in the server info bar, at the top of the screen.</summary>
    public bool ShowInfoBar { get; set; } = true;

    /// <summary>Whether the small next-step window was open when the player last left it.</summary>
    public bool NextWindowOpen { get; set; }

    // ---- Reminders ----
    /// <summary>Grey reminders under "What to do next" about manuals, food, leve allowances and Grand Company supply missions.</summary>
    public bool DailyHints { get; set; } = true;

    // ---- EXP learning ----
    public Dictionary<uint, List<ExpSample>> ExpSamples { get; set; } = new();

    public int MaxSamplesPerJob { get; set; } = 40;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
