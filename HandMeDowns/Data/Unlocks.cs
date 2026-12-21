using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

public enum UnlockWeight
{
    /// <summary>Later steps of the plan don't work without it.</summary>
    Needed,

    /// <summary>Clearly speeds up leveling.</summary>
    Worthwhile,

    Optional,
}

/// <param name="Quests">Finishing any one of these unlocks the feature.</param>
/// <param name="Level">Crafter/gatherer level from which it matters.</param>
/// <param name="MaxLevel">Level after which it stops being useful for leveling.</param>
public sealed record Unlock(string Name, UnlockWeight Weight, int Level, int MaxLevel, uint[] Quests, string What, string HowToUse);

/// <summary>
/// Things a new crafter or gatherer has to unlock, and what each one is for. Quest names, levels,
/// prerequisites and locations come from the game's own data; only the explanations live here.
/// </summary>
public static class Unlocks
{
    private static readonly Unlock[] Fixed =
    {
        new("Grand Company", UnlockWeight.Worthwhile, 1, 100, new uint[] { 66216, 66217, 66218 },
            "Joining a Grand Company opens daily Supply (crafted) and Provisioning (gathered) missions for every crafter and gatherer.",
            "Each day, talk to the Personnel Officer at your Grand Company headquarters, open 'Supply and Provisioning Missions' and hand in the listed item for each job. High quality pays double EXP. The in-game Timers window (Ctrl+U) shows today's items in advance."),
        new("Your own mount", UnlockWeight.Worthwhile, 1, 100, new uint[] { 66236, 66237, 66238 },
            "A chocobo to ride. Gathering routes are far quicker mounted.",
            "Buy the chocobo issuance from your Grand Company's quartermaster with company seals, then hand it in for this quest."),
        new("Materia melding", UnlockWeight.Needed, 19, 100, new uint[] { 66175 },
            "Lets your crafters attach materia to gear. The level 20 crafter quests usually ask for an item with materia melded into it.",
            "Any cheap grade I materia works. Open the item's menu, choose Meld, and use the matching carbonized matter."),
        new("Collectables", UnlockWeight.Needed, 50, 100, new uint[] { 67631 },
            "Collectables are items made or gathered for their quality rating, traded for EXP and scrips. Custom deliveries depend on this quest.",
            "Craft or gather the items listed by a Collectable Appraiser (Mor Dhona and every later city) and hand them in there."),
        new("The Firmament and the Diadem", UnlockWeight.Worthwhile, 60, 80, new uint[] { 69208 },
            "Opens the Firmament in Ishgard, home of restoration crafting and the Diadem gathering islands, both very fast EXP.",
            "In the Firmament, talk to Potkin for materials and turn-ins, and to Aurvael to enter the Diadem as a gatherer. Levels below 60 can also work there once it is open."),
        new("Levequests: first settlements", UnlockWeight.Worthwhile, 1, 49, new uint[] { 65756, 66223, 66229 },
            "Levequests are short repeatable jobs that pay EXP and gil.",
            "Talk to a levemete, pick a leve for your job and hand in the items. Allowances build up over time to a cap of 100, so use them. The Guide tab lists the leves for your level."),
        new("Levequests: Ishgard", UnlockWeight.Worthwhile, 50, 59, new uint[] { 67642 }, "Levequests for levels 50 to 59.", "Hand in crafted or gathered items for EXP and gil. High quality pays more."),
        new("Levequests: Kugane", UnlockWeight.Worthwhile, 60, 69, new uint[] { 68457 }, "Levequests for levels 60 to 69.", "Hand in crafted or gathered items for EXP and gil. High quality pays more."),
        new("Levequests: the Crystarium", UnlockWeight.Worthwhile, 70, 79, new uint[] { 69138 }, "Levequests for levels 70 to 79.", "Hand in crafted or gathered items for EXP and gil. High quality pays more."),
        new("Levequests: Old Sharlayan", UnlockWeight.Worthwhile, 80, 89, new uint[] { 69706 }, "Levequests for levels 80 to 89.", "Hand in crafted or gathered items for EXP and gil. High quality pays more."),
        new("Levequests: Tuliyollal", UnlockWeight.Worthwhile, 90, 99, new uint[] { 70539 }, "Levequests for levels 90 to 99.", "Hand in crafted or gathered items for EXP and gil. High quality pays more."),
        Tribe("Ixal", 1, 49, 67023, "crafters"),
        Tribe("Moogles", 50, 59, 67856, "crafters"),
        Tribe("Namazu", 60, 69, 68633, "crafters and gatherers"),
        Tribe("Qitari", 70, 79, 69330, "gatherers"),
        Tribe("Dwarves", 70, 79, 69432, "crafters"),
        Tribe("Omicrons", 80, 89, 70137, "gatherers"),
        Tribe("Loporrits", 80, 89, 70217, "crafters"),
        Tribe("Mamool Ja", 90, 99, 70791, "gatherers"),
        Tribe("Yok Huy", 90, 99, 70866, "crafters"),
    };

    public static IEnumerable<Unlock> All(GameData data) => Fixed.Concat(data.CustomDeliveries.Select(d =>
        new Unlock($"Custom deliveries: {d.Name}", UnlockWeight.Optional, d.Level, 100, new[] { d.QuestId },
            "A client who takes a few collectables a week for a large EXP and scrip reward.",
            "Open the client's delivery window to see the item they want, make or gather it as a collectable, and hand it in. Deliveries are limited each week, so spend them on your lowest job.")));

    private static Unlock Tribe(string name, int level, int max, uint quest, string who) =>
        new($"Allied society quests: {name}", UnlockWeight.Optional, level, max, new[] { quest },
            $"Daily quests for {who}, usable from level {level}.",
            "After the unlock quest, talk to the society's quest giver each day and take up to three quests while on the job you want to level. Everything you need is supplied, so they cost no materials. You have 12 allied society allowances a day across all societies.");
}
