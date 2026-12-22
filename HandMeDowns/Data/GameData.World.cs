using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HandMeDowns.Data;

/// <summary>Quests, gear, fishing holes and vendor locations.</summary>
public sealed partial class GameData
{
    private const int FirstProfessionGenre = 165; // JournalGenre 165-175 = "Carpenter Quests" .. "Fisher Quests"

    // TerritoryIntendedUse 0 and 1 are towns and open-world zones. Housing wards, event areas and duties are left out.
    private const uint LastWalkableUse = 1;

    // BaseParam rows that matter to crafters and gatherers: GP, CP, Craftsmanship, Control, Gathering, Perception.
    internal static readonly uint[] DohDolStats = { 10, 11, 70, 71, 72, 73 };

    /// <summary>EXP a quest pays, from its factor and the ParamGrow row of its level.</summary>
    internal static int QuestExp(long factor, long scaledQuestXp, long modifier) => (int)(factor * scaledQuestXp * modifier / 100);

    /// <summary>Works out how the player gets hold of a class quest item.</summary>
    internal QuestItemSource QuestItemSourceOf(uint itemId, int questLevel, JobKind kind)
    {
        // From level 61 class quests use special items that are handed out, or only appear, during the quest.
        if (questLevel > 60)
            return QuestItemSource.DuringQuest;
        if (kind == JobKind.Fisher && this.Fishables.ContainsKey(itemId))
            return QuestItemSource.Fish;
        if (kind == JobKind.Gatherer && this.Gatherables.ContainsKey(itemId))
            return QuestItemSource.Gather;
        if (this.RecipesByResult.TryGetValue(itemId, out var recipes) && recipes.Any(r => r.IsOrdinary))
            return QuestItemSource.Craft;
        if (this.Gatherables.ContainsKey(itemId))
            return QuestItemSource.Gather;
        return this.VendorItems.Contains(itemId) ? QuestItemSource.Buy : QuestItemSource.DuringQuest;
    }

    /// <summary>Orders class quests by level, then prerequisites before the quests that need them.</summary>
    internal void SetProfessionQuests(IEnumerable<ProfessionQuest> quests)
    {
        var all = quests.ToList();
        this.ProfessionQuestIds.UnionWith(all.Select(q => q.QuestId));

        int Depth(uint id, int guard = 0) =>
            guard > 60 || !this.Quests.TryGetValue(id, out var n)
                ? 0
                : n.Previous.Where(this.ProfessionQuestIds.Contains).Select(p => Depth(p, guard + 1) + 1).DefaultIfEmpty(0).Max();

        this.ProfessionQuests.AddRange(all.OrderBy(q => q.Level).ThenBy(q => Depth(q.QuestId)).ThenBy(q => q.QuestId));
    }

    private static PlaceInfo? PlaceOf(Level level)
    {
        var territory = level.Territory.ValueNullable;
        var map = level.Map.ValueNullable;
        if (territory == null || map == null)
            return null;
        var (mx, my) = MapCoords.WorldToMap(level.X, level.Z, map.Value);
        return new PlaceInfo(
            territory.Value.PlaceName.ValueNullable?.Name.ExtractText() ?? "?",
            level.Territory.RowId,
            level.Map.RowId,
            level.X,
            level.Z,
            mx,
            my);
    }

