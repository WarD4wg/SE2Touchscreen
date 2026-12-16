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
3. Load a world, open any LCD block's terminal settings and set its **Content** to **Themed: Info**.
   Then walk up to it, aim and left click (or press F). Only screens you switch this way change; the
   plugin leaves every other screen alone (see "OS on every screen" below to change that).

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2Touchscreen.dll" -loadScripts`
(`-loadScripts` is only needed for the Expanse RP mod's own scripts.)

## What it does

Adds one entry to an LCD's **Content** list, **Themed: Info**, a small OS on the screen:

- **Dashboard** - the screen's home: widgets you add and arrange yourself (ADD APP). About 35 widgets:
  cargo fill, item count and finder, machines and queues, power, batteries, tanks, gas, reserves, shortages,
  alerts, damage report, thrust ratios ("can I lift off here?"), flight status, docked ships, clock,
  notice board, and control buttons (power switch, doors, connectors, battery and tank modes, lights).
  Each widget reads this grid, its sub grids, docked ships or everything.
- **The F menu** - the grid's block list with search (type with your real keyboard), each block's page (the
  game's own settings), production, inventory, plus apps: DASHBOARD, SCREENS, SYSTEM. One style per grid.
- **Machines** - a machine's own screens get THIS MACHINE widgets (active recipe, requirements, source priority,
  queue / assign mode, product picker). Smelter recipes are merged: one "Iron Ingot", not one per ore.
- **Cockpits** - the main display runs the OS; the small screens show widgets you set up from it.

- **Dock button** - one button per connector: NO TARGET (nothing in range), READY (press to dock: it runs the
  connector's own Start Aligning, and the connector locks itself when aligned), ALIGNING (press to stop),
  DOCKED (press to undock).
- **Columns** - each widget sits on the LEFT or RIGHT half of the dashboard (right click > COLUMN), so widgets
  that grow or shrink (a dock button changing state) don't push the others across.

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

To rebind, create `keys.json` in the settings folder (`%APPDATA%\SpaceEngineers2\Touchscreen\`), e.g.
`{"click": "Mouse::Left"}`.

## Settings (touchscreen.json)

`touchscreen.json` is made in the settings folder, `%APPDATA%\SpaceEngineers2\Touchscreen\` (the game's own user
data folder + `Touchscreen`; the log's first lines name it), on the first start. Changes apply while the game runs.

- `OsOnEveryScreen` (default `false`): `true` turns EVERY LCD in every world you load into a touchscreen,
  vanilla and other mods' screens included, and new ones as they are built. A screen's old text is kept in its
  save under `[legacy]`, but is not put back if you switch that screen back to text, and the change stays in
  the save if you remove the plugin. Leave it off unless you want that for your own world or server.
- `ShowIcons`, `LcdGamma`, `MaxDistance`: item icons on widgets, screen colour correction, how far you can aim.
- `LogCosts` (default `false`): writes a once-a-minute timing line to the log, for finding lag.

## What it saves and writes

- Each screen's setup, in that LCD's own text (saved with the world and blueprints).
- ASSIGN mode on a machine is kept in the game's own production queue as one very long job (10 000 crafts) that
  the plugin keeps topped up. If you remove the plugin, a machine left in ASSIGN mode keeps making that product
  until you clear its queue.
- Files, all in the settings folder `%APPDATA%\SpaceEngineers2\Touchscreen\`: `touchscreen.json`, `keys.json` /
  `keys.log`, `screens.user.json` (if you add one), `machine-defaults.json`, `vending-secret.txt` and the logs.
  Nothing is written next to the DLL. `find-game.ps1` remembers the Steam folder in
  `%LOCALAPPDATA%\prototype-engineers\steam-path.txt`. The plugin keeps its 10 newest log files.

## Known limits

- Prototype: single player only. On a listen host only the host's own presses work.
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
LCD surface text (synced and saved by the game), and the game's own permission check for the player who
pressed. Still to build once MP exists: read priority from every player's position, sending PanelState to
remote clients, and remote click requests (with a distance check and cleaned-up request text).
