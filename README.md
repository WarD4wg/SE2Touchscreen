# SE2Touchscreen

**Turn the LCD screens in Space Engineers 2 into touchscreens.** Walk up to a screen, aim and click: run your ship
from a terminal on the wall, build dashboards of live widgets, or run a machine from its own screen.

[![Watch the 5 minute tour on YouTube](docs/images/video-tour.jpg)](https://youtu.be/xEK3gqYoDdo)

**[Watch the 5 minute tour on YouTube](https://youtu.be/xEK3gqYoDdo)**

![A wall of touchscreens: power, cargo, tanks, doors and more](docs/images/hero.jpg)

> Prototype plugin for the Steam version of Space Engineers 2. Single player.

**Help, bugs and ideas:** [Discord](https://discord.gg/6DXJWHvVxT). In game: **+ ADD APP > HELP**.
More from the same author: the [Expanse RP mods](https://ward4wg.github.io/se2-expanse-mods/).

## What you get

**Dashboards.** Pick from about 35 live widgets and lay them out yourself: cargo, power, batteries, tanks, machines
and their queues, alerts, damage, "can I lift off here?", docked ships, a clock, a notice board, and buttons for
doors, lights, connectors and more.

![ADD APP: pick a category, then a widget](docs/images/add-app.jpg)

Right click a widget for its menu: size, look, colours, column and settings.

![Right-click menu on a widget, picking a colour](docs/images/widget-menu.gif)

**The F menu on a screen.** Your grid's block list with search (type with your real keyboard), each block's
settings page, production and inventory, all on the screen in front of you.

![The F menu on a cockpit screen: block search typed with the keyboard](docs/images/f-menu.jpg)

**Machine screens.** A machine's own screen shows what it is making, what it still needs, and lets you pick the
product and choose between QUEUE (make a set amount) and ASSIGN (keep making it).

![A refinery's own screens: recipe, mode and product picker on top, chosen widgets below](docs/images/machine.jpg)

![The product picker: click to queue, Ctrl x10, Shift x100](docs/images/picker.jpg)

**Cockpits.** The main cockpit display runs the full screen OS. The small screens show widgets you choose from it.

![A cockpit: flight status and take-off monitor on the main display, alerts and docked ships on the small screens](docs/images/cockpit.jpg)

![Looking around a cockpit's screens](docs/images/cockpit.gif)

**Multi-screen blocks.** Cockpits and machines with several screens are set up from their main screen: pick SCREEN
1 to 8 and add that screen's widgets. Each screen shows its number while you set it up, and MAKE MAIN moves the
full OS to another screen.

![Setting up a cockpit's screens from the main display](docs/images/multi-screen.jpg)

<!-- VIDEO: drag an MP4 (under 10 MB) into this README on github.com, or use docs/images/aim-and-click.gif:
     walk up to a screen, aim, click a button, scroll a list, open the F menu -->

## Install

**With the plugin loader (easiest).** Install the Space Engineers 2 plugin loader from [se2pl.dev](https://se2pl.dev),
tick **SE2Touchscreen** in its plugin list, and start the game.

**By hand.**
1. Download the release zip and unzip it anywhere.
2. Double-click `launch.cmd`. It finds Space Engineers 2 through Steam and starts it with the plugin.
3. Or start it from Steam yourself: add `-plugins:"C:\full\path\to\SE2Touchscreen.dll"` to the game's Launch Options.

A plugin runs inside the game with the same access to your PC as any program you start. Only run plugins from
people you trust, and back up any save you care about first.

## Use it

1. Load a world and open any LCD block's terminal settings.
2. Set its **Content** to **Themed: Info**.

   ![Content Mode set to Themed: Info in the control panel](docs/images/setup.jpg)

3. Walk up to the screen, aim and **left click** (or press **F**).

Only screens you switch this way change. Every other screen is left alone.

On a themed screen:
- **Left click** or **F** presses what you aim at.
- **Mouse wheel** scrolls.
- **Right click** opens a widget's menu.
- **Ctrl + wheel** changes the value under the crosshair.
- **+ ADD APP** adds a widget.

Screens save their setup in the LCD's own text, so it saves with the world and with blueprints.

## With the Expanse RP mod

Some features only do something with the Expanse RP mod loaded. In a vanilla game they stay out of the way.

- **Merged recipes.** A machine with several recipes for the same product (one ingot from different ores) shows it
  once, and the SOURCE PRIORITY widget picks which ore to use first. Vanilla recipes have one source per product,
  so there is nothing to merge.
- **Vending machine.** Buy items with credits from an Eros-style grid.
- **Belter and Eros skins.** These need the mod's pictures.

The mod's own scripts also need `-loadScripts` in the game's Launch Options.

---

## Details

### All the keys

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

To rebind, create `keys.json` in the settings folder (`%APPDATA%\SpaceEngineers2\Touchscreen\`), for example
`{"click": "Mouse::Left"}`.

### Settings (touchscreen.json)

`touchscreen.json` is created in the settings folder, `%APPDATA%\SpaceEngineers2\Touchscreen\`, the first time the
game starts with the plugin. The log's first lines name the folder. Changes apply while the game runs.

- `OsOnEveryScreen` (default `false`): `true` turns EVERY LCD in every world you load into a touchscreen, vanilla
  and other mods' screens included, and new ones as they are built. A screen's old text is kept in its save under
  `[legacy]`, but is not put back if you switch that screen back to text, and the change stays in the save if you
  remove the plugin. Leave it off unless you want that for your own world.
- `ShowIcons`, `LcdGamma`, `MaxDistance`: item icons on widgets, screen colour correction, how far away you can aim.
- `LogCosts` (default `false`): writes a once-a-minute timing line to the log, for finding lag.

### What it saves and writes

- Each screen's setup, in that LCD's own text (saved with the world and blueprints).
- ASSIGN mode on a machine is kept in the game's own production queue as one very long job (10 000 crafts) that
  the plugin keeps topped up. If you remove the plugin, a machine left in ASSIGN mode keeps making that product
  until you clear its queue.
- Files, all in `%APPDATA%\SpaceEngineers2\Touchscreen\`: `touchscreen.json`, `keys.json` / `keys.log`,
  `screens.user.json` (if you add one), `machine-defaults.json`, `vending-secret.txt` and the logs (the 10 newest
  are kept). Nothing is written next to the DLL. `find-game.ps1` remembers the Steam folder in
  `%LOCALAPPDATA%\prototype-engineers\steam-path.txt`.
- Web links: the cards under **+ ADD APP > HELP** (Discord, this README, the Expanse RP website) and SYSTEM > HELP
  open a fixed link in your default browser, only after you press twice to confirm. The plugin opens nothing else
  and has no network code of its own.

### Known limits

- Single player only. On a listen host only the host's own presses work. Space Engineers 2 has no multiplayer
  support for plugins yet.
- Built for the Space Engineers 2 version named in the release. A game update can break it. If it does, the plugin
  switches off only the features whose game code changed, and says which in its log.

### If nothing happens

- Plugin log: `%APPDATA%\SpaceEngineers2\Touchscreen\`
- Game log: `%APPDATA%\SpaceEngineers2\Temp\Logs\` (search for "Plugin NOT loaded")
- If `launch.cmd` can't find Steam, run `.\find-game.ps1 -SteamDir "<folder containing steam.exe>"` once in PowerShell.

### How it works

[docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md) explains in plain words what the plugin does inside the game, every
game hook and why. [CONTEXT.md](CONTEXT.md) is the glossary of the names used in the code.

### Build from source

`run-game.ps1` builds, deploys a copy to `bin\Deploy` and launches the game. `package.ps1` makes the shareable zip
in `dist\`.

### Licence and third-party

See [LICENSE.txt](LICENSE.txt). Uses [Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`), MIT licence;
see `0Harmony-LICENSE.txt`. `SE2Core/` has its own MIT notice in `SE2Core/LICENSE-SE2Core.txt`.