    private void LoadQuests(IDataManager data)
    {
        var levels = data.GetExcelSheet<Level>();
        var residents = data.GetExcelSheet<ENpcResident>();
        var grow = data.GetExcelSheet<ParamGrow>();
        var profession = new List<ProfessionQuest>();

        foreach (var q in data.GetExcelSheet<Quest>())
        {
            var name = CleanQuestName(q.Name.ExtractText());
            if (name.Length == 0)
                continue;

            var level = q.ClassJobLevel.Count > 0 ? q.ClassJobLevel[0] : (ushort)0;
            var issuer = q.IssuerStart.RowId;
            this.Quests[q.RowId] = new QuestNode(
                q.RowId,
                name,
                level,
                q.ClassJobCategory0.ValueNullable?.Name.ExtractText() ?? string.Empty,
                q.PreviousQuest.Select(p => p.RowId).Where(p => p != 0).ToArray(),
                q.PreviousQuestJoin == 2,
                issuer,
                q.IssuerLocation.RowId,
                q.GrandCompany.RowId);

            if (!this.NpcNames.ContainsKey(issuer) && residents.TryGetRow(issuer, out var npc))
                this.NpcNames[issuer] = npc.Singular.ExtractText();
            if (!this.QuestPlaces.ContainsKey(q.IssuerLocation.RowId) && levels.TryGetRow(q.IssuerLocation.RowId, out var lv) && PlaceOf(lv) is { } place)
                this.QuestPlaces[q.IssuerLocation.RowId] = place;

            var job = this.JobById((uint)(8 + (int)q.JournalGenre.RowId - FirstProfessionGenre));
            if (job == null || q.JournalGenre.RowId < FirstProfessionGenre || !grow.TryGetRow(level, out var pg))
                continue;

            var items = new List<QuestItem>();
            foreach (var param in q.QuestParams)
            {
                if (!IsHandInParam(param.ScriptInstruction.ExtractText()) || !this.Items.ContainsKey(param.ScriptArg))
                    continue;
                items.Add(new QuestItem(param.ScriptArg, QuestHandIns.Amount(q.RowId, param.ScriptArg), this.QuestItemSourceOf(param.ScriptArg, level, job.Kind)));
            }

            // "Way of the ..." is open to every class and pays its EXP to whatever you're on.
            var openToAll = q.ClassJobCategory0.RowId == 1;
            profession.Add(new ProfessionQuest(
                q.RowId,
                name,
                job.ClassJobId,
                level,
                openToAll ? 0 : QuestExp(q.ExpFactor, pg.ScaledQuestXP, pg.QuestExpModifier),
                items));
        }

        this.SetProfessionQuests(profession);

        foreach (var client in data.GetExcelSheet<SatisfactionNpc>())
        {
            if (client.QuestRequired.RowId == 0 || !this.Quests.ContainsKey(client.QuestRequired.RowId))
                continue;
            var name = client.Npc.ValueNullable?.Singular.ExtractText();
            if (!string.IsNullOrEmpty(name))
                this.CustomDeliveries.Add(new CustomDelivery(name, client.LevelUnlock, client.QuestRequired.RowId));
        }
    }

    /// <summary>Hand-in items are the script values RITEM0, RITEM1 and so on.</summary>
    internal static bool IsHandInParam(string instruction) =>
        instruction.StartsWith("RITEM", StringComparison.Ordinal) && instruction.Length > 5 && instruction.Skip(5).All(char.IsAsciiDigit);

    /// <summary>Drops the quest-type symbol the game puts in front of some names.</summary>
    internal static string CleanQuestName(string name) => name.TrimStart('\ue0be', '\ue0bf', ' ');

    private void LoadFishing(IDataManager data)
    {
        foreach (var spot in data.GetExcelSheet<FishingSpot>())
        {
            var territory = spot.TerritoryType.ValueNullable;
            var map = territory?.Map.ValueNullable;
            var name = spot.PlaceName.ValueNullable?.Name.ExtractText();
            if (territory == null || map == null || spot.GatheringLevel == 0 || string.IsNullOrEmpty(name))
                continue;

            var fish = spot.Item.Select(i => i.RowId).Where(this.Items.ContainsKey).ToList();
            if (fish.Count == 0)
                continue;

            var (mx, my) = MapCoords.PixelToMap(spot.X, spot.Z, map.Value);
            var (wx, wz) = MapCoords.PixelToWorld(spot.X, spot.Z, map.Value);
            this.AddFishingHole(new FishingHole(
                name,
                spot.GatheringLevel,
                new PlaceInfo(territory.Value.PlaceName.ValueNullable?.Name.ExtractText() ?? "?", territory.Value.RowId, territory.Value.Map.RowId, wx, wz, mx, my),
                fish));
        }
    }

    internal void AddFishingHole(FishingHole hole)
    {
        this.FishingHoles.Add(hole);
        foreach (var f in hole.Fish)
        {
            if (!this.Fishables.TryGetValue(f, out var list))
                this.Fishables[f] = list = new List<FishingHole>();
            list.Add(hole);
        }
    }

