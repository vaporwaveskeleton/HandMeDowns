using System.Collections.Generic;

namespace HandMeDowns.Data;

public sealed record Tip(string Title, string Body, int MinLevel = 1, int MaxLevel = 999);

/// <summary>
/// Hand-written leveling advice. Kept general on purpose: exact unlock quests move around
/// between patches, so tips say what to look for rather than quoting NPC names and levels
/// that may have changed.
/// </summary>
public static class Guidance
{
    public static readonly Tip[] Shared =
    {
        new("Do your class/job quests",
            "Class and job quests come every few levels and give a large chunk of EXP plus new actions. Check the Journal for the next one before grinding.",
            1, 100),
        new("Levequests",
            "Levequests for your job are listed on the Guide tab. Allowances recharge over time, so spend them instead of letting them cap. HQ turn-ins on crafting leves pay extra EXP.",
            1, 100),
        new("Grand Company Supply & Provisioning Missions",
            "Once you've joined a Grand Company, the Personnel Officer offers daily supply (crafted) and provisioning (gathered) requests for every DoH/DoL level. HQ turn-ins pay double. Check them every day - they're often the best EXP per minute below 50.",
            1, 100),
        new("Rested EXP and EXP buffs",
            "Rested EXP boosts crafting and gathering too. Free Company actions (e.g. 'Helping Hand' for crafting, 'Earth and Water' for gathering) and Engineering/Survival manuals stack on top.",
            1, 100),
        new("Keep your gear current",
            "Upgrade gear roughly every 5 levels. Vendors in each city sell basic DoH/DoL gear, and a crafted set is a good use of the materials from this plan.",
            1, 100),
        new("Cosmic Exploration",
            "Dawntrail's Cosmic Exploration missions accept fairly low-level crafters and gatherers and give strong EXP while you research the planet. Worth checking once it's unlocked.",
            10, 100),
        new("Collectables",
            "From level 50, collectables can be traded in for EXP and scrips. Scrips buy materia, gear and materials for later.",
            50, 100),
        new("Allied society quests",
            "Several allied societies offer daily DoH/DoL quests. They're quick EXP and unlock useful rewards.",
            50, 100),
        new("Custom Deliveries",
            "Custom Delivery clients take a few collectable turn-ins per week each for large EXP and scrips. Unlock them through side quests as you reach the right levels.",
            55, 100),
    };

    public static readonly Tip[] Crafter =
    {
        new("Craft at your level",
            "Recipes at (or just below) your level give the most EXP. The planner always picks recipes from your current level for that reason.",
            1, 100),
        new("High quality = more EXP",
            "An HQ result gives bonus EXP. Use HQ materials, or Inner Quiet / quality actions, when your stats allow it.",
            1, 100),
        new("Make intermediates yourself",
            "Ingots, lumber, leather and cloth you craft count for EXP too. The shopping list expands them so you can level on the way to the finished item.",
            1, 100),
        new("Level the 'material' crafters together",
            "Blacksmith, Armorer, Goldsmith, Carpenter, Weaver, Leatherworker and Alchemist all use each other's intermediates. Levelling them side by side means most of your mats are things you crafted for EXP anyway.",
            1, 60),
        new("Quick Synthesis",
            "Once you've crafted a recipe successfully enough, Quick Synthesis lets you batch NQ crafts while you do something else. Lower EXP per craft but nearly zero effort.",
            1, 100),
        new("Become a specialist",
            "From level 55 you can become a specialist on up to three crafters for special recipes and scrip exchanges. The quest 'Beloved of the Builder' in Mor Dhona unlocks it.",
            55, 100),
    };

    public static readonly Tip[] Gatherer =
    {
        new("Gather the highest node you can",
            "Higher-level nodes give more EXP per swing. The Gathering tab shows the best regular nodes for your level with a map flag.",
            1, 100),
        new("Gather what you need anyway",
            "Materials on your shopping list are highlighted on the Gathering tab - level your gatherer by collecting mats for your crafter.",
            1, 100),
        new("Use your GP",
            "Use GP on yield and gathering chance buffs on every node - GP regenerates, so unused GP is wasted EXP and materials.",
            1, 100),
        new("Timed and unspoiled nodes",
            "Unspoiled/ephemeral nodes appear at set Eorzean times. They often hold rare crafting materials and give good EXP.",
            50, 100),
        new("The Diadem (Ishgardian Restoration)",
            "If you've unlocked the Firmament and the Diadem, gathering there gives very fast EXP across many levels.",
            10, 100),
    };

    public static readonly Tip[] Fisher =
    {
        new("Fishing levels differently",
            "Fisher has no gathering nodes to farm. Level it with class quests, fishing levequests, GC provisioning missions and by catching fish at spots near your level with the right bait.",
            1, 100),
        new("New catches give bonus EXP",
            "The first catch of each fish gives extra EXP. Fishing new holes as you level is faster than camping one spot.",
            1, 100),
    };

    public static IEnumerable<Tip> For(JobKind kind, int level)
    {
        var list = kind switch
        {
            JobKind.Crafter => Crafter,
            JobKind.Gatherer => Gatherer,
            _ => Fisher,
        };

        foreach (var t in list)
        {
            if (level >= t.MinLevel && level <= t.MaxLevel)
                yield return t;
        }

        foreach (var t in Shared)
        {
            if (level >= t.MinLevel && level <= t.MaxLevel)
                yield return t;
        }
    }
}
