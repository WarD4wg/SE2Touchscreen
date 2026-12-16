# SE2Touchscreen: words used in the code

What the names in the code mean, so the code, the docs and the screens use one word for one thing.
How it works inside: [docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md).

## Screens

- **Screen**: one LCD surface. A block can have several (a cockpit, a machine's main and keyboard screens).
  Surface = its index. Screen key = "entity#surface" (`ScreenKey`, AnyScreen `key`).
- **Cal**: a screen's measured glass rectangle, looked up by CalKey = "lcd definition#surface".
- **Themed content**: the one extra entry in an LCD's Content dropdown, **Themed: Info**, saved as content number 7
  (`Skins.Offered`). Saves from older builds used 2-8 for separate modes (block panel styles, Production, Time
  Clock, Info); every themed number is moved to 7 on load (`Skins.IsThemed`, `MakeOsScreen`).
- **OS on every screen** (`Tuning.OsOnEveryScreen`, off by default): a server setting that turns every LCD in the
  world to Themed: Info. The old text is kept under `[legacy]` in the screen's text.
- **Screen text**: everything a screen saves lives in its own LCD text, as sections (`OsText`): `[dash]` the
  dashboard, `[legacy]` the text it showed before, plus the OS's own lines. It saves with the world and blueprints.

## The OS

- **OS / app**: the shell on a themed screen, one style per grid (`OsInfo`). Apps are `OsApp` subclasses
  (DASHBOARD = `DashApp`, SYSTEM = `SysApp`). Home = the app the screen opens on.
- **Page**: what a screen shows now. On the F menu, a tab (`AnyScreen.Tabs`: status, details, cp, app:*). On a
  dashboard, an edit page (`InfoPages`: layout, set:i, new:i, add). A **block page** = the game's own control
  panel models for one block (`TermSection` / `TermOpt`).
- **Skin / style**: a colour palette plus decoration (`Skin`; its colours via `SkinDraw.PaletteOf`). The OS keeps
  one style per grid.
- **Biometrics**: the access check before any press or read (`CanUse`): the game's own block permissions for the
  player who pressed. Refused presses answer "Biometrics not recognised" (`NoAccess`).

## Dashboards and widgets

- **Dashboard**: a screen of widgets. Saved as the `[dash]` section (`InfoLayout`); the client receives `InfoInfo`.
- **Widget**: one box on a dashboard. Saved as `InfoTile`; its read data is `InfoTileData`.
- **Widget kind / sheet**: one line of facts per kind (`WidgetKind` in `WidgetKinds.All`): name, category, size,
  refresh time, sharing, options. Facts a few kinds share are helpers on `WidgetKinds` (`ReadsItems`,
  `UsesQuotas`, `HasProductPopup`, `HasFillBar`). **Category** = an ADD APP group.
- **Column**: the dashboard has 4 quarter columns. Each widget is on the LEFT or RIGHT half (flag `colr` = right,
  none = left; a full-width widget spans both). `InfoLayout.Sided` (`sides=1` in the save) says the layout stores
  sides; a screen saved before that is laid out the old way once, then pinned to sides (`pin:` action).
- **Row**: one line in a widget (a block, grid, group, alert or value). In code `InfoMachine`, whatever it holds.
  A **total row** has an id starting `sum:` (`InfoMachine.IsTotal`): always shown and counted. Rows are marked
  hidden or ticked by row id.
- **LOOK**: how a chart draws (LIST / GAUGE / NUMBER / GRAPH, `InfoTile.Looks`) or a button widget (TILES / LIST /
  COMPACT, `ButtonLooks`). **LAYOUT**: the arrangement of ACTIVE RECIPE (`JobLooks`) and PRODUCT PICKER (`PickLooks`).
- **SHOW field**: a part of a widget that can be turned on or off. One that is on by default is saved as a flag
  only when turned off (`InfoTile.FieldOn`). **SHOW parts** of a value: `InfoTile.Shows`.
- **FIND BY**: what one row is: GRID / GROUP / BLOCK. **INCLUDE**: which joined grids a widget reads: sub grids,
  docked, mag-locked (flags `nosub` / `dock` / `mag`). **SELECT**: only ticked rows count (flag `pick`).
- **System**: the screen's grid plus every grid joined by rotor, hinge, piston, connector or mag plate that the
  screen may read (`SysGrid`, `SystemOf`).
- **Share**: which screens share one read (`WidgetShare`): Grid, Screen or CockpitOwn.
- **Data hub**: a cached block list per grid (`HubGrid`, DataHub.cs). **Widget data store**: one shared read per
  widget (`WidgetData`, keyed by `WidgetKey`), cleared for the ship after a press (`WidgetsChanged`).

## Controls and machines

- **Request**: a press sent to the server with who pressed and which screen (`ScreenRequest`, then
  `InfoRequest` / `TermRequest` ...). **Answer**: the status line back to that player on that screen.
- **Dock button** (control kind `conn`): one button per connector. States: NO TARGET (nothing in range, dead),
  READY (something in range: press = start aligning), ALIGNING (press = stop), DOCKED (press = disconnect). It
  calls the game's own Start Aligning; the connector locks itself when aligned ("Use for parking", on by default).
- **Machine action**: power, queue, assign, remove or clear, all through `MachineAct` (MachineActions.cs).
- **QUEUE / ASSIGN mode**: a product press adds jobs, or makes the machine keep making that one product. Assign is
  stored in the game's own queue as a long entry (`AssignTimes`) kept topped up (ProductionServer.cs).
- **Product picker / pop-up**: the F menu picker (`pick:*`), the mpick widget and its pop-up (`info:pop:*`). All
  three draw the same grid (ProductGrid.cs). A product press is built by `ProductPress`.
- **Recipe merge / source**: one recipe per product; source = the input recipe in use, AUTO or locked (SOURCE
  PRIORITY widget = msrc).
- **Vending server**: the feature name (`Hooks.Server`) for the plugin's whole server side, not only vending: the
  server tick that reads screens, runs requests and the vending machines.

## Conventions

- `try { x = read(); } catch { }` on one line: a game value that may not be readable (a block being torn down);
  the default stays. Anything larger logs once (`OnceSet`, e.g. `LoggedRes.Add(key)`).
- Log lines: one at startup per feature, real errors once each. Cost lines only with `Tuning.LogCosts`.

## Words used inconsistently

Not renamed yet; the suggested single name is after the arrow.

- tile / widget / app: `InfoTile`, `ReadTile`, "Tile added", next to "ADD APP" on screen. -> widget.
- `InfoMachine` for rows that are not machines (alerts, gas, clock); its `Product` holds other text there. -> `WidgetRow`.
- LOOK / LAYOUT / Style: all are `*Looks` in code; the LOOK action is `vis`; `Style` means both a value's look and
  the OS skin. -> LOOK = visual form, LAYOUT = arrangement, skin = palette.
- scope / share / INCLUDE. -> share for the cache, INCLUDE for grids.
- "pick" means both SELECT (a flag) and the product picker. -> flag `sel`.
- THIS BLOCK / THIS MACHINE (category label vs README). -> THIS BLOCK.
- "key" has about 8 meanings (screen key, CalKey, BlockKey, BlockId, NavKey, PosKey, `InfoTile.Key`, `SysGrid.Key`).
  -> ScreenKey / BlockKey / RowId / ValueKey.
- page / tab: `Tabs` holds apps and pages; pages / pageNo also means paging inside a widget.
- `Skins` also holds the content numbers. -> a `ThemedContent` class.
- "Vending server" names the whole server feature. -> "Screen server".

## Risky renames (not done)

These touch saved text or the feature log names, so they need a migration or would confuse old logs:

- Flag `pick` -> `sel`: saved in every dashboard's `[dash]` text; needs reading both.
- Feature "Vending server" -> "Screen server": the name appears in the ON/OFF log lines people send in.
- `InfoTile` -> `Widget`, `InfoMachine` -> `WidgetRow`: code only, but about 400 uses; do it in one commit of its own.
- Content numbers out of `Skins`: the numbers are saved in worlds; only the code home moves.
