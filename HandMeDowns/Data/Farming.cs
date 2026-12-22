using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace HandMeDowns.Data;

/// <summary>When to farm monster drops instead of buying them.</summary>
public enum FarmMode
{
    /// <summary>Only drops that no reachable vendor sells.</summary>
    WhenNotSold,
    Always,
    Never,
}

public enum CombatRole
{
    Tank,
    Melee,
    Ranged,
    Caster,
    Healer,
}

/// <summary>A combat class or job, with the player's level on it.</summary>
/// <param name="UnlockQuest">The quest that unlocks the job; 0 for a starting class.</param>
public sealed record CombatJob(JobInfo Info, CombatRole Role, uint BaseClassId, uint UnlockQuest, int Level = 0);

/// <summary>A cluster of monsters that drop an item.</summary>
/// <param name="Spawns">Separate places these monsters have been seen within about 100 yalms of the flag.</param>
public sealed record FarmSpot(IReadOnlyList<uint> Monsters, int MinLevel, int MaxLevel, int Spawns, PlaceInfo Place)
{
    public string LevelText => this.MinLevel == this.MaxLevel ? $"{this.MaxLevel}" : $"{this.MinLevel}-{this.MaxLevel}";
}

/// <summary>A retainer venture that brings back an item.</summary>
public sealed record HuntingVenture(int RetainerLevel, int Minutes, int MinAmount, int MaxAmount);

public sealed record FarmStop(FarmSpot Spot, List<(uint ItemId, int Amount)> Items);

/// <summary>Monster drops, combat jobs and hunting ventures.</summary>
public sealed partial class GameData
{
    private const uint DisciplesOfWarOrMagic = 34; // ClassJobCategory

    /// <summary>Where to farm each item that monsters drop.</summary>
    public Dictionary<uint, List<FarmSpot>> FarmSpots { get; } = new();

    public Dictionary<uint, HuntingVenture> Ventures { get; } = new();
    public Dictionary<uint, string> Monsters { get; } = new();
    public List<CombatJob> CombatJobs { get; } = new();

    public string MonsterNames(FarmSpot spot) =>
        string.Join(" and ", spot.Monsters.Select(m => this.Monsters.GetValueOrDefault(m, "monsters")).Distinct().Take(3));

    private void LoadFarming(IDataManager data)
    {
        var maps = data.GetExcelSheet<Map>();
        this.LoadFarmSpots((mapId, x, y) =>
        {
            if (!maps.TryGetRow(mapId, out var map) || map.TerritoryType.RowId == 0)
                return null;
            var (wx, wz) = MapCoords.MapToWorld(x, y, map);
            return new PlaceInfo(map.PlaceName.ValueNullable?.Name.ExtractText() ?? "?", map.TerritoryType.RowId, mapId, wx, wz, x, y);
        });

        var names = data.GetExcelSheet<BNpcName>();
        foreach (var id in this.FarmSpots.Values.SelectMany(s => s).SelectMany(s => s.Monsters).Distinct())
        {
            if (names.TryGetRow(id, out var name))
                this.Monsters[id] = name.Singular.ExtractText();
        }

        foreach (var job in data.GetExcelSheet<ClassJob>())
        {
            var isMagic = job.ClassJobCategory.RowId == 31;
            if (job.RowId == 0 || job.IsLimitedJob || !(isMagic || job.ClassJobCategory.RowId == 30))
                continue;
            CombatRole? role = job.Role switch
            {
                1 => CombatRole.Tank,
                2 => CombatRole.Melee,
                3 => isMagic ? CombatRole.Caster : CombatRole.Ranged,
                4 => CombatRole.Healer,
                _ => null,
            };
            var name = job.Name.ExtractText();
            if (role == null || name.Length == 0)
                continue;
            var info = new JobInfo(job.RowId, job.Abbreviation.ExtractText(), CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name), JobKind.Combat, -1, 0, Array.Empty<int>());
            this.CombatJobs.Add(new CombatJob(info, role.Value, job.ClassJobParent.RowId, job.UnlockQuest.RowId));
        }

