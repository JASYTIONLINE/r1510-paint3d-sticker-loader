# Paint 3D sticker loader — script plan

Paint 3D does not keep the custom-sticker menu inside a project. This app refills that menu for the current session from a sticker library. The next time a project opens, tiles go back to the program icon. The PNGs stay in the library, so the load can run again.

## Locations

- Installed application: `C:\Program Files\Paint 3D Sticker Loader\`
- Shared sticker folder (not inside any project): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures`
- Projects index (read live): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Projects\Projects.json`
- Libraries root (pasted into the file dialog): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\StickerLibraries`
- Library folders: `PoE 2` and `PoE 1` (short names), plus any archive created from the control panel.
- Map file: `StickerLibraries\library-map.json`
  - Every known Path of Exile Checkpoint project maps to `PoE 2`: thumbnail creator, tn creator episode 35, q3-grelwood, q2-devourer-reward, ep2-summoner-v-biera_recent, q2i1-skelly-warrioir, ep4-summoner-v-areagne, ep5-sum-v-brambleghast, ep6-sum-v-rustking, ep14-sum-v-candlemass, ep11-sum-v-crowbell, ep15-sum-v-geonor, ep10-sum-v-lachl, UC Album Art.
  - Any project folder not in that list maps to `PoE 1`.
- The map is keyed by the project display name from `Projects.json`, resolved to the live `Path` (the Checkpoint or WorkingFolder name) at run time. Do not hard-code Checkpoint numbers.

Sticker libraries, the map, the auto-start toggle, the loaded-projects list, and Save As archives stay in AppData. The program itself is installed to Program Files.

Do not move or copy existing sticker PNGs until a later step. Library folders stay empty aside from a short readme in each.

## Launch

The sticker flow starts only when a project is opened in Paint 3D, and only if the toggle is on. There is no terminal command, and the desktop icon does not start the sticker flow. It opens the control panel. The user never starts the watcher by hand.

### Watcher deployment

Ship the watcher and the control panel as one installable app. A small WinForms program is the window, packaged with an Inno Setup installer (or an MSI) so Windows lists it under Settings > Apps > Installed apps. A bare Startup-folder shortcut is not the install method, because that would not appear in Remove Programs.

The installer registers the app in Add/Remove Programs, installs the program under `C:\Program Files\Paint 3D Sticker Loader\`, registers a logon startup entry, and places the custom desktop icon. After install, Windows starts the watcher at login with no click and no terminal. It runs silently and is always watching `Projects.json`.

Uninstall from Remove Programs stops the watcher process and removes the startup entry, the desktop icon, the Program Files install, and any registry keys the installer created. Data under `StickerLibraries` in AppData is left in place.

### Desktop control panel

The desktop icon is a real `.ico` file, not a shortcut with the Windows arrow. Design: a peeling sticker with a gold border on a dark red tile, at 16, 32, 48, and 256 pixels, so it stays sharp on the desktop. Double-clicking it opens the control panel. The installer creates this icon on the desktop during install and deletes it during uninstall.

The control panel is that same small WinForms window. It shows:

- An on/off switch for auto-start when a project opens. The switch writes `StickerLibraries\auto-start.txt` (`on` or `off`). The watcher keeps running either way.
- Status text: "Watching" when the watcher process is running and reading `Projects.json`, or "Not running" when it is not.
- A live list of projects that have had stickers loaded through the Add sticker flow. The watcher records each successful load in `StickerLibraries\loaded-projects.json`. Each row shows the project name from `Projects.json` and the archive that was loaded (`PoE 2`, `PoE 1`, or a custom archive). The list refreshes when a load finishes and when a project opens. Projects with no sticker load do not appear.
- A **New Archive** button. The user types a folder name, such as `PoE 3` or any custom name. The control panel creates that subfolder inside `StickerLibraries`, empty, with no PNGs, and adds the name to `library-map.json` as an archive that can be chosen. It then shows up in the file dialog next to `PoE 2` and `PoE 1`, and the project-open flow can load stickers from it the same way.

### Watcher signals

The watcher does not key off the Paint 3D process starting. `Projects.json` is queried live. An open shows up as a new or changed `WorkingFolder` entry: `Path` points at `WorkingFolder` or `WorkingFolder (n)`, and `SourceId` points at the saved project that was opened. The watcher remembers the last `Id`, `Path`, and `DateTime` it has already handled. When a WorkingFolder entry appears or its `DateTime` changes, that is a project open.

### Toggle

The toggle is stored next to the libraries as `StickerLibraries\auto-start.txt` containing `on` or `off`. The watcher process stays running either way.

- **On.** When a project opens, the watcher starts the flow below.
- **Off.** The watcher keeps watching and does not start the flow. The script never runs.

## Save As backup

This is a separate trigger from the project-open flow. It runs when the user saves a project with Save As. A normal save does not run it.

`Textures` sits next to `Projects` under `LocalState`. It is the shared sticker folder. It is not inside a WorkingFolder or a Checkpoint.

The watcher keeps the last set of Checkpoint paths from `Projects.json`.

- **Save As.** A brand-new Checkpoint folder appears on disk, and `Projects.json` gains a new line for it: a new `Id`, an empty `SourceId`, and a `Path` that was not in the previous snapshot. When that happens, copy the entire `Textures` folder into its own archive named after that project's `Name`, under `StickerLibraries\SaveArchives\<project name>\`. Do not put the copy inside the Checkpoint folder. Paint 3D deletes files inside a Checkpoint when a later normal save replaces it, and that would destroy the backup.
- **Normal save.** The existing Checkpoint folder is rewritten and its `DateTime` changes. No new Checkpoint path appears. Do not copy `Textures`.

The copy includes every sticker PNG in `Textures` at the moment of the Save As. Opening a project only changes a WorkingFolder entry and does not run this backup.

## Flow

1. Read `Projects.json` live and show the project list from it.
2. The user picks one project from that list. The script looks up that project's library (`PoE 2`, `PoE 1`, or a custom archive) from the map.
3. One-time setup: the user clicks **Add sticker** so the script records that button's coordinates.
4. The script clicks **Add sticker**, waits for the file dialog, presses `Ctrl+L`, and pastes the `StickerLibraries` path.
5. The user opens the right archive subfolder with the mouse (`PoE 2`, `PoE 1`, or a folder created with **New Archive**). A click only highlights a folder. The address bar updates after the folder opens.
6. The script asks whether this is the correct folder. The user confirms. The script reads the address bar (`Ctrl+L`, then `Ctrl+C`) and treats that path as the sticker archive folder.
7. The script counts the PNG files in that folder and announces the count out loud, for example: "There are 12 stickers in this folder."
8. The script asks: add all, or select some?
   - **Add all.** The script runs the Add-sticker loop for every PNG in the folder.
   - **Select some.** The script pauses. The user Control-clicks the files they want in the open file dialog. When the user confirms that selection, the script adds only those chosen files, one by one, via **Add sticker**. No other files are added.
9. Add-sticker loop, for each chosen PNG:
   - Click **Add sticker**.
   - Wait for the file dialog.
   - Put that file's full path in the file name box and press Enter.
   - Wait until the dialog closes before the next file.

Paint 3D's picker accepts one file per **Add sticker** click, so the loop repeats once per chosen PNG.
