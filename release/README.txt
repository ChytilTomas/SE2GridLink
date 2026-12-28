GridLink 0.1.1 - a Space Engineers 2 prototype

Raise your left arm, and a hologram above the wrist lists your own grids that
an antenna connects to you right now. Touch one, and the game's own control
panel of that grid opens, from as far as its antenna signal reaches.

Made for Space Engineers 2 version 4.1.1.97 (Steam, Windows).
Single player only.

BEFORE YOU START
  A plugin is code that runs with the same rights as the game. Run it only if
  you trust the person who gave it to you, and back up the worlds you care
  about.

INSTALL
  1. Unzip everything into a new folder. Keep the Mod folder next to
     SE2GridLink.dll: it holds the model of the emitter on the wrist.
  2. Double-click launch.cmd. It finds the game through Steam and starts it
     with GridLink.
     If it cannot find Steam, run this once in PowerShell in that folder:
       .\find-game.ps1 -SteamDir "<folder with steam.exe>"
  Do not use this package and the SE2 Plugin Loader version of GridLink at
  the same time. launch.cmd starts the game with GridLink only.

UPDATE
  Unzip the new version into a new folder and use its launch.cmd. Your
  settings stay.

UNINSTALL
  Delete the folder. Settings and logs are in
  %APPDATA%\SpaceEngineers2\GridLink; delete that folder too if you like.

  What this means for your worlds:
  - Last saved with 0.1.1: the world loads without GridLink. Nothing in it is
    lost, only the wrist terminal and its remote access are gone.
  - Last saved with 0.1.0: the game refuses to load it ("Loading Failed"),
    because it lists GridLink as a required mod. The world is not damaged:
    install GridLink again, and it loads.
    To free it, load it once with 0.1.1 and save it, before you uninstall.
    Old autosaves and backups need GridLink until you do the same with them.
  - GridLink adds no blocks to your worlds. In every save the game keeps a
    list of textures it showed recently, and the emitter's can be among them.
    Without GridLink the game skips those entries; this is harmless.

USE
  You need a grid of your own with a powered, working antenna whose
  signal reaches you. It works on foot, not in a cockpit or seat.
    O             raise or lower the arm
    Mouse         move the finger
    Left click    open the control panel of the grid under the finger
    Wheel         scroll a long list, or go to the next grid
    Right click   lower the arm

SETTINGS
  The gear on the hologram: key, size, brightness, finger speed, sounds.
  Choose a key that the game does not use. RESET brings back the defaults.

KNOWN LIMITATIONS
  - No multiplayer or dedicated servers.
  - Direct antenna range only, no relaying from grid to grid.
  - Only the control panel: no remote inventory, production or direct turret
    control. A ship with somebody else's grid docked to it is refused.
  - A game update can switch parts off until GridLink is updated.
  - Do not use { or } in grid names: the game itself may then fail to load
    the world.

IF SOMETHING IS WRONG
  GridLink's log:  %APPDATA%\SpaceEngineers2\GridLink
  Game's log:      %APPDATA%\SpaceEngineers2\Temp\Logs

LICENCES
  LICENSE (MIT) and THIRD_PARTY_NOTICES.md. SHA256SUMS.txt lists a checksum
  for every other file of this package.
  Unofficial community prototype, not affiliated with or endorsed by Keen
  Software House.