        var targets = data.GetExcelSheet<RetainerTaskNormal>();
        foreach (var task in data.GetExcelSheet<RetainerTask>())
        {
            if (task.IsRandom || task.ClassJobCategory.RowId != DisciplesOfWarOrMagic || !targets.TryGetRow(task.Task.RowId, out var t))
                continue;
            this.AddVenture(t.Item.RowId, new HuntingVenture(task.RetainerLevel, task.MaxTimemin, t.Quantity[0], t.Quantity[^1]));
        }
    }

    internal void AddVenture(uint itemId, HuntingVenture venture)
    {
        if (this.FarmSpots.ContainsKey(itemId) && venture.MaxAmount > 0)
            this.Ventures.TryAdd(itemId, venture);
    }

    /// <summary>Reads the list built by tools/build_farm_spots.py. Spots on maps the game doesn't know are skipped.</summary>
    internal void LoadFarmSpots(Func<uint, float, float, PlaceInfo?> place)
    {
        using var stream = typeof(GameData).Assembly.GetManifestResourceStream("FarmSpots.csv")
            ?? throw new InvalidOperationException("FarmSpots.csv is missing from the plugin.");
        using var reader = new StreamReader(stream);
        reader.ReadLine(); // header
        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(',');
            if (f.Length < 8)
                continue;
            uint Id(string s) => uint.Parse(s, CultureInfo.InvariantCulture);
            float Coord(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            var item = Id(f[0]);
            if (!this.Items.ContainsKey(item) || place(Id(f[1]), Coord(f[5]), Coord(f[6])) is not { } where)
                continue;
            if (!this.FarmSpots.TryGetValue(item, out var list))
                this.FarmSpots[item] = list = new List<FarmSpot>();
            list.Add(new FarmSpot(f[7].Split(' ').Select(Id).ToArray(), (int)Id(f[2]), (int)Id(f[3]), (int)Id(f[4]), where));
        }
    }
}

/// <summary>Decides what to farm, where, on which job and how.</summary>
public static class FarmRoute
{
    /// <summary>Levels above the monsters at which any job kills them quickly and safely.</summary>
    private const int Comfortable = 10;

    public static int BestLevel(IEnumerable<CombatJob> fighters) => fighters.Select(f => f.Level).DefaultIfEmpty(0).Max();

    /// <summary>
    /// Keeps only the jobs the player has unlocked, then drops classes whose job is also in the list: they
    /// share a level with the job, and the job is stronger.
    /// </summary>
    public static List<CombatJob> WithoutBaseClasses(List<CombatJob> jobs, Func<uint, bool> questDone)
    {
        var unlocked = jobs.Where(j => j.UnlockQuest == 0 || questDone(j.UnlockQuest)).ToList();
        return unlocked.Where(j => !unlocked.Any(o => o.BaseClassId == j.Info.ClassJobId && o.Info.ClassJobId != j.Info.ClassJobId))
            .ToList();
    }

    /// <summary>
    /// Moves materials the player would otherwise buy to <see cref="MaterialSource.Farm"/> when a
    /// combat job can get them.
    /// </summary>
    public static void Assign(GameData data, IEnumerable<MaterialNeed> materials, int combatLevel, FarmMode mode)
    {
        if (mode == FarmMode.Never)
            return;
        foreach (var m in materials)
        {
            var sold = m.Source == MaterialSource.Vendor && data.VendorsByItem.ContainsKey(m.ItemId);
            if (m.Source is not (MaterialSource.Vendor or MaterialSource.Market) || (sold && mode != FarmMode.Always))
                continue;
            if (Best(data, m.ItemId, combatLevel) != null)
                m.Source = MaterialSource.Farm;
        }
    }

    /// <summary>The quickest spot for an item at a combat level, or null if every monster is too strong.</summary>
    public static FarmSpot? Best(GameData data, uint itemId, int combatLevel) =>
        Options(data, itemId, combatLevel).FirstOrDefault();

    private static IEnumerable<FarmSpot> Options(GameData data, uint itemId, int combatLevel) =>
        data.FarmSpots.TryGetValue(itemId, out var spots)
            ? spots.Where(s => s.MaxLevel <= combatLevel).OrderByDescending(s => Score(data, s, combatLevel))
            : Enumerable.Empty<FarmSpot>();

    /// <summary>
    /// More monsters in one place means less waiting for them to come back, which matters most. Past
    /// about ten there's always one up. Weaker monsters die faster, and a long trip costs a little.
    /// </summary>
    private static double Score(GameData data, FarmSpot spot, int combatLevel)
    {
        var score = (double)Math.Min(spot.Spawns, 10);
        score -= Math.Max(0, Comfortable - (combatLevel - spot.MaxLevel)) * 0.2;
        if (data.AetherytesByTerritory.TryGetValue(spot.Place.TerritoryId, out var list) && list.Count > 0)
            score -= Math.Min(3, list.Min(a => MathF.Sqrt(MathF.Pow(a.MapX - spot.Place.MapX, 2) + MathF.Pow(a.MapY - spot.Place.MapY, 2))) * 0.1);
        else
            score -= 3;
        return score;
    }

