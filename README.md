<p align="center"><img src="docs/images/cover.jpg" width="100%" alt="GridLink: the wrist hologram with the list of reachable grids"></p>

# GridLink

A Space Engineers 2 prototype. Raise your left arm, and a hologram above the wrist lists your own grids that an antenna connects to you right now. Touch one, and the game's own control panel of that grid opens, from as far as its antenna signal reaches.

**Version 0.1.1** · Space Engineers 2 **4.1.1.97** (Steam, Windows) · **single player only** · [Changelog](CHANGELOG.md)

**[▶ Watch the teaser on YouTube](https://youtu.be/USYMR16f7tQ)** (14 seconds)

<p align="center"><img src="docs/images/gridlink-clip.webp" width="100%" alt="The arm rises, the list unfolds and the right hand points at one grid after another"></p>
<p align="center"><em>Rendered animation: arms, finger and hologram move as in the game, in front of its starfield.</em></p>

## What it does

- **A terminal on the wrist.** One key raises the arm: the emitter lights up, what you hold is put away, and your right hand works the hologram like a touchpad. Lower the arm and your tool is back. It also shows in third person.
- **Only live connections.** The list holds the grids that are yours, have a working antenna and are in direct range at this moment. It updates by itself. Grids that are off or out of range are not shown and not remembered.
- **One click to the control panel.** The game's native control panel opens on the chosen grid. Its header shows distance and signal and has buttons to the previous and next grid.
- **Useful before you choose.** The upper line shows the direction, battery charge and damaged blocks of the grid under your finger. An amber dot marks a grid with damage or less than 20 % battery.
- **Safe by default.** A ship with somebody else's grid docked to it is refused as a whole. When the connection is lost, the panel closes, the hologram says so, and the list comes back.
- **The game's own sounds**, at a volume you choose.

## Install

**SE2 Plugin Loader:** install GridLink from the catalog at [se2pl.dev](https://se2pl.dev) and start the game with the loader.

**ZIP package:**

1. Unzip `SE2GridLink_v0.1.1.zip` into a new folder. Keep the `Mod` folder next to `SE2GridLink.dll`: it holds the emitter's model.
2. Double-click `launch.cmd`. It finds the game through Steam and starts it with GridLink.
   If it cannot find Steam, run `.\find-game.ps1 -SteamDir "<folder with steam.exe>"` there once in PowerShell.

Use one of the two, not both at the same time. `launch.cmd` starts the game with GridLink only; to use it together with other plugins, take the loader.

A plugin is code that runs with the same rights as the game. Install only plugins you trust, and back up the worlds you care about.

**Update:** unzip into a new folder and use its `launch.cmd`; your settings stay.

**Uninstall:** remove GridLink in the loader, or delete the folder. Your settings and logs are in `%APPDATA%\SpaceEngineers2\GridLink`; delete that folder too if you like. The launcher remembers where Steam is in `%LOCALAPPDATA%\prototype-engineers\steam-path.txt`.

**What uninstalling means for your worlds:**

| World last saved with | Without GridLink |
|---|---|
| **0.1.1** | Loads. Nothing in it is lost, only the wrist terminal and its remote access are gone. |
| **0.1.0** | The game refuses to load it ("Loading Failed"), because 0.1.0 made the game list GridLink as a required mod. The world is not damaged: **install GridLink again, and it loads.** |

- **Free a 0.1.0 world before you uninstall:** load it once with 0.1.1 and save it. Old autosaves and backups need GridLink until you do the same with them.
- **Install again later:** GridLink works as before, with your settings if you kept their folder.
- GridLink adds no blocks to your worlds. In every save the game keeps a list of textures it showed recently, and the emitter's can be among them. Without GridLink the game skips those entries; this is harmless.

## Use

You need a grid of your own with a powered, working antenna whose signal reaches you. It works on foot, not in a cockpit or seat.

| Control | Effect |
|---|---|
| **O** | Raise or lower the arm |
| Mouse | Move the finger; pushing past the edge turns the view |
| Left click | Open the control panel of the grid under the finger |
| Wheel | Scroll a long list, or go to the next grid |
| Right click | Lower the arm; on the settings page: back to the list |

The game's control legend at the bottom of the screen shows the same.

## Settings

The gear in the upper line of the hologram opens them. Changes are saved at once.

| Setting | Default | Range |
|---|---|---|
| Key to raise the arm | O | click the row, then press the new key |
| Hologram size | 100 % | 70 to 130 % |
| Brightness | 100 % | 40 to 160 % |
| Finger speed | 100 % | 40 to 160 % |
| Sounds | 100 % | 0 to 200 % |

Hold the left button on a slider and move, or turn the wheel over it. **RESET** brings back the defaults. The settings are kept in `%APPDATA%\SpaceEngineers2\GridLink\settings.json`.

Choose a key that the game does not use: otherwise each press does both.

## Known limitations

- Single player only. Multiplayer and dedicated servers are not supported.
- Direct antenna signal only; the range is the one of the grid's antenna. No relaying from grid to grid.
- On foot only, not in a cockpit or seat.
- Only the Control Panel tab. No remote inventory or production, and no direct turret control: its button is gray.
- A world with hundreds of antenna grids was simulated, not played.
- The hologram's texts are in English.
- Made for game version 4.1.1.97. A game update can switch parts off until GridLink is updated; the log says which.
- Do not use `{` or `}` in grid names: the game itself may then fail to load the world.

## If something is wrong

GridLink's log is in `%APPDATA%\SpaceEngineers2\GridLink\`, the game's in `%APPDATA%\SpaceEngineers2\Temp\Logs\`. Please add GridLink's newest log to a bug report, and look through it first: it contains the names of your grids.

## Build from source

You need the .NET 9 SDK or newer and the game from Steam.

- `dotnet build SE2GridLink.csproj -c Release` builds the plugin with the emitter's model next to it.
- `dotnet run --project tests` checks GridLink's rules without the game.
- `run-game.ps1` builds, copies to `bin\Deploy` and starts the game; `-NoLaunch` leaves out the start.
- `package.ps1` makes the ZIP in `dist\`.

`Game\` is the only folder that touches the game's code. The emitter's sources are in `mod\GridLink`, its export with the game's Mod SDK in `plugin-content\Mod`.

## Licence

GridLink is under the [MIT License](LICENSE). It uses Harmony and parts of Keen Software House's prototype toolkit, both MIT: see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

GridLink is an unofficial community prototype. It is not affiliated with or endorsed by Keen Software House.