    private void LoadGear(IDataManager data)
    {
        var jobsByCategory = new Dictionary<uint, IReadOnlySet<uint>>();
        foreach (var c in data.GetExcelSheet<ClassJobCategory>())
        {
            var flags = new[] { c.CRP, c.BSM, c.ARM, c.GSM, c.LTW, c.WVR, c.ALC, c.CUL, c.MIN, c.BTN, c.FSH };
            var set = Enumerable.Range(0, flags.Length).Where(i => flags[i]).Select(i => (uint)(8 + i)).ToHashSet();
            if (set.Count > 0)
                jobsByCategory[c.RowId] = set;
        }

        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.EquipSlotCategory.RowId == 0 || !this.Items.ContainsKey(item.RowId) || !jobsByCategory.TryGetValue(item.ClassJobCategory.RowId, out var jobs))
                continue;
            var slot = item.EquipSlotCategory.ValueNullable is { } s ? SlotOf(s) : null;
            if (slot == null || !item.BaseParam.Any(p => DohDolStats.Contains(p.RowId)))
                continue;
            this.Gear.Add(new GearInfo(item.RowId, slot.Value, item.LevelEquip, (int)item.LevelItem.RowId, item.IsUnique, jobs));
        }
    }

    private static GearSlot? SlotOf(EquipSlotCategory s) =>
        s.MainHand > 0 ? GearSlot.MainHand
        : s.OffHand > 0 ? GearSlot.OffHand
        : s.Body > 0 ? GearSlot.Body
        : s.Head > 0 ? GearSlot.Head
        : s.Gloves > 0 ? GearSlot.Hands
        : s.Legs > 0 ? GearSlot.Legs
        : s.Feet > 0 ? GearSlot.Feet
        : s.Ears > 0 ? GearSlot.Ears
        : s.Neck > 0 ? GearSlot.Neck
        : s.Wrists > 0 ? GearSlot.Wrists
        : s.FingerL > 0 || s.FingerR > 0 ? GearSlot.Ring
        : null;

    /// <summary>
    /// Finds who sells what and where they stand. NPCs link to gil shops directly or through a
    /// menu (TopicSelect) or a condition (PreHandler). Vendors the Level sheet doesn't place are skipped.
    /// </summary>
    private void LoadVendorPlaces(IDataManager data)
    {
        var shops = OpenShops(data).ToDictionary(s => s.Shop, s => s.Items);

        var links = new Dictionary<uint, List<uint>>();
        foreach (var t in data.GetExcelSheet<TopicSelect>())
            links[t.RowId] = t.Shop.Select(s => s.RowId).Where(id => id != 0).ToList();
        foreach (var p in data.GetExcelSheet<PreHandler>())
            links[p.RowId] = new List<uint> { p.Target.RowId };

        var places = new Dictionary<uint, PlaceInfo>();
        foreach (var l in data.GetExcelSheet<Level>())
        {
            if (l.Type != 8 || places.ContainsKey(l.Object.RowId))
                continue;
            if (l.Territory.ValueNullable is not { } zone || zone.TerritoryIntendedUse.RowId > LastWalkableUse)
                continue;
            if (PlaceOf(l) is { } place && this.NearestAetheryte(place) != null)
                places[l.Object.RowId] = place;
        }

        var residents = data.GetExcelSheet<ENpcResident>();
        foreach (var npc in data.GetExcelSheet<ENpcBase>())
        {
            if (!places.TryGetValue(npc.RowId, out var place))
                continue;
            var items = ShopItems(npc.ENpcData.Select(d => d.RowId), shops, links);
            if (items.Count == 0)
                continue;
            var name = residents.TryGetRow(npc.RowId, out var r) ? r.Singular.ExtractText() : string.Empty;
            this.AddVendor(new VendorInfo(npc.RowId, name.Length > 0 ? name : "vendor", place), items);
        }
    }

    /// <summary>Gil shops and wares anyone can buy, leaving out those behind a quest, achievement or seasonal event.</summary>
    private static IEnumerable<(uint Shop, List<uint> Items)> OpenShops(IDataManager data)
    {
        var shops = data.GetExcelSheet<GilShop>();
        foreach (var shop in data.GetSubrowExcelSheet<GilShopItem>())
        {
            if (!shops.TryGetRow(shop.RowId, out var info) || info.Quest.RowId != 0 || info.FestivalId != 0)
                continue;
            yield return (shop.RowId, shop
                .Where(e => e.Item.RowId != 0 && e.AchievementRequired.RowId == 0 && e.QuestRequired.All(q => q.RowId == 0))
                .Select(e => e.Item.RowId)
                .ToList());
        }
    }

    internal static HashSet<uint> ShopItems(IEnumerable<uint> handlers, Dictionary<uint, List<uint>> shops, Dictionary<uint, List<uint>> links)
    {
        var items = new HashSet<uint>();
        var seen = new HashSet<uint>();
        var pending = new Stack<uint>(handlers.Where(h => h != 0));
        while (pending.Count > 0)
        {
            var h = pending.Pop();
            if (!seen.Add(h))
                continue;
            if (shops.TryGetValue(h, out var sold))
                items.UnionWith(sold);
            if (links.TryGetValue(h, out var next))
            {
                foreach (var n in next)
                    pending.Push(n);
            }
        }

        return items;
    }

    internal void AddVendor(VendorInfo vendor, IEnumerable<uint> items)
    {
        foreach (var id in items)
        {
            if (!this.VendorsByItem.TryGetValue(id, out var list))
                this.VendorsByItem[id] = list = new List<VendorInfo>();
            list.Add(vendor);
        }
    }
}
