using System;
using System.Collections.Generic;
using System.Linq;

namespace HandMeDowns.Data;

/// <summary>A spot in the world the player can be sent to.</summary>
public sealed record PlaceInfo(string Zone, uint TerritoryId, uint MapId, float WorldX, float WorldZ, float MapX, float MapY);

public enum QuestItemSource
{
    Craft,
    Gather,
    Fish,
    Buy,

    /// <summary>Handed out, or only obtainable, while the quest is active.</summary>
    DuringQuest,
}

public sealed record QuestItem(uint ItemId, int Amount, QuestItemSource Source);

/// <summary>Any quest, with just enough detail to explain how to reach it. GrandCompany is the Grand Company it is limited to; 0 means any.</summary>
public sealed record QuestNode(uint QuestId, string Name, int Level, string Classes, uint[] Previous, bool AnyPrevious, uint IssuerId, uint IssuerLevelId, uint GrandCompany = 0);

/// <summary>
/// The character's starting city (Town row: 1 Limsa Lominsa, 2 Gridania, 3 Ul'dah) and Grand Company
/// (1 Maelstrom, 2 Twin Adder, 3 Immortal Flames). 0 means not known.
/// </summary>
public sealed record PlayerOrigin(uint StartTown, uint GrandCompany);

/// <summary>A Disciple of the Hand/Land class quest: the breakpoints of the roadmap.</summary>
public sealed record ProfessionQuest(uint QuestId, string Name, uint ClassJobId, int Level, int Exp, IReadOnlyList<QuestItem> Items);

