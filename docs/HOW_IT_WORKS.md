# How SE2Touchscreen works

Plain-language notes on what the plugin does inside the game, which game systems it reuses, every game
hook and why, and where the code is. Written so anyone can check the code against it.

## Ground rules

- **Reuse the game first.** Screens are the game's own LCD surfaces, the block pages are the game's own
  control-panel pages, saving is the LCD's own text field, power and thrust numbers are the game's own totals.
  The plugin adds drawing, aiming and a few small hooks.
- **Only `Game\` touches the game.** Everything else (`AnyScreen.cs`, `BlockPanel.cs`, `Menu.cs`, `OsText.cs`,
  `Skin.cs`) is plain logic on plain data. When a game update breaks something, `Game\` is where to look.
- **Every hook belongs to a named feature.** At start the plugin checks that every game method and field a
  feature needs still exists. A feature whose game code changed is switched off on its own, and the log says
  which (`%APPDATA%\SpaceEngineers2\Touchscreen\`). This is Keen's shared core (`SE2Core\`, MIT, unedited).
- **No game code is copied.** The game was read (decompiled) to learn names and behaviour; that is allowed by
  the EULA. Nothing from it is included here.

## The path of one screen, start to finish

1. **Picking it.** The LCD's Content dropdown gets one extra entry, "Themed: Info" (Content number 7). The game
   stores Content as a number and saves unnamed numbers fine. Older saves used 2-8 for other modes (Production,
   Time Clock, ...); those screens are moved to 7 when the world loads. Only screens a player sets to Themed: Info
   change. The server setting `OsOnEveryScreen` (touchscreen.json, off by default) switches every LCD in the
   world instead, keeping each screen's old text under `[legacy]` in its text (not put back automatically).
2. **Reading (server side).** Every 500 ms the server lists the themed screens on loaded grids. Screens are
   then read a few at a time: ones you can see often, hidden or far ones rarely. Widgets that show the same
   thing on one grid share one read, so a station with 100+ screens stays cheap. Grid data comes from a
   **data hub**: one entry per grid built from the grid's own block list, rebuilt only when its block count
   changes. Grids joined by rotors, hinges and pistons (sub grids) or locked connectors (docked) form a system.
3. **Drawing (client side).** The game renders an LCD's content once and then reuses it. The plugin steps in
   where the game rebuilds a surface and draws its own panel with the game's draw batch, laid out relative to
   the surface size (text size from the smaller side, columns from the width), so it fits any screen shape.
4. **Aiming.** Each LCD surface's glass rectangle comes from `screens.json` (measured from the vanilla block
   models: only positions and sizes, no model data). The crosshair ray is matched to that rectangle to find the
   point you aim at. Seated in a cockpit the game turns the character's ray off, so the plugin aims from the
   camera instead.
5. **Pressing.** Left click or F on a themed screen becomes a request ("this button, on this screen"). The
   server runs it: toggles power, opens a door, changes a mode, sets a block setting through the game's own
   block-page model, so the game's own rules apply.
6. **Saving.** A screen's setup (its widgets, home app, style) lives in the LCD surface's text field, which
   the themed screens don't otherwise use. The game already saves and syncs that field, with worlds and
   blueprints.

## The dashboard and its widgets

How the Themed: Info dashboard is put together.

- **One sheet per widget kind** (`WidgetKinds.cs`). Every kind has one line: its name, its ADD APP group, its
  starting size, how often it is read, whether screens share the read, and which options it has (FIND BY,
  SELECT, LOOK, PER ROW, buttons). The settings page and the right-click menu both read this sheet, so they
  always offer the same things.
- **Settings page vs right-click menu.** The settings page chooses *what* a widget reads (which blocks, which
  grids, docked and mag-locked grids only if you tick them). The right-click menu chooses *how it looks*
  (width, look, colours, what to show) and holds the quick actions. Right-click picks the thing under the
  pointer: a row's own menu on a row, the widget's menu elsewhere.
- **Columns.** The dashboard is 4 quarter columns. Each widget is pinned to the LEFT or RIGHT half (flag
  `colr`; right click > COLUMN), so a widget that changes height only moves the widgets below it on its own
  side. Screens saved before columns existed are laid out the old way once and then pinned to the side they
  were on.
- **Dock button** (`Game/InfoControls.cs`, kind `conn`). Its state comes from the connector's own alignment
  status: NO TARGET, READY (something in range), ALIGNING, DOCKED. A press calls the same game functions as the
  connector's control panel buttons (Start / Stop Aligning, Disconnect); the game locks the connector itself
  once aligned.
- **Rows.** Lists are flat rows. A group or a grid row has a fold arrow to show or hide what is inside it.
  Marks on a row (hidden, ticked, own colour) are stored against the row's id, so they survive renames.
- **Which blocks a widget reads** (`Game/BlockSource.cs`, one place for every widget). First the screen's
  *system*: its own grid and every grid joined to it (sub grids, docked, mag plates), as a tree, only grids
  the screen may read. Then the widget's FIND BY: by GRID, by GROUP (groups can span grids) or by BLOCK.
- **One data store** (`WidgetData` in `Game/InfoServer.cs`). A widget's data is read once and kept for its
  read interval; screens on the same ship showing the same thing share that one read. After any press the
  store is cleared for that ship, so every screen on it shows the change at once instead of on its next read.
- **Presses are requests** (`ScreenRequests.cs`). A press on any screen becomes a request that says who
  pressed and which screen sent it. The server runs them in order, checks the game's own permissions for that
  player, and answers on that screen only. For multiplayer this is the one place the network link goes in.
- **Machine actions** (`Game/MachineActions.cs`). Power, queue a product, assign a product, remove jobs, clear
  the queue: one set of functions. The terminal page, the machine's own screens and the THIS BLOCK widgets all
  call these, so they always behave the same.
- **Amounts.** Click = 1, Ctrl = 10, Shift = 100, Ctrl + Shift = 1000. Ctrl + right-click on a product takes
  that many off the queue (plain right-click opens the menu).

### Production widgets (THIS BLOCK)

- **ACTIVE RECIPE** shows what the machine makes now, why it is waiting (NEED MOTOR, OFF, IDLE), time left, a
  progress bar and what comes next. LAYOUT in the right-click menu: LINE, CARD or ICON (a big item icon in a
  ring). SHOW turns parts on or off (icon, name, bar, %, time, status, count, next). Clicking the big icon opens the product
  pop-up for that machine.
- **PRODUCT PICKER** has two LAYOUTs. BUTTONS: one button per product. CHOOSE: one button showing the current
  product (the assigned one in ASSIGN mode, else the job at the front of the queue, else CHOOSE PRODUCT);
  clicking it opens the product pop-up.
- **The product pop-up** is the same icon grid as the terminal page's product picker (`Game/ProductGrid.cs`,
  drawn by both). In QUEUE mode a click adds jobs (Ctrl / Shift amounts work) and the pop-up stays open, Ctrl +
  right-click removes. In ASSIGN mode a click assigns that product and the pop-up closes. CLOSE, or a
  right-click outside it, closes it. The wheel scrolls it. It is only open on your screen and is not saved.

## Game hooks (what each one is for)

| Feature (as in the log) | Game method | Why |
| --- | --- | --- |
| Themed UI content option | `EnumPropertyElement.ReloadOptions`, `EnumToLocalizeConverter.Convert` | Add the Themed entries to the LCD Content dropdown and give them names. |
| Touchscreen aim | `InteractorEntityComponent.ProcessDummies` | After the game works out what you look at, find the point on the aimed screen. |
| Touchscreen seated aim | `ParticleEffectsSessionComponent.UpdateCameraPosition` | Read the camera each frame to aim from a seat. |
| Touchscreen draw | `LcdPanelSurfaceRenderComponent.RebuildSurfaceContent`, `.TickFsrMask`, `.ApplySurfaceDesiredState`, `LcdContentRendererSessionComponent.Render` | Draw our panel into the game's LCD surface, keep it redrawing while it changes, and keep the screen switched on. |
| Touchscreen press | `UseTerminalAction.InteractPrimaryStart` | F on a themed screen presses the button under the crosshair instead of opening the terminal. |
| Vending server | `Scene.Tick` | The server tick: read screens, run requests, publish what clients draw. |
| Assigned refuses requests | `ItemConverterComponent.CanProduceItem` | A machine set to "assigned" mode makes only its assigned product. |
| Hide touchscreen art from the LCD image picker | `LcdPanelBlockDetailModelServer` constructor | Pictures named `TS_...` are skin art, so they're hidden from the normal image list. |
| Block page dead-block guard | `ResourceNodeBlockDetailModelServer.Update` | Skip a block page whose block was just destroyed (the game's page would throw). |

Typing into a screen (search boxes) puts one extra input layer on top of the game's input stack while you type,
so your keys don't move the character; Enter or looking away removes it.

## Where the code is

| File | What it does |
| --- | --- |
| `TouchscreenPlugin.cs` | Start-up: install features, then a 1 Hz tick on the engine thread. |
| `AnyScreen.cs` | Aim maths, buttons, scrolling, page navigation (no game types). |
| `BlockPanel.cs`, `Menu.cs`, `OsText.cs`, `Skin.cs` | The plain data a screen shows, saved screen text, colour styles. |
| `Game/Hooks.cs` | Feature list, the main hooks, vending machine. |
| `Game/AnyScreenGame.cs` | The Content option and the surface drawing. |
| `Game/DataHub.cs` | One cached entry per grid, systems of sub/docked grids. |
| `Game/PanelServer.cs` | Server: which screens, read a few per tick, run requests. |
| `Game/TerminalServer.cs`, `Game/TerminalScreen.cs` | The F menu on a screen (block list, block pages). |
| `Game/OsApps.cs` | The OS shell and its apps (DASHBOARD, SYSTEM). To add an app: one new class. |
| `WidgetKinds.cs` | One sheet per widget kind: name, ADD APP category and code, starting size, how often it is read, whether screens share the read, which options it has. The settings page and the right-click menu both ask it, so they never disagree. To add a widget: one line here, then its reader. |
| `Game/InfoServer.cs`, `Game/InfoScreen.cs`, `Game/Info*.cs` | Themed: Info dashboard and its widgets (`ReadTile` in InfoServer.cs picks each kind's reader). |
| `Game/BlockSource.cs` | Which blocks a widget reads: the screen's system of joined grids, then FIND BY. |
| `ScreenRequests.cs` | Every press as a request: who pressed, from which screen; answered on that screen. |
| `Game/CockpitScreens.cs`, `Game/MachineScreens.cs` | Main display + widget screens on cockpits and machines; the THIS BLOCK widgets' data. |
| `Game/MachineActions.cs` | The one set of machine actions (power, queue, assign, remove) every screen uses. |
| `Game/ProductGrid.cs` | The product icon grid, shared by the terminal picker and the widget pop-up. |
| `Game/ProductionServer.cs` | Machine jobs, queues and ASSIGN mode. |
| `Game/RecipeMerge.cs` | One recipe per product on smelters, with a source priority list. |
| `Game/SkinArt.cs`, `Game/SkinDraw.cs` | Art from `TS_` pictures (mods can add them) and shapes drawn in code. |
| `Game/Typing.cs` | Real-keyboard typing. |
| `screens.json` | Measured screen rectangles for every vanilla LCD surface. |

## Multiplayer

Single player / local host only for now. Screen data reaches the renderer in memory and clicks come back in
memory. What is already MP-shaped: reads run on the server, drawing is per client, setups save in a field the
game syncs. Still to build once Space Engineers 2 ships multiplayer for plugins: read priority from every
player's position, sending screen data to remote players, remote clicks with a permission check per player.
Research notes: `docs/MULTIPLAYER_RESEARCH.md`.
