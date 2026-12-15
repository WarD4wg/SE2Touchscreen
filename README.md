# SE2Touchscreen

Space Engineers 2 prototype plugin: every LCD becomes a touchscreen you use by hand. Aim at a screen and click: run your ship from a terminal on the wall, build dashboards of live widgets, run a machine from its own screen.

How it works inside, in plain words: [docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md).

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world, open any LCD block's terminal settings and set its **Content** to one of the new
   **Themed** entries (see below). Then walk up to it, aim and left click (or press F).

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2Touchscreen.dll" -loadScripts`
(`-loadScripts` is only needed for the Expanse RP mod's own scripts.)

## What it does

Adds these entries to an LCD's **Content** list:

- **Themed: Terminal** - the F menu on a screen, as a small OS: HOME (the screen's own block), the grid's
  block list with search (type with your real keyboard), each block's page (the game's own settings),
  production, inventory, plus apps: DASHBOARD, SCREENS, SYSTEM. One style per grid.
- **Themed: Info** - a dashboard of widgets you add and arrange yourself (ADD APP). About 35 widgets:
  cargo fill, item count and finder, machines and queues, power, batteries, tanks, gas, reserves, shortages,
  alerts, damage report, thrust ratios ("can I lift off here?"), flight status, docked ships, clock,
  notice board, and control buttons (power switch, doors, connectors, battery and tank modes, lights).
  Each widget reads this grid, its sub grids, docked ships or everything.
- **Themed: Production** - the nearest production machine: its job, inputs, progress, queue and power.
  A machine's own screens get THIS MACHINE widgets (active recipe, requirements, source priority,
  queue / assign mode, product picker). Smelter recipes are merged: one "Iron Ingot", not one per ore.
- **Cockpits** - the main display runs the OS; the small screens show widgets you set up from it.
- **Themed: Time Clock** - clock in, clock out, get paid (RP prototype).
- **Vending machine** (Expanse RP mod) - buy items with credits from an Eros-style grid.

Text scales to the screen's size, the wheel scrolls, Ctrl + wheel adjusts the value under the crosshair,
right click opens a widget's menu. Screens save their setup in the LCD's own text, so it saves with the
world and with blueprints.

## Keys

| Key | What it does | Id (for keys.json) |
| --- | --- | --- |
| Left mouse | Press what you aim at on a themed screen | `click` |
| F | Press too (the game's use key) | `press` |
| Ctrl (+ wheel) | Adjust the value under the crosshair | `adjust` |
| Mouse wheel | Scroll the screen you aim at | - |
| Right click | A widget's or value's menu | `alt-click` |
| Ctrl + right click | On a product: remove it from the queue | `alt-click` + `times-10` |
| Ctrl (on a product press) | Queue 10 at once (Ctrl + Shift: 1000) | `times-10` |
| Shift (on a product press) | Queue 100 at once | `times-100` |

To rebind, create `keys.json` next to `SE2Touchscreen.dll`, e.g. `{"click": "Mouse::Left"}`.

## Known limits

- Prototype: single player only unless stated otherwise.
- Built for the Space Engineers 2 version named in the release zip (Steam). A game update can break it; the
  plugin then switches off only the features whose game code changed, and logs which.
- Work in progress: the art-led skins (Belter, Eros) and vending need the Expanse RP mod's pictures.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\Touchscreen\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded" if nothing happens)

## Third-party

Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence - see
`0Harmony-LICENSE.txt`.

## Build from source

`run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game.
`package.ps1` makes the shareable zip in `dist\`.

## References and multiplayer status (checked 2026-12-06)

- Prototypes (official plugin route): https://2.spaceengineersgame.com/prototypes/
- Modding guides (Blender tools, example mods, PDFs): https://2.spaceengineersgame.com/modding-guides/
- VRAGE3 Modding Overview (Steam guide): https://steamcommunity.com/sharedfiles/filedetails/?id=3484180972 -
  Keen's "start here" for the Mod SDK editor (prefabs, definitions, partial copy / override, templates, Blender
  material set-up; updated July 2025). Nothing on multiplayer, plugins or scripting.
- Roadmap: https://2.spaceengineersgame.com/roadmap-2/#current

Multiplayer: Keen calls official co-op multiplayer their "next big milestone", so it has not shipped yet. Prototypes
may add or change multiplayer themselves, and everyone playing together needs the same prototypes. There is no
official networking / sync API for plugins yet (an official ModAPI is in progress).

What this plugin does today: single player / local host only. Screen data goes from the server scene to the
renderer through in-memory statics (BlockPanel), and clicks come back through an in-memory queue. Ready for MP:
time-sliced, view-prioritised server reads (proof 28c), per-client drawing and culling, OS state saved in the
LCD surface text (synced and saved by the game). Still to build once MP exists: read priority from every
player's position, sending PanelState to remote clients, and remote click requests (plus permission checks
per requesting player).
