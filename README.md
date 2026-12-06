# SE2Touchscreen

Space Engineers 2 prototype plugin. TODO: one line on what the player gets.

## Before you run it

This is a prototype plugin, not part of the game. A plugin is code that runs inside Space
Engineers 2 with the same access to your PC as any program you start, and it is not signed or
checked by anyone. Only run it if you trust the person who gave you this zip, and back up any
save you care about first.

## Try it

1. Unzip anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
   If it can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.
3. Load a world. TODO: what to do in game to see it.

Prefer starting from Steam? Add this to the game's Launch Options instead:
`-plugins:"C:\full\path\to\SE2Touchscreen.dll"`

## What it does

TODO: short bullets, player-facing.

## Keys

TODO: one line per key (default key - what it does - its id).

To rebind, create `keys.json` next to `SE2Touchscreen.dll`, e.g. `{"toggle": "Keyboard::F6"}`.

## Known limits

- Prototype: single player only unless stated otherwise.
- Built against Space Engineers 2 4.0.0.3169 (Steam). A game update can break it.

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