/// <summary>Quest details that the game's sheets don't hold.</summary>
public static class QuestHandIns
{
    /// <summary>
    /// How many of an item a class quest wants, where it's more than one. The sheets name the item but
    /// not the amount; amounts are from the job quest pages on ffxiv.consolegameswiki.com.
    /// </summary>
    private static readonly Dictionary<(uint Quest, uint Item), int> Amounts = new()
    {
        [(65540, 5498)] = 10, // Sap for Smiles: Maple Sap
        [(65541, 5352)] = 10, // Weapons of a Feather: Crow Feather
        [(65542, 4832)] = 10, // Haste Makes Waste: Marjoram
        [(65543, 5599)] = 15, // Dressed to Harvest: Grade 1 Carbonized Matter
        [(65544, 5542)] = 15, // Aromatic Aspirations: Chamomile
        [(65545, 4813)] = 15, // What Nature Giveth: Alligator Pear
        [(65546, 4839)] = 20, // A Feast to Say the Least: Laurel
        [(65547, 4792)] = 20, // Crisis of Faith: Ramhorn Zucchini
        [(65548, 5536)] = 20, // Botanist in a Bind: Mistletoe
        [(65549, 5395)] = 3, // Seeds of Hope: Spruce Log
        [(65642, 4304)] = 3, // A Test of Technique: Leather Choker
        [(65671, 5276)] = 12, // Geva's Gambit: Hard Leather
        [(65675, 2219)] = 3, // To Be the Wood: Square Maple Shield
        [(65676, 5364)] = 12, // Supplies for the Sick: Ash Lumber
        [(65744, 5509)] = 10, // My First Hatchet: Latex
        [(65793, 4640)] = 2, // Dodo It Yourself: Grilled Dodo
        [(65811, 2226)] = 3, // From Thigh to Neck: Bronze Hoplon
        [(65812, 5071)] = 12, // The Base Fundamentals: Bronze Plate
        [(65829, 2341)] = 3, // Hammer Time: Bronze Cross-pein Hammer
        [(65830, 5091)] = 12, // Riveting Ramblings: Bronze Rivets
        [(66114, 4564)] = 3, // The Second Principle: Antidote
        [(66116, 5515)] = 12, // All of Your Beeswax: Beeswax
        [(66120, 4575)] = 3, // Baleful Brews: Weak Blinding Potion
        [(66123, 3274)] = 3, // Once More unto the Breeches: Hempen Breeches
        [(66125, 5324)] = 12, // Alternative Applications: Undyed Hempen Cloth
        [(66135, 5106)] = 10, // My First Pickaxe: Copper Ore
        [(66136, 5432)] = 10, // Know Thy Land: Bone Chip
        [(66138, 5124)] = 10, // The Cutting Edge: Obsidian
        [(66139, 5519)] = 10, // Getting in Deep: Cinnabar
        [(66140, 5599)] = 15, // Old Wisdom, New Ways: Grade 1 Carbonized Matter
        [(66141, 5491)] = 15, // Water from Stone: Effervescent Water
        [(66142, 5125)] = 15, // Obsidian Race: Wyvern Obsidian
        [(66147, 4305)] = 3, // Gorgets Rising: Copper Gorget
        [(66149, 5086)] = 12, // Throw Some Rings on It: Copper Rings
        [(66179, 5138)] = 20, // Amethysts Are Forever: Raw Amethyst
        [(66180, 5168)] = 20, // To Die For: Jade
        [(66181, 5115)] = 20, // Gulley of Woes: Electrum Ore
        [(66182, 5121)] = 3, // Canyon of Regret: Darksteel Ore
        [(66184, 4599)] = 3, // Might Made Right: Hi-Potion of Strength
        [(66644, 4870)] = 5, // My First Fishing Rod: Lominsan Anchovy
        [(66645, 4874)] = 3, // Bigger Fish to Fry: Harbor Herring
        [(66647, 4882)] = 5, // Every Fish Has a Silver Lining: Navigator's Dagger
        [(66648, 4955)] = 5, // A Fish in Hot Water: Warmwater Trout
        [(66650, 4898)] = 10, // Like Fish Passing in the Night: Fullmoon Sardine
        [(66652, 4905)] = 5, // Fishing in the Rain: Raincaller
        [(66653, 5040)] = 5, // I Believe Fish Can Fly: Cloud Cutter
        [(67536, 12583)] = 3, // The Son Also Rises: Birch Lumber
        [(67541, 12596)] = 3, // Spinning the Truth: Crawler Silk
        [(67544, 12528)] = 3, // Leave It to Fremondain: Mythrite Rivets
        [(67585, 12878)] = 10, // Onions of Life Bestowing: Cyclops Onion
        [(67586, 12879)] = 10, // Two Nations, One Seed: Emerald Beans
        [(67587, 12579)] = 10, // Love for Harmony: Birch Log
        [(67588, 12900)] = 3, // Seeds Know No Borders: Chysahl Greens
        [(67602, 12601)] = 3, // Magic Marks the Spot: Enchanted Mythrite Ink
        [(67603, 12615)] = 3, // From Hells: Grade 1 Intelligence Dissolvent
        [(67617, 12534)] = 10, // Sellspade: Mythrite Ore
        [(67618, 12537)] = 10, // The Same Vein: Titanium Ore
        [(67619, 12535)] = 10, // Digging Deeper: Hardsilver Ore
        [(67620, 12538)] = 3, // The Hole Truth: Adamantite Ore
        [(67622, 12713)] = 3, // The Icepick Challenge: Icepick
        [(67623, 12769)] = 3, // Invasion of the Supper Snatchers: Shadowhisker
        [(68091, 17941)] = 20, // Thick Skin: Beggar's Mythril Ore
        [(68092, 17942)] = 20, // Pedal to the Metal: Feather Iron Ore
        [(68093, 17943)] = 20, // Where the Money Takes You: Serpentine
        [(68094, 17944)] = 5, // A Miner Success: Pummelite
        [(68157, 17945)] = 20, // You Say Popoto, I Say...: Wild Popoto
        [(68158, 17946)] = 20, // Walking for Walker's: Walker's Popoto
        [(68159, 17947)] = 20, // The White Death: Nanoriso
        [(68160, 17948)] = 5, // Edgyth's Winning Streak: Rhalgr's Streak
        [(68432, 17949)] = 3, // A Rousing Reunion: Deep Velodyna Carp
        [(68433, 17950)] = 3, // Search for the Spawning Grounds: Harutsuge Sprag
        [(68434, 17951)] = 3, // Always a Bigger Fish: Dafangshi
        [(68435, 17952)] = 5, // Farewell, and Thanks for the Fish: Giant Plesiosaur
    };

