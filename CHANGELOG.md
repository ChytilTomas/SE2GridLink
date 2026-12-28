# Changelog

## 0.1.1 - worlds no longer depend on GridLink

For Space Engineers 2 4.1.1.97, single player. No new features.

- Fixed: every world saved while GridLink 0.1.0 was loaded named GridLink as a required mod, and the game refused to load that world without
  GridLink. Worlds saved with 0.1.1 no longer name it.
- A world already saved with 0.1.0: load it once with 0.1.1 and save it. After that it loads without GridLink. Old autosaves and backups
  keep the entry until they are loaded and saved in the same way.
- The README now says what uninstalling means for your worlds.

## 0.1.0 - first complete release

For Space Engineers 2 4.1.1.97, single player.

- Wrist emitter on the left forearm, with an animated arm raise in first and third person.
- Hologram with a live list of your own grids that have a working antenna in direct range: name, distance and signal.
- Details of the grid under the finger: direction, battery, damaged blocks. An amber dot marks grids with a problem.
- One click opens the game's native control panel of that grid; buttons in its header go to the previous and next grid.
- A lost connection closes the panel, is shown on the hologram and leads back to the list.
- Ships with a foreign grid docked are refused. Direct turret control is blocked.
- Settings on the hologram: key, size, brightness, finger speed and sounds.

Known limitations are in the README.