    /// <summary>Same monsters around the same place, even if each item's flag is a little apart.</summary>
    private static bool SamePlace(FarmSpot a, FarmSpot b) =>
        a.Place.MapId == b.Place.MapId
        && a.Monsters.Any(b.Monsters.Contains)
        && MathF.Abs(a.Place.MapX - b.Place.MapX) <= 2 && MathF.Abs(a.Place.MapY - b.Place.MapY) <= 2;

    /// <summary>As few places as possible: one spot often drops several things on the list.</summary>
    public static List<FarmStop> Build(GameData data, IEnumerable<(uint ItemId, int Amount)> items, int combatLevel)
    {
        var left = items.Where(i => i.Amount > 0 && Best(data, i.ItemId, combatLevel) != null).ToList();
        var stops = new List<FarmStop>();
        while (left.Count > 0)
        {
            var pick = left
                .SelectMany(i => Options(data, i.ItemId, combatLevel))
                .Select(s => (Spot: s, Items: left.Where(i => Options(data, i.ItemId, combatLevel).Any(o => SamePlace(s, o))).ToList()))
                .OrderByDescending(x => x.Items.Count)
                .ThenByDescending(x => Score(data, x.Spot, combatLevel))
                .ThenBy(x => x.Spot.Place.TerritoryId)
                .First();
            stops.Add(new FarmStop(pick.Spot, pick.Items));
            left.RemoveAll(pick.Items.Contains);
        }

        return stops.OrderBy(s => s.Spot.Place.TerritoryId).ThenBy(s => s.Spot.MaxLevel).ToList();
    }

    /// <summary>
    /// The job to farm on. When several are far enough above the monsters, instant ranged attacks win,
    /// because most of the time goes on reaching the next one; otherwise take the highest level.
    /// </summary>
    public static CombatJob? PickJob(IReadOnlyList<CombatJob> fighters, FarmSpot spot)
    {
        static int Preference(CombatRole r) => r switch
        {
            CombatRole.Ranged => 0,
            CombatRole.Tank => 1,
            CombatRole.Caster => 2,
            CombatRole.Melee => 3,
            _ => 4,
        };

        return fighters.Where(f => f.Level >= spot.MaxLevel + Comfortable).OrderBy(f => Preference(f.Role)).ThenByDescending(f => f.Level).FirstOrDefault()
            ?? fighters.OrderByDescending(f => f.Level).ThenBy(f => Preference(f.Role)).FirstOrDefault();
    }

    /// <summary>How to farm a stop quickly, in a few sentences.</summary>
    public static string Strategy(GameData data, FarmStop stop, CombatJob? job)
    {
        var spot = stop.Spot;
        var tips = new List<string>();
        var ahead = (job?.Level ?? 0) - spot.MaxLevel;
        if (job == null || ahead < 0)
            tips.Add($"You need a combat job at level {spot.MaxLevel} or higher.");
        else if (ahead < Comfortable)
            tips.Add($"They're close to your level, so fight one or two at a time on {job.Info.Name}.");
        else if (spot.Spawns < 4)
            tips.Add($"They're spread out: on {job.Info.Name}, hit each one from as far away as you can and keep moving.");
        else if (job.Role is CombatRole.Ranged or CombatRole.Caster)
            tips.Add($"On {job.Info.Name}, kill lone ones from range as you run past, and use area attacks where they stand together.");
        else
            tips.Add($"On {job.Info.Name}, hit several to gather them up, then finish them together with area attacks.");

        if (spot.Spawns > 1)
            tips.Add($"There are about {spot.Spawns} spawn points around the flag. Walk them in a circle so the first are back when you return.");

        // Somewhere to go when the first spot is empty or busy.
        var backup = Options(data, stop.Items[0].ItemId, Math.Max(job?.Level ?? 0, spot.MaxLevel))
            .FirstOrDefault(s => !SamePlace(s, spot) && s.Spawns > 1);
        if (backup != null)
            tips.Add($"If it's empty or crowded, try {(backup.Place.TerritoryId == spot.Place.TerritoryId ? string.Empty : backup.Place.Zone + " ")}({backup.Place.MapX:0.0}, {backup.Place.MapY:0.0}).");

        foreach (var (item, _) in stop.Items.Take(2))
        {
            if (data.Ventures.TryGetValue(item, out var v))
                tips.Add($"A combat retainer of level {v.RetainerLevel} or higher can bring {v.MinAmount}-{v.MaxAmount} {data.ItemName(item)} from a hunting venture (up to {v.Minutes} minutes), depending on its gear.");
        }

        return string.Join(" ", tips);
    }
}
