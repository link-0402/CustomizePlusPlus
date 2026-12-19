# Customize++

Customize++ is a Dalamud plugin for Final Fantasy XIV that edits your character's bones: scale, rotation and position, per bone, live in game. It is a drop-in replacement for Customize+ and keeps its profiles, templates, commands and IPC, so Glamourer, Brio and sync plugins keep working with it.

Additions over Customize+ include a clickable bone map, an on-screen bone gizmo with a point mode, a glow showing which part of the body a bone moves, multi-bone selection, per-bone edit history with undo and redo, and splitting a profile by body region.

## Installing

Customize++ is in testing. In Dalamud, open `/xlsettings`, go to **Experimental**, turn on **Get plugin testing builds**, and add this custom plugin repository:

```text
https://raw.githubusercontent.com/link-0402/DalamudPlugins/main/repo.json
```

Then install Customize++ from `/xlplugins`. It uses the same internal name and settings folder as Customize+, so disable or remove Customize+ first; only one of the two can be loaded.

## Credits and licence

Customize++ is a modified version of [Customize+](https://github.com/Aether-Tools/CustomizePlus) by Risa and contributors, licensed under Apache-2.0 ([LICENSE.md](LICENSE.md)). Customize+ in turn builds on code from [Glamourer](https://github.com/Ottermandias/Glamourer), [Penumbra](https://github.com/xivdev/Penumbra), [ECommons](https://github.com/NightmareXIV/ECommons) and [Ktisis](https://github.com/ktisis-tools/Ktisis).

The bone map is licensed under GPL-3.0 ([LICENSE-GPL-3.0.txt](LICENSE-GPL-3.0.txt)), which makes Customize++ as a whole distributed under GPL-3.0. The files and their sources are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Final Fantasy XIV © SQUARE ENIX CO., LTD. All Rights Reserved. Customize++ is not affiliated with SQUARE ENIX CO., LTD.
