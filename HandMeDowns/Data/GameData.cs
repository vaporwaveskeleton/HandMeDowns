using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace HandMeDowns.Data;

/// <summary>
/// Read-only indexes over the game's Excel sheets. Built once on a background thread.
/// </summary>
public sealed partial class GameData
{
    private const uint CrystalUiCategory = 59;

    public IReadOnlyList<JobInfo> Jobs { get; private set; } = Array.Empty<JobInfo>();
    public Dictionary<uint, ItemInfo> Items { get; } = new();
    public Dictionary<uint, RecipeInfo> Recipes { get; } = new();
    public Dictionary<uint, List<RecipeInfo>> RecipesByResult { get; } = new();
    public Dictionary<int, List<RecipeInfo>> RecipesByCraftType { get; } = new();
    public HashSet<uint> VendorItems { get; } = new();
    public Dictionary<uint, GatherSource> Gatherables { get; } = new();
    public List<LeveInfo> Leves { get; } = new();
    public Dictionary<uint, List<AetheryteInfo>> AetherytesByTerritory { get; } = new();

    /// <summary>The aetheryte the game associates with a zone, for zones without one of their own.</summary>
    public Dictionary<uint, AetheryteInfo> HomeAetheryte { get; } = new();

    /// <summary>Region (PlaceName row, for example La Noscea) of each territory.</summary>
    public Dictionary<uint, uint> TerritoryRegions { get; } = new();

    public Dictionary<uint, List<VendorInfo>> VendorsByItem { get; } = new();
    public List<FishingHole> FishingHoles { get; } = new();
    public Dictionary<uint, List<FishingHole>> Fishables { get; } = new();
    public Dictionary<uint, QuestNode> Quests { get; } = new();
    public Dictionary<uint, string> NpcNames { get; } = new();

    /// <summary>Where quest givers stand, by Level row.</summary>
    public Dictionary<uint, PlaceInfo> QuestPlaces { get; } = new();

    /// <summary>Class quests of every crafter and gatherer, by level and then in story order.</summary>
    public List<ProfessionQuest> ProfessionQuests { get; } = new();
    public HashSet<uint> ProfessionQuestIds { get; } = new();
    public List<CustomDelivery> CustomDeliveries { get; } = new();
    public List<GearInfo> Gear { get; } = new();
    private Dictionary<(uint Job, GearSlot Slot), List<GearInfo>>? gearIndex;
    private Dictionary<uint, GearInfo>? gearById;

    /// <summary>EXP needed to go from level N to N+1, indexed by N.</summary>
    public int[] ExpToNext { get; private set; } = Array.Empty<int>();

    public int MaxLevel { get; private set; } = 100;

    public bool IsLoaded { get; private set; }
    public string? LoadError { get; private set; }

    public static Task<GameData> LoadAsync(IDataManager data, IPluginLog log)
    {
        return Task.Run(() =>
        {
            var gd = new GameData();
            try
            {
                gd.Load(data);
                gd.IsLoaded = true;
                log.Information($"Hand Me Downs: indexed {gd.Recipes.Count} recipes, {gd.Gatherables.Count} gatherables, {gd.VendorItems.Count} vendor items, {gd.Leves.Count} leves.");
            }
            catch (Exception ex)
            {
                gd.LoadError = ex.Message;
                log.Error(ex, "Hand Me Downs: failed to index game data");
            }

            return gd;
        });
    }

    public JobInfo? JobById(uint classJobId) => this.Jobs.FirstOrDefault(j => j.ClassJobId == classJobId);

    public JobInfo? JobByCraftType(int craftType) => this.Jobs.FirstOrDefault(j => j.CraftType == craftType);

    public ItemInfo? Item(uint id) => this.Items.TryGetValue(id, out var i) ? i : null;

    public string ItemName(uint id) => this.Items.TryGetValue(id, out var i) ? i.Name : $"Item #{id}";

    public bool IsCraftable(uint itemId) => this.RecipesByResult.ContainsKey(itemId);

    public int ExpForLevel(int level) =>
        level >= 0 && level < this.ExpToNext.Length ? this.ExpToNext[level] : 0;

