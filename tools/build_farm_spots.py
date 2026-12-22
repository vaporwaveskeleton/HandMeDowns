#!/usr/bin/env python3
"""Builds HandMeDowns/Data/FarmSpots.csv: where to farm each crafting ingredient that monsters drop.

The game's own files don't say what monsters drop, so this uses the tables FFXIV Teamcraft publishes
(MIT licence, see THIRD-PARTY-NOTICES.md) plus a few drops listed on ffxiv.consolegameswiki.com.

usage: build_farm_spots.py <folder with drop-sources.json, monsters.json> <folder with game sheet CSVs>
  Teamcraft: https://github.com/ffxiv-teamcraft/ffxiv-teamcraft/tree/staging/libs/data/src/lib/json
  Sheets:    https://github.com/xivapi/ffxiv-datamining/tree/master/csv/en (Item, Recipe, Map, TerritoryType)
"""
import collections
import csv
import json
import math
import os
import statistics
import sys

# Drops missing from the Teamcraft table: item -> monster names (BNpcName rows).
EXTRA = {
    27732: [8511],  # Smilodon Skin: smilodon
    27733: [8577],  # Green Glider Skin: green glider
    27734: [8604],  # Atrociraptor Skin: atrociraptor
    27735: [8563],  # Zonure Skin: flame zonure
    27736: [8630],  # Sea Swallow Skin: tempest swallow
    27756: [8552, 8553],  # Ovim Fleece: ovim billy, ovim nanny
    27763: [8507],  # Hoptrap Leaf: hoptrap
    27764: [8506],  # Silkmoth Scales: silkmoth
    27773: [8613],  # Vampire Cup Vine: vampire cup
    27774: [8600],  # Vampire Vine Sap: vampire vine
    27797: [8582],  # Lorikeet Down: rainbow lorikeet
    27798: [8533],  # Island Wolf Fang: island wolf
    27799: [8621],  # Cubus Flesh: cubus
    27800: [8628],  # Hydrozoan Umbrella: hydrozoan
    27850: [8525],  # Rail Tenderloin: island rail
    27851: [8582],  # Lorikeet Egg: rainbow lorikeet
    27852: [8552, 8553],  # Ovim Meat: ovim billy, ovim nanny
}
CRYSTALS = "59"      # ItemUICategory
OPEN_WORLD = "1"     # TerritoryIntendedUse
RADIUS = 2.0         # map units (100 yalms): one pull-and-loop area
SAME_SPAWN = 0.5     # sightings closer than this are taken as the same spawn
SPOTS_PER_ITEM = 6


def sheet(folder, name):
    with open(os.path.join(folder, name + ".csv"), encoding="utf-8-sig", newline="") as f:
        return {r["#"]: r for r in csv.DictReader(f)}


def main(teamcraft, sheets, out):
    load = lambda n: json.load(open(os.path.join(teamcraft, n), encoding="utf-8"))
    drops, monsters = load("drop-sources.json"), load("monsters.json")
    items, maps, zones = sheet(sheets, "Item"), sheet(sheets, "Map"), sheet(sheets, "TerritoryType")
    ingredients = {v for r in sheet(sheets, "Recipe").values() for k, v in r.items() if k.startswith("Ingredient[")}

    sources = {int(k): list(v) for k, v in drops.items()}
    for item, mobs in EXTRA.items():
        sources.setdefault(item, []).extend(m for m in mobs if m not in sources.get(item, []))

    def open_world(p):
        zone = zones.get(maps.get(str(p["map"]), {}).get("TerritoryType"))
        return zone is not None and zone["TerritoryIntendedUse"] == OPEN_WORLD

    # Normal health per level, to leave out hunt marks and other monsters meant for a group.
    by_level = collections.defaultdict(list)
    for m in monsters.values():
        for p in m["positions"]:
            if not p.get("fate") and p.get("level") and p.get("hp") and open_world(p):
                by_level[p["level"]].append(p["hp"])
    normal = {lv: statistics.median(v) for lv, v in by_level.items()}

    rows = []
    for item, mobs in sorted(sources.items()):
        info = items.get(str(item))
        if info is None or str(item) not in ingredients or info["ItemUICategory"] == CRYSTALS:
            continue

        spawns = collections.defaultdict(list)  # (map, level) -> [(x, y, mob)]
        for mob in sorted(mobs):
            for p in monsters.get(str(mob), {}).get("positions", []):
                level, hp = p.get("level") or 0, p.get("hp") or 0
                # A level with no normal sample has no health limit, so keep its monsters.
                normal_hp = normal.get(level)
                if p.get("fate") or not level or not open_world(p) or (normal_hp is not None and hp > 4 * normal_hp):
                    continue
                known = spawns[(p["map"], level)]
                if all(math.hypot(p["x"] - x, p["y"] - y) >= SAME_SPAWN for x, y, _ in known):
                    known.append((p["x"], p["y"], mob))

        # Greedy clusters: the busiest circle first, then the busiest of what's left.
        found = []
        for map_id in {m for m, _ in spawns}:
            left = [(x, y, mob, lv) for (m, lv), ps in spawns.items() if m == map_id for x, y, mob in ps]
            while left:
                near = lambda c: [p for p in left if math.hypot(p[0] - c[0], p[1] - c[1]) <= RADIUS]
                group = max((near(c) for c in left), key=len)
                cx, cy = statistics.mean(p[0] for p in group), statistics.mean(p[1] for p in group)
                # The flag goes on a real spawn, not on an average that may be inside a cliff.
                x, y = min(((p[0], p[1]) for p in group), key=lambda p: math.hypot(p[0] - cx, p[1] - cy))
                levels = [p[3] for p in group]
                distinct = []
                for p in group:
                    if all(math.hypot(p[0] - q[0], p[1] - q[1]) >= SAME_SPAWN for q in distinct):
                        distinct.append(p)
                found.append((len(distinct), map_id, min(levels), max(levels), x, y, sorted({p[2] for p in group})))
                left = [p for p in left if p not in group]

        # Keep the best few, and always the lowest-level one so lower-level players have somewhere to go.
        found.sort(key=lambda s: (-s[0], s[3], s[1], s[4]))
        keep = found[:SPOTS_PER_ITEM]
        if found:
            easiest = min(found, key=lambda s: (s[3], -s[0]))
            if easiest not in keep:
                keep.append(easiest)
        rows += [(item, m, lo, hi, n, f"{x:.1f}", f"{y:.1f}", " ".join(map(str, mobs_))) for n, m, lo, hi, x, y, mobs_ in keep]

    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("item,map,minLevel,maxLevel,spawns,x,y,monsters\n")
        f.writelines(",".join(map(str, r)) + "\n" for r in rows)
    print(f"{len(rows)} spots for {len({r[0] for r in rows})} items")


if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    main(sys.argv[1], sys.argv[2], os.path.join(here, "..", "HandMeDowns", "Data", "FarmSpots.csv"))
