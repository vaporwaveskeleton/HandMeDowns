<img src="images/icon.png" width="160" alt="Hand Me Downs icon: a leaf being mended with a needle and golden thread">

# Hand Me Downs

**Eleven jobs. One plan. Always know your next step.**

You know how leveling crafters goes. A dozen browser tabs. A spreadsheet you stopped trusting at level 30. A retainer stuffed with things you were sure you'd need. And then you log in, look at eleven jobs, and go and do something else.

Hand Me Downs gives you one answer instead: **do this next, right here.** It looks at your levels, your bags and your quests, plans the whole climb so your crafters and gatherers level each other, and puts the next step on your screen with a teleport button beside it.

Log in. Check your next step. Press teleport. Get to work.

## Why you'll want it

- **You never wonder what to do.** Your next step sits in the server info bar at the top of your screen, even with every window closed. Finish it and the next one is already there.
- **Your jobs carry each other.** Your miner digs the ore, your blacksmith turns it into ingots, your carpenter uses them, and every step is EXP for somebody. That's the hand-me-down.
- **Class quests do the heavy lifting.** Up to level 45 there's one every five levels, each worth about a full level. The hand-ins are on your lists before you need them, so you arrive ready.
- **You stop leaving EXP on the table.** Forgotten manual in your bags? No food? Leves about to cap? Supply missions about to reset? You get a nudge while it still matters.
- **You wear what you make.** Gear upgrades your crafters can make are built into the plan, and crafting them counts toward your levels.
- **Your leftovers become gil.** Hand it in, list it or sell it to a vendor: you get a straight answer for each spare item, and only get sent to the market board when it's worth the trip.
- **No experience needed.** Never touched a levequest, a collectable or an allied society? It explains what each one is for and points you to the exact quest that moves you toward it.

Starting from zero, or stuck with a level 90 weaver and ten jobs in their teens? Either way, the plan starts from where you are.

**[Install it in six short steps](#install)**, type `/handme`, and go and make something.

## What's inside

### Roadmap: your whole climb, five levels at a time
**What to do next** sits at the top: your next few actions, each with a teleport button to an aetheryte you've attuned to, a map flag and a shortcut that opens the crafting or gathering log at the right item. Timed nodes say when they're up and how long is left. Below it is the full stage, from class quests and gear to what to buy, gather and craft. Level up, finish a quest or fill your bags and the plan updates itself.

### Your next step, always in view
The server info bar at the top of your screen shows your next step, so you can close every window and still know what to do. Click it, or type `/handme next`, for a small window with your next steps and how far along the stage you are. Leave it open and it's there again next time you play.

### Reminders for EXP you'd otherwise miss
An unread EXP manual in your bags, no food buff, leve allowances about to go to waste, Grand Company supply missions close to their reset: a short line under your next steps tells you. Don't want them, or the info bar entry? Switch them off in Settings.

### Gathering: fewer zones, less running around
Turns your shopping list into a route through as few zones as possible, with the best nodes for your level and spawn times for timed ones. When crafters need materials, gathering that also levels your gatherers comes first. When it doesn't help any more, cheap materials are bought instead.

### Monster farming: put your combat jobs to work
Need Aldgoat Skins? When an ingredient drops from monsters, Hand Me Downs picks the best place to farm it: which monsters, which of your jobs to bring, how to pull them, and a backup spot in case someone got there first. Teleport and map flag included. If several things on your list drop in the same place, you make one trip. Click any ingredient shown in blue to put it on your farming checklist, a small window that stays up while you fight, ticks items off as you loot them and pops up a message when you have enough. Not in the mood? Choose **Always buy** in Settings.

### Shopping List: everything you need, nothing you don't
Breaks every craft down to raw materials, sorted by vendor, gathering, monster drops, crystals and market board, with live inventory counts and the order to craft in. One click opens any craft in your crafting log.

### Surplus: clean bags, fuller wallet
Finds what your roadmap will never use and tells you the best way to be rid of it, with what it's worth right now and what's still coming. You choose how much extra a market board listing has to earn to be worth your time.

### Unlocks: the parts nobody explains
Grand Company missions, levequests, materia melding, collectables, the Diadem, allied society (beast tribe) quests and custom deliveries: what each is for, how to use it, and what to do right now to get it.

### Guide: every job at a glance
Levels and EXP bars for all your jobs, plus class quests, hand-ins, levequests and tips for the one you're working on.

### Leveling Planner: do it your way
Focus on one job over any range of levels. Swap any recipe, change any quantity, and send it to your shopping list.

### Estimates that learn from you
Hand Me Downs watches the EXP you earn while crafting and gathering, so its estimates turn into counts based on your own play, like "≈ 7 crafts". Estimates marked `*` are still using the defaults.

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

> Square Enix's terms of service don't allow third-party tools of any kind, so using Dalamud or any plugin is at your own risk.

## Commands
- `/handme` (or `/hmd`) toggles the window
- `/handme roadmap`, `/handme plan`, `/handme list`, `/handme gather`, `/handme guide`, `/handme surplus`, `/handme unlocks`, `/handme settings` open a tab
- `/handme next` toggles the small next-step window
- `/handme farm` toggles the farming checklist

Right-click any item name to copy it for a market board search, open it on Universalis or Garland Tools, add it to the list, or flag a gathering spot.

## Good to know

- **Made with AI.** The code and the icon of this plugin were made with generative AI.
- **Your data stays with you.** Nothing goes online unless you press **Check market prices**. That asks [Universalis](https://universalis.app) for prices, sending only item ids and your home world's id.
- Class quests stop at level 70. From there the roadmap carries on in five-level brackets.
- Fishers are sent to the right fishing holes, but bait, weather and time of day aren't covered yet.
- The game doesn't publish drops, so farming spots come from [FFXIV Teamcraft](https://github.com/ffxiv-teamcraft/ffxiv-teamcraft) and the wiki below. Drop rates aren't known, so it can't say how many monsters you'll need. A few drops aren't covered yet.
- A few vendors have no position in the game data, so their items are listed without a map flag.
- Class quest hand-in amounts come from the [Final Fantasy XIV Online Wiki](https://ffxiv.consolegameswiki.com). The plugin suggests HQ from level 25 to be safe.