    public IReadOnlyList<GearInfo> GearFor(uint classJobId, GearSlot slot)
    {
        this.gearIndex ??= this.Gear
            .SelectMany(g => g.Jobs.Select(j => (Key: (j, g.Slot), Gear: g)))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Gear).ToList());
        return this.gearIndex.TryGetValue((classJobId, slot), out var list) ? list : Array.Empty<GearInfo>();
    }

    public GearInfo? GearById(uint itemId)
    {
        this.gearById ??= this.Gear.ToDictionary(g => g.ItemId);
        return this.gearById.GetValueOrDefault(itemId);
    }

    /// <summary>Level needed to gather or catch an item.</summary>
    public int GatherLevel(uint itemId) =>
        this.Gatherables.TryGetValue(itemId, out var g) ? g.LevelNeeded
        : this.Fishables.TryGetValue(itemId, out var f) ? f.Min(h => h.Level)
        : 1;

    public PlaceInfo? QuestPlace(QuestNode q) => this.QuestPlaces.GetValueOrDefault(q.IssuerLevelId);

    private void Load(IDataManager data)
    {
        this.LoadJobs(data);
        this.LoadItems(data);
        this.LoadRecipes(data);
        this.LoadVendors(data);
        this.LoadAetherytes(data);
        this.LoadGathering(data);
        this.LoadLeves(data);
        this.LoadExp(data);
        this.LoadFishing(data);
        this.LoadGear(data);
        this.LoadQuests(data);
        this.LoadVendorPlaces(data);
        this.LoadFarming(data);
    }

    private void LoadJobs(IDataManager data)
    {
        var classJobs = data.GetExcelSheet<ClassJob>();
        var categories = data.GetExcelSheet<ClassJobCategory>();

        // Single-job categories (named exactly like the abbreviation) are what levequests reference.
        var categoryByName = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in categories)
        {
            var n = c.Name.ExtractText();
            if (!string.IsNullOrEmpty(n) && !categoryByName.ContainsKey(n))
                categoryByName[n] = c.RowId;
        }

        var jobs = new List<JobInfo>();

        // ClassJob rows 8-15 are CRP..CUL and line up with CraftType rows 0-7; 16-18 are MIN, BTN, FSH.
        for (uint id = 8; id <= 18; id++)
        {
            if (!classJobs.TryGetRow(id, out var cj))
                continue;

            var abbr = cj.Abbreviation.ExtractText();
            var name = cj.Name.ExtractText();
            if (name.Length > 0)
                name = char.ToUpperInvariant(name[0]) + name[1..];

            var kind = id <= 15 ? JobKind.Crafter : id == 18 ? JobKind.Fisher : JobKind.Gatherer;
            var gatheringTypes = id switch
            {
                16 => new[] { 0, 1 }, // Mining, Quarrying
                17 => new[] { 2, 3 }, // Logging, Harvesting
                _ => Array.Empty<int>(),
            };

            categoryByName.TryGetValue(abbr, out var catId);
            jobs.Add(new JobInfo(id, abbr, name, kind, kind == JobKind.Crafter ? (int)(id - 8) : -1, catId, gatheringTypes));
        }

        this.Jobs = jobs;
    }

    private void LoadItems(IDataManager data)
    {
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.RowId == 0)
                continue;
            var name = item.Name.ExtractText();
            if (string.IsNullOrEmpty(name))
                continue;

            this.Items[item.RowId] = new ItemInfo(
                item.RowId,
                name,
                item.Icon,
                item.PriceMid,
                item.ItemUICategory.RowId == CrystalUiCategory,
                item.IsUntradable,
                item.CanBeHq,
                item.PriceLow,
                item.ItemSearchCategory.RowId != 0 && !item.IsUntradable);
        }
    }

    private void LoadRecipes(IDataManager data)
    {
        foreach (var r in data.GetExcelSheet<Recipe>())
        {
            var result = r.ItemResult.RowId;
            if (result == 0 || !this.Items.ContainsKey(result))
                continue;

            var rlt = r.RecipeLevelTable.ValueNullable;
            if (rlt == null)
                continue;

            var ingredients = new List<Ingredient>();
            for (var i = 0; i < r.Ingredient.Count; i++)
            {
                var itemId = r.Ingredient[i].RowId;
                var amount = r.AmountIngredient[i];
                if (itemId == 0 || amount == 0)
                    continue;
                ingredients.Add(new Ingredient(itemId, amount));
            }

            if (ingredients.Count == 0)
                continue;

            var info = new RecipeInfo(
                r.RowId,
                result,
                Math.Max(1, (int)r.AmountResult),
                (int)r.CraftType.RowId,
                rlt.Value.ClassJobLevel,
                rlt.Value.Stars,
                r.IsExpert,
                r.IsSpecializationRequired,
                r.SecretRecipeBook.RowId != 0,
                r.Quest.RowId != 0,
                r.ExpRewarded,
                r.CanHq,
                ingredients)
            {
                NeedsSpecialGear = r.ItemRequired.RowId != 0 || r.StatusRequired.RowId != 0,
                ForDelivery = ingredients.Any(i => this.Item(i.ItemId)?.IsUntradable == true)
                    || (this.Items[result].IsUntradable && r.ItemResult.ValueNullable?.AlwaysCollectable != true),
            };

            this.Recipes[info.RecipeId] = info;
            if (!this.RecipesByResult.TryGetValue(result, out var byResult))
                this.RecipesByResult[result] = byResult = new List<RecipeInfo>();
            byResult.Add(info);
            if (!this.RecipesByCraftType.TryGetValue(info.CraftType, out var byType))
                this.RecipesByCraftType[info.CraftType] = byType = new List<RecipeInfo>();
            byType.Add(info);
        }

        // Prefer the "plain" recipe first when an item has several.
        foreach (var list in this.RecipesByResult.Values)
            list.Sort((a, b) => Score(a).CompareTo(Score(b)));

        static int Score(RecipeInfo r) =>
            (r.IsExpert ? 1000 : 0) + (r.NeedsBook ? 100 : 0) + (r.IsSpecialist ? 100 : 0) + (r.NeedsQuest ? 50 : 0) + r.Level;
    }

    private void LoadVendors(IDataManager data)
    {
        foreach (var (_, items) in OpenShops(data))
            this.VendorItems.UnionWith(items);
    }

    private void LoadGathering(IDataManager data)
    {
        var gatheringItems = data.GetExcelSheet<GatheringItem>();
        var exported = data.GetExcelSheet<ExportedGatheringPoint>();
        var transient = data.GetExcelSheet<GatheringPointTransient>();

        // GatheringPointBase -> concrete points (each has a zone).
        var pointsByBase = new Dictionary<uint, List<GatheringPoint>>();
        foreach (var gp in data.GetExcelSheet<GatheringPoint>())
        {
            // Territories 0 and 1 are placeholders with no zone name and no map.
            if (gp.TerritoryType.RowId <= 1)
                continue;
            var baseId = gp.GatheringPointBase.RowId;
            if (!pointsByBase.TryGetValue(baseId, out var list))
                pointsByBase[baseId] = list = new List<GatheringPoint>();
            list.Add(gp);
        }

        foreach (var pb in data.GetExcelSheet<GatheringPointBase>())
        {
            var type = (int)pb.GatheringType.RowId;
            if (type > 3) // spearfishing etc.
                continue;
            if (!pointsByBase.TryGetValue(pb.RowId, out var points))
                continue;

            foreach (var itemRef in pb.Item)
            {
                if (itemRef.RowId == 0 || !gatheringItems.TryGetRow(itemRef.RowId, out var gi))
                    continue;

                foreach (var gp in points)
                    this.AddGatherLocation(exported, transient, gi, pb, gp);
            }
        }

        // Hidden items are not in any node's item slots. GatheringItemPoint lists the nodes they appear at.
        foreach (var rows in data.GetSubrowExcelSheet<GatheringItemPoint>())
        {
            if (!gatheringItems.TryGetRow(rows.RowId, out var gi))
                continue;
            foreach (var row in rows)
            {
                var gp = row.GatheringPoint.ValueNullable;
                if (gp == null || gp.Value.TerritoryType.RowId <= 1)
                    continue;
                var pb = gp.Value.GatheringPointBase.ValueNullable;
                if (pb == null || pb.Value.GatheringType.RowId > 3) // spearfishing etc.
                    continue;

                this.AddGatherLocation(exported, transient, gi, pb.Value, gp.Value);
            }
        }

        foreach (var src in this.Gatherables.Values)
        {
            if (src.MinNodeLevel == int.MaxValue && src.Locations.Count > 0)
                src.MinNodeLevel = src.Locations.Min(l => l.NodeLevel);
            src.Locations.Sort((a, b) => a.Timed != b.Timed ? a.Timed.CompareTo(b.Timed) : a.NodeLevel.CompareTo(b.NodeLevel));
        }

        // Items with no place to gather them are not shown as gatherable.
        foreach (var id in this.Gatherables.Where(kv => kv.Value.Locations.Count == 0).Select(kv => kv.Key).ToList())
            this.Gatherables.Remove(id);
    }

    /// <summary>Records one node that yields an item, creating the item's source the first time it is seen.</summary>
    private void AddGatherLocation(
        ExcelSheet<ExportedGatheringPoint> exported,
        ExcelSheet<GatheringPointTransient> transient,
        GatheringItem gi,
        GatheringPointBase pb,
        GatheringPoint gp)
    {
        var itemId = gi.Item.RowId;
        if (itemId == 0 || !this.Items.ContainsKey(itemId))
            return;

        var type = (int)pb.GatheringType.RowId;
        if (!this.Gatherables.TryGetValue(itemId, out var src))
        {
            src = new GatherSource
            {
                ItemId = itemId,
                ItemLevel = gi.GatheringItemLevel.ValueNullable?.GatheringItemLevel ?? pb.GatheringLevel,
                Hidden = gi.IsHidden,
            };
            this.Gatherables[itemId] = src;
        }

        src.GatheringTypes.Add(type);

        var t = transient.GetRowOrDefault(gp.RowId);
        var timed = t != null && (t.Value.GatheringRarePopTimeTable.RowId != 0 || IsEphemeral(t.Value));
        var spawn = timed ? SpawnOf(t!.Value) : null;
        if (!timed)
            src.MinNodeLevel = Math.Min(src.MinNodeLevel, pb.GatheringLevel);

        var territory = gp.TerritoryType.ValueNullable;
        if (territory == null)
            return;
        var placeName = gp.PlaceName.ValueNullable?.Name.ExtractText();
        var zoneName = territory.Value.PlaceName.ValueNullable?.Name.ExtractText() ?? "?";
        var label = string.IsNullOrEmpty(placeName) || placeName == zoneName ? zoneName : $"{zoneName} — {placeName}";

        // The same place with a different node kind is a different location (a Miner cannot use a Botanist's node).
        if (src.Locations.Any(l => l.TerritoryId == territory.Value.RowId && l.PlaceName == label && l.NodeLevel == pb.GatheringLevel && l.GatheringType == type))
            return;

        var coords = exported.GetRowOrDefault(pb.RowId);
        var map = territory.Value.Map.ValueNullable;
        float wx = coords?.X ?? 0, wz = coords?.Y ?? 0;
        var (mx, my) = map != null ? MapCoords.WorldToMap(wx, wz, map.Value) : (0f, 0f);

        // Special zones such as the Diadem are not part of the ordinary open world.
        var openWorld = territory.Value.TerritoryIntendedUse.RowId <= LastWalkableUse;

        src.Locations.Add(new NodeLocation(
            territory.Value.RowId,
            territory.Value.Map.RowId,
            label,
            wx,
            wz,
            mx,
            my,
            pb.GatheringLevel,
            type,
            openWorld,
            timed,
            spawn));
    }

    /// <summary>
    /// Nearest aetheryte in the same zone as a node, by map distance. <paramref name="usable"/> skips
    /// aetherytes it rejects, such as ones the player hasn't attuned to.
    /// </summary>
    public (AetheryteInfo Aetheryte, float Distance)? NearestAetheryte(NodeLocation l, Func<uint, bool>? usable = null)
    {
        if (!this.AetherytesByTerritory.TryGetValue(l.TerritoryId, out var list) || list.Count == 0)
            return null;
        return Nearest(list, l.MapX, l.MapY, usable);
    }

    /// <summary>
    /// Nearest aetheryte to a place, falling back to the one that serves its zone. <paramref name="usable"/>
    /// skips aetherytes it rejects, including that fallback.
    /// </summary>
    public AetheryteInfo? NearestAetheryte(PlaceInfo p, Func<uint, bool>? usable = null)
    {
        if (this.AetherytesByTerritory.TryGetValue(p.TerritoryId, out var list) && list.Count > 0
            && Nearest(list, p.MapX, p.MapY, usable) is { } near)
            return near.Aetheryte;
        return this.HomeAetheryte.GetValueOrDefault(p.TerritoryId) is { } home && (usable == null || usable(home.AetheryteId))
            ? home
            : null;
    }

    private static (AetheryteInfo Aetheryte, float Distance)? Nearest(List<AetheryteInfo> list, float x, float y, Func<uint, bool>? usable = null)
    {
        var best = list
            .Where(a => usable == null || usable(a.AetheryteId))
            .Select(a => (a, d: MathF.Sqrt(((a.MapX - x) * (a.MapX - x)) + ((a.MapY - y) * (a.MapY - y)))))
            .OrderBy(x => x.d)
            .FirstOrDefault();
        return best.a == null ? null : (best.a, best.d);
    }

    // Times in the sheets are written as HHMM (Eorzea time).
    private static int HhmmToMinutes(int hhmm) => ((hhmm / 100) * 60) + (hhmm % 100);

    private static SpawnInfo? SpawnOf(GatheringPointTransient t)
    {
        if (IsEphemeral(t))
            return new SpawnInfo(new[] { HhmmToMinutes(t.EphemeralStartTime) }, HhmmToMinutes(t.EphemeralEndTime));
        var pop = t.GatheringRarePopTimeTable.ValueNullable;
        if (pop == null)
            return null;
        var starts = new List<int>();
        var longest = 0;
        for (var i = 0; i < pop.Value.StartTime.Count; i++)
        {
            var s = pop.Value.StartTime[i];
            var duration = i < pop.Value.Duration.Count ? pop.Value.Duration[i] : 0;
            if (s == 0 && duration == 0 && i > 0)
                continue;
            if (s >= 2400 || starts.Contains(HhmmToMinutes(s)))
                continue;
            starts.Add(HhmmToMinutes(s));
            longest = Math.Max(longest, HhmmToMinutes(duration));
        }

        return starts.Count > 0 ? new SpawnInfo(starts.OrderBy(x => x).ToArray(), null, longest) : null;
    }

    private void LoadAetherytes(IDataManager data)
    {
        var markers = data.GetSubrowExcelSheet<MapMarker>();
        foreach (var a in data.GetExcelSheet<Aetheryte>())
        {
            if (!a.IsAetheryte || a.Territory.RowId == 0)
                continue;
            var name = a.PlaceName.ValueNullable?.Name.ExtractText();
            if (string.IsNullOrEmpty(name))
                continue;
            var map = a.Map.ValueNullable ?? a.Territory.ValueNullable?.Map.ValueNullable;
            if (map == null)
                continue;

            float? mx = null, my = null;
            if (markers.TryGetRow(map.Value.MapMarkerRange, out var range))
            {
                foreach (var mk in range)
                {
                    if (mk.DataType == 3 && mk.DataKey.RowId == a.RowId)
                    {
                        (mx, my) = MapCoords.PixelToMap(mk.X, mk.Y, map.Value);
                        break;
                    }
                }
            }

            if (mx == null && a.Level.Count > 0 && a.Level[0].ValueNullable is { } lvl)
                (mx, my) = MapCoords.WorldToMap(lvl.X, lvl.Z, map.Value);
            if (mx == null)
                continue;

            if (!this.AetherytesByTerritory.TryGetValue(a.Territory.RowId, out var list))
                this.AetherytesByTerritory[a.Territory.RowId] = list = new List<AetheryteInfo>();
            list.Add(new AetheryteInfo(a.RowId, name, a.Territory.RowId, mx.Value, my!.Value));
        }

        var byId = this.AetherytesByTerritory.Values.SelectMany(l => l).ToDictionary(a => a.AetheryteId);
        foreach (var t in data.GetExcelSheet<TerritoryType>())
        {
            this.TerritoryRegions[t.RowId] = t.PlaceNameRegion.RowId;
            if (byId.TryGetValue(t.Aetheryte.RowId, out var home))
                this.HomeAetheryte[t.RowId] = home;
        }
    }

    // Ephemeral nodes have a real time window; normal nodes leave both ends equal (0 or 65535).
    private static bool IsEphemeral(GatheringPointTransient t) =>
        t.EphemeralStartTime != t.EphemeralEndTime && t.EphemeralStartTime != 65535 && t.EphemeralEndTime != 65535;

    private void LoadLeves(IDataManager data)
    {
        var jobCategories = this.Jobs.Where(j => j.ClassJobCategoryId != 0).Select(j => j.ClassJobCategoryId).ToHashSet();

        var craftLeves = new Dictionary<uint, CraftLeve>();
        foreach (var cl in data.GetExcelSheet<CraftLeve>())
        {
            if (cl.Leve.RowId != 0)
                craftLeves[cl.Leve.RowId] = cl;
        }

        foreach (var leve in data.GetExcelSheet<Leve>())
        {
            if (leve.RowId == 0 || !jobCategories.Contains(leve.ClassJobCategory.RowId))
                continue;
            var name = leve.Name.ExtractText();
            if (string.IsNullOrEmpty(name))
                continue;

            var turnIns = new List<Ingredient>();
            var repeats = 0;
            if (craftLeves.TryGetValue(leve.RowId, out var cl))
            {
                repeats = cl.Repeats;
                for (var i = 0; i < cl.Item.Count; i++)
                {
                    var id = cl.Item[i].RowId;
                    var count = cl.ItemCount[i];
                    if (id != 0 && count > 0)
                        turnIns.Add(new Ingredient(id, count));
                }
            }

            uint terr = 0, mapId = 0;
            float x = 0, z = 0;
            var lvl = leve.LevelLevemete.ValueNullable;
            if (lvl != null)
            {
                terr = lvl.Value.Territory.RowId;
                mapId = lvl.Value.Map.RowId;
                x = lvl.Value.X;
                z = lvl.Value.Z;
            }

            this.Leves.Add(new LeveInfo(
                leve.RowId,
                name,
                leve.ClassJobLevel,
                leve.ClassJobCategory.RowId,
                leve.PlaceNameIssued.ValueNullable?.Name.ExtractText() ?? string.Empty,
                leve.ExpReward,
                leve.GilReward,
                terr,
                mapId,
                x,
                z,
                turnIns,
                repeats));
        }

        this.Leves.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : string.CompareOrdinal(a.Name, b.Name));
    }

    private void LoadExp(IDataManager data)
    {
        var rows = data.GetExcelSheet<ParamGrow>();
        var exp = new List<int> { 0 };
        for (uint level = 1; level < 200; level++)
        {
            if (!rows.TryGetRow(level, out var row) || row.ExpToNext <= 0)
                break;
            exp.Add(row.ExpToNext);
        }

        var maxRecipe = this.Recipes.Values.Where(r => r.Stars == 0).Select(r => r.Level).DefaultIfEmpty(100).Max();
        // The sheet has a number for the level cap itself too. Leaving it out makes ExpForLevel(MaxLevel) 0,
        // which is how the rest of the plugin recognises a finished job.
        this.MaxLevel = Math.Min(maxRecipe, exp.Count - 1);
        this.ExpToNext = exp.Take(this.MaxLevel).ToArray();
    }
}
