# Hand Me Downs

*Hands you the shopping list. You hand in the levels.*

A Dalamud plugin that helps you level **Disciples of the Hand (crafters)** and **Disciples of the Land (gatherers)** in FFXIV.

## Features

| Tab | What it does |
| --- | --- |
| **Roadmap** | Levels **all your crafters and gatherers together**, lowest first. Set a goal level and pick which jobs to include. The roadmap splits the climb into stages, each ending on a multiple of 5. In each stage, every job below that level is brought up to it, in four steps: **buy** → **gather** → **craft intermediates** → **craft at level**. Recipes are chosen to use materials your gatherers collect and intermediates your other crafters make. Those intermediate crafts count toward the EXP of the crafter who makes them, so CRP planks for BSM's hatchets level CRP too. Gatherers get a top-up estimate if their materials won't level them on their own, plus next-stage materials to get ahead on. |
| **Guide** | Every DoH/DoL job with its level, EXP bar and an estimate of crafts/gathers to the next level. For the selected job, it lists the levequests in your level bracket, with a map flag for the levemete and one click to add the turn-in items to your shopping list. It also shows leveling tips for your level. |
| **Leveling Planner** | Choose a job and a level range. For **crafters** it picks a recipe for every level, preferring materials from vendors or gathering, recipes that share materials, and results that feed later recipes. You can swap any recipe or change any quantity, then **Send plan to shopping list**. For **gatherers** it shows the best regular node level for each level, the items there and the zones, with map flags. |
| **Shopping List** | Expands everything into raw materials. Intermediates such as ingots, lumber and cloth can be crafted yourself for EXP, but only if your crafter is high enough, and it uses what's already in your bags. Materials are grouped into **Vendor** (with total gil), **Gather** (with job, level and a map flag), **Crystals** and **Market/other** (with a Universalis link). It also shows the crafting order, live inventory counts, tick-boxes and a "copy as text" button. |
| **Gathering** | A **step-by-step gathering route** for your shopping list, with as few zones as possible, lowest level first. Each stop has its nearest aetheryte with a one-click teleport. Each material has a map flag, your gatherer's level for the node, and the spawn window for timed nodes (Eorzea time with a real-time countdown). The tab also shows the best nodes at your level and a level browser. |
| **Settings** | Default crafts and gathers per level, planner options, and the EXP data it has learned. |

### Learned EXP estimates
The game data doesn't say how much EXP a craft gives. Hand Me Downs watches your DoH/DoL EXP while you are crafting or gathering and records each gain as a fraction of a level. Plans then show real counts like "≈ 7 crafts" instead of a guess. Quest, leve and delivery rewards happen outside crafting and gathering, so they are ignored. Until it has data, counts use the defaults from Settings and are marked `*`.

### What it won't do
Hand Me Downs doesn't move your character, gather or craft for you. Automating gameplay breaks FFXIV's terms of service. Every step is set up to be quick to do yourself instead: one-click teleports, map flags, craft orders and tick-boxes.

### Commands
- `/handme` (or `/hmd`) toggles the window
- `/handme roadmap`, `/handme plan`, `/handme list`, `/handme gather`, `/handme guide`, `/handme settings`

Right-click any item name to copy it for a market board search, open it on Universalis or Garland Tools, add it to the list, or flag a gathering spot.

## Building
Requires the .NET 10 SDK and Dalamud (API 15).

```bash
dotnet build -c Release
```

The Dalamud SDK finds Dalamud's assemblies in your XIVLauncher dev folder. To use another folder, pass `-p:DalamudLibPath=/path/to/Hooks/dev/`. The output, including `latest.zip`, ends up in `HandMeDowns/bin/Release/`.

### Installing as a dev plugin
1. In game, open `/xlsettings` → *Experimental* → *Dev Plugin Locations*, and add the full path to `HandMeDowns/bin/Release/HandMeDowns.dll`.
2. Open `/xlplugins` → *Dev Tools* → *Installed Dev Plugins*, and enable **Hand Me Downs**.

## Known limits / ideas
- The planner picks recipes with rules, not market prices. Swap recipes freely.
- Fisher gets guidance and leves but no spot planner, because fishing holes work differently from nodes.
- Gathering locations come from the game's exported node points. Some nodes are in special areas such as the Diadem.
- Ideas: Universalis price lookups to compare vendor and market board, a context menu on in-game item tooltips, and export to Teamcraft.