    public static int Amount(uint questId, uint itemId) => Amounts.GetValueOrDefault((questId, itemId), 1);

    /// <summary>Advice for quests that want more than the bare item.</summary>
    public static string? Advice(JobKind kind, int level) => kind switch
    {
        JobKind.Crafter when level == 20 => "This quest usually wants the item with any materia melded into it. Unlock melding first (see the Unlocks tab).",
        JobKind.Crafter when level is >= 25 and <= 60 => "Make it high quality (HQ) to be safe: many class quests from level 25 refuse normal quality.",
        _ => null,
    };
}

/// <summary>Quest lookups that need to know what the player has finished.</summary>
public sealed class QuestProgress
{
    /// <summary>The three city opening quests and the town each one belongs to.</summary>
    private static readonly Dictionary<uint, uint> OpeningTowns = new()
    {
        [65643] = 1, // Coming to Limsa Lominsa
        [65575] = 2, // Coming to Gridania
        [66130] = 3, // Coming to Ul'dah
    };

    /// <summary>The quest that makes the character a member of each Grand Company.</summary>
    private static readonly Dictionary<uint, uint> JoiningQuests = new()
    {
        [1] = 66217, // The Company You Keep (Maelstrom)
        [2] = 66216, // The Company You Keep (Twin Adder)
        [3] = 66218, // The Company You Keep (Immortal Flames)
    };

    private readonly GameData data;
    private readonly IReadOnlySet<uint> completed;
    private readonly PlayerOrigin? origin;

    // Answers of StepsTo, and the quests it has started on.
    private readonly Dictionary<uint, int?> steps = new();
    private readonly HashSet<uint> visited = new();
    private readonly Dictionary<uint, (QuestNode Quest, int Remaining)?> nextFor = new();

    public QuestProgress(GameData data, IReadOnlySet<uint> completed, PlayerOrigin? origin = null)
    {
        this.data = data;
        this.completed = completed;
        this.origin = origin;
    }

    public bool IsDone(uint questId) => this.completed.Contains(questId);

    public bool PrerequisitesDone(QuestNode q)
    {
        var previous = this.PreviousOf(q);
        if (previous.Length == 0)
            return true;
        return q.AnyPrevious ? previous.Any(this.IsDone) : previous.All(this.IsDone);
    }

    /// <summary>
    /// The quests that lead to this one. The game lists none for quests that only ask for a Grand
    /// Company, so someone who hasn't joined one yet is sent to its joining quest.
    /// </summary>
    private uint[] PreviousOf(QuestNode q) =>
        q.Previous.Length == 0 && this.origin is { StartTown: not 0, GrandCompany: 0 } && JoiningQuests.TryGetValue(q.GrandCompany, out var joining)
            ? new[] { joining }
            : q.Previous;

    /// <summary>False for quests this character can't take: another Grand Company's, or another city's opening.</summary>
    private bool ForMe(QuestNode q)
    {
        if (this.origin is not { } o)
            return true;
        if (q.GrandCompany != 0 && o.GrandCompany != 0 && q.GrandCompany != o.GrandCompany)
            return false;
        if (OpeningTowns.TryGetValue(q.QuestId, out var town) && o.StartTown != 0 && town != o.StartTown)
            return false;
        return true;
    }

    /// <summary>
    /// The longest chain of unfinished quests up to and including this one, taking the shortest way in
    /// where any one of several quests will do. Null when this character can never finish it.
    /// </summary>
    private int? StepsTo(uint questId)
    {
        // Keeps its own stack, because the main story alone is hundreds of quests deep.
        var pending = new Stack<uint>();
        pending.Push(questId);
        while (pending.Count > 0)
        {
            var id = pending.Peek();
            if (this.steps.ContainsKey(id))
            {
                pending.Pop();
                continue;
            }

            if (this.IsDone(id) || !this.data.Quests.TryGetValue(id, out var q))
            {
                this.steps[id] = 0;
                continue;
            }

            if (!this.ForMe(q))
            {
                this.steps[id] = null;
                continue;
            }

            var previous = this.PreviousOf(q);
            var open = previous.Where(p => !this.steps.ContainsKey(p)).ToList();
            if (open.Count > 0 && this.visited.Add(id))
            {
                foreach (var p in open)
                    pending.Push(p);
                continue;
            }

            // Anything still unknown on the second visit leads back here, so it can't be finished first.
            var before = previous.Select(p => this.steps.GetValueOrDefault(p)).DefaultIfEmpty(0).ToList();
            this.steps[id] = 1 + (q.AnyPrevious ? before.Min() : before.Contains(null) ? null : before.Max());
        }

        return this.steps[questId];
    }

