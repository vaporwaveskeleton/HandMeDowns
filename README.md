<img src="images/icon.png" width="128" alt="Hand Me Downs icon">

# Hand Me Downs

*Level every crafter and gatherer together: what to do next, and where.*

A Dalamud plugin that helps you level **Disciples of the Hand (crafters)** and **Disciples of the Land (gatherers)** in FFXIV.

## Install

Hand Me Downs isn't in the official Dalamud plugin list. Install it from this repository instead:

1. Start the game with [XIVLauncher](https://goatcorp.github.io/) and Dalamud enabled.
2. Type `/xlsettings` in chat and open the **Experimental** tab.
3. Under **Custom Plugin Repositories**, paste this address into the empty box:

   ```
   https://raw.githubusercontent.com/vaporwaveskeleton/HandMeDowns/main/repo.json
   ```

4. Press **+**, make sure the row is ticked, then press the **save** button.
5. Type `/xlplugins`, search for **Hand Me Downs** and press **Install**.
6. Type `/handme` to open it.

Updates then appear in `/xlplugins` like any other plugin. To remove it, uninstall it there and delete the address from the same settings page.

> Square Enix's terms of service don't allow third-party tools of any kind, so using Dalamud or any plugin is at your own risk. See [What it won't do](#what-it-wont-do) for where this plugin draws the line.

## How it levels you

1. **Lowest first.** The roadmap finds your lowest crafters and gatherers and brings them up together, one bracket of five levels at a time.
2. **Class quests are the breakpoints.** Up to level 45 there is one every five levels, and each pays about a whole level of EXP. The hand-in items go on your lists before you need them, and the EXP is taken off the grind.
3. **Jobs feed each other.** Gatherers collect what the crafters use, crafters make each other's ingots, lumber and cloth, and all of that EXP counts. A gatherer you left out of the roadmap still helps if it's high enough.
4. **You make your own gear.** Each bracket includes the upgrades your crafters can make. Those crafts count as EXP too. Gear you can't make yet is bought from a vendor.
5. **No busywork.** Once a gatherer has enough EXP, cheap materials are bought instead. Spare items are turned into gil the quick way.

## Features

| Tab | What it does |
| --- | --- |
| **Roadmap** | Starts with **What to do next**: the next few actions, each with where to go, a teleport button, a map flag, and a button that opens the crafting or gathering log at the right item. Below that is the full stage: class quests, gear upgrades, then buy, gather, craft intermediates and craft at level. It re-plans as you level, craft, gather and finish quests. |
| **Guide** | Every job with its level and EXP bar. For the selected job: class quests and their hand-ins, levequests in your bracket, and leveling tips. |
| **Leveling Planner** | Plan a single job over any level range. Swap any recipe or change any quantity, then send the plan to the shopping list. |
| **Shopping List** | Expands everything into raw materials, grouped by vendor, gathering, crystals and market board, with live inventory counts and the crafting order. |
| **Gathering** | A route for your shopping list with as few zones as possible, plus the best nodes at your level and spawn times for timed nodes. |
| **Surplus** | Finds items no stage of your roadmap needs and says what to do with them: hand in for a levequest, list on the market board, or sell to a vendor. A listing is only suggested if it earns clearly more than a vendor (you set how much). |
| **Unlocks** | For players new to these jobs: Grand Company missions, levequests, materia melding, collectables, the Diadem, allied society (beast tribe) quests and custom deliveries. Each says what it's for, how to use it, and the exact quest you can do right now to work toward it. |
| **Settings** | Default crafts and gathers per level, planner and surplus options, and the EXP data it has learned. |

`/handme next` opens a small window with only the next steps, to keep on screen while you play.

### Learned EXP estimates
The game data doesn't say how much EXP a craft gives. Hand Me Downs watches your DoH/DoL EXP while you are crafting or gathering and records each gain as a fraction of a level. Plans then show real counts like "≈ 7 crafts" instead of a guess. Quest, leve and delivery rewards happen outside crafting and gathering, so they are ignored. Until it has data, counts use the defaults from Settings and are marked `*`.

### What it won't do
Hand Me Downs doesn't move your character, gather, craft, buy, sell or hand in quests for you. It plans, tracks and points. Every step is set up to be quick to do yourself: one-click teleports, map flags, craft orders and tick-boxes.

### What it sends online
Nothing, unless you press **Check market prices** on the Surplus tab. That asks [Universalis](https://universalis.app) for prices, sending only item ids and your home world's id.

### Commands
- `/handme` (or `/hmd`) toggles the window
- `/handme roadmap`, `/handme plan`, `/handme list`, `/handme gather`, `/handme guide`, `/handme surplus`, `/handme unlocks`, `/handme settings` open a tab
- `/handme next` toggles the small next-step window

Right-click any item name to copy it for a market board search, open it on Universalis or Garland Tools, add it to the list, or flag a gathering spot.

## Building
Requires the .NET 10 SDK and Dalamud (API 15).

```bash
dotnet build -c Release
```

The Dalamud SDK finds Dalamud's assemblies in your XIVLauncher dev folder. To use another folder, pass `-p:DalamudLibPath=/path/to/Hooks/dev/`. The output, including `latest.zip`, ends up under `HandMeDowns/bin/x64/Release/`.

### Installing as a dev plugin
1. In game, open `/xlsettings` → *Experimental* → *Dev Plugin Locations*, and add the full path to `HandMeDowns/bin/x64/Release/HandMeDowns.dll`.
2. Open `/xlplugins` → *Dev Tools* → *Installed Dev Plugins*, and enable **Hand Me Downs**.

### Releasing
Raise the version in both `HandMeDowns/HandMeDowns.csproj` and `repo.json`, then merge to `main`. The release workflow builds the plugin and publishes `latest.zip` as a GitHub release, which is what the custom repository address points at.

## Known limits / ideas
- The planner picks recipes with rules, not market prices. Swap recipes freely.
- Class quest hand-in amounts come from the [Final Fantasy XIV Online Wiki](https://ffxiv.consolegameswiki.com), because the game data names the items but not how many. HQ requirements aren't in either, so the plugin suggests HQ from level 25 to be safe.
- Class quests stop at level 70. After that the roadmap runs on five-level brackets.
- Fisher is sent to the right fishing holes, but bait, weather and time of day aren't covered yet.
- Some vendors have no position in the game data. Those items are listed without a map flag.
- Gathering locations come from the game's exported node points. Some nodes are in special areas such as the Diadem.
- Ideas: a context menu on in-game item tooltips, and export to Teamcraft.