    /// <summary>
    /// The quest to do now in order to eventually finish <paramref name="questId"/>: itself if it's open,
    /// otherwise the deepest unfinished prerequisite. Null when it's already done, unknown, or not
    /// possible for this character.
    /// </summary>
    public (QuestNode Quest, int Remaining)? NextFor(uint questId)
    {
        if (!this.nextFor.TryGetValue(questId, out var next))
            this.nextFor[questId] = next = this.FindNext(questId);
        return next;
    }

    private (QuestNode Quest, int Remaining)? FindNext(uint questId)
    {
        if (this.IsDone(questId) || !this.data.Quests.TryGetValue(questId, out var goal) || this.StepsTo(questId) == null)
            return null;

        var seen = new HashSet<uint> { questId };
        var pending = new Queue<QuestNode>();
        pending.Enqueue(goal);
        QuestNode? open = null;
        while (pending.Count > 0)
        {
            var q = pending.Dequeue();
            if (this.PrerequisitesDone(q))
            {
                // Lowest level first when several branches are open.
                if (open == null || q.Level < open.Level)
                    open = q;
                continue;
            }

            var missing = this.PreviousOf(q).Where(p => !this.IsDone(p));
            if (q.AnyPrevious)
            {
                // One is enough: follow the shortest way that is open to this character.
                missing = missing.Where(p => this.StepsTo(p) != null).OrderBy(p => this.StepsTo(p)).Take(1);
            }

            foreach (var p in missing)
            {
                if (seen.Add(p) && this.data.Quests.TryGetValue(p, out var node))
                    pending.Enqueue(node);
            }
        }

        return open == null ? null : (open, seen.Count);
    }

    /// <summary>The shortest way in when finishing any one of several quests will do.</summary>
    public (QuestNode Quest, int Remaining)? NextForAny(IEnumerable<uint> questIds)
    {
        var options = questIds.ToList();
        if (options.Any(this.IsDone))
            return null;
        return options.Select(this.NextFor).Where(n => n != null).OrderBy(n => n!.Value.Remaining).FirstOrDefault();
    }

    /// <summary>A quest outside the job's own chain (usually main story) that blocks this class quest.</summary>
    public QuestNode? Blocker(ProfessionQuest quest)
    {
        if (!this.data.Quests.TryGetValue(quest.QuestId, out var node) || this.PrerequisitesDone(node))
            return null;
        foreach (var p in node.Previous.Where(p => !this.IsDone(p)))
        {
            if (this.data.ProfessionQuestIds.Contains(p) || !this.data.Quests.TryGetValue(p, out var other))
                continue;

            // The guild's level 1 introduction is part of unlocking the job, not a real obstacle.
            if (other.Level <= 1 && this.PrerequisitesDone(other))
                continue;
            return other;
        }

        return null;
    }

    /// <summary>
    /// Unfinished class quests for a job up to a level, in order, stopping at the first one the
    /// player can't take because of another quest line.
    /// </summary>
    public (List<ProfessionQuest> Open, (ProfessionQuest Quest, QuestNode Blocker)? Blocked) Pending(uint classJobId, int maxLevel)
    {
        var open = new List<ProfessionQuest>();
        foreach (var q in this.data.ProfessionQuests.Where(q => q.ClassJobId == classJobId && q.Level <= maxLevel))
        {
            if (this.IsDone(q.QuestId))
                continue;
            if (this.Blocker(q) is { } blocker)
                return (open, (q, blocker));
            open.Add(q);
        }

        return (open, null);
    }
}
