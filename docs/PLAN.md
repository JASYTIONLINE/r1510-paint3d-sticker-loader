# Paint 3D sticker loader — script plan

Paint 3D does not keep the custom-sticker menu inside a project. This app refills that menu for the current session from a sticker library. The next time a project opens, tiles go back to the program icon. The PNGs stay in the library, so the load can run again.

## Locations

- Installed application: `C:\Program Files\Paint 3D Sticker Loader\`
- Shared sticker folder (not inside any project): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures`
- Projects index (read live): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Projects\Projects.json`
- Libraries root: `C:\Users\johnb\AppData\Local\StickerLibraries`
- First-install folder: `C:\Users\johnb\AppData\Local\StickerLibraries\Default`, empty of PNGs. When the installer finishes, the app opens this folder. It does not open PoE 1, PoE 2, or a Checkpoint mirror.
- Project mirrors: a subfolder whose name is the opened project's Checkpoint folder name, for example `Checkpoint (14)`. The folder name is the mapping. There is no project-to-archive map file.
- Custom archives: folders such as `PoE 1` and `PoE 2`, created only with **New Archive** before a Paint 3D project exists. They are not Checkpoint mirrors.

Sticker libraries, the auto-start toggle, the loaded-projects list, and Save As archives stay in `C:\Users\johnb\AppData\Local\StickerLibraries`. They are not stored under Paint 3D's LocalState folder. The program itself is installed to Program Files. Do not hard-code Checkpoint numbers. Read the live Checkpoint folder name from `Projects.json`.

Do not move or copy existing sticker PNGs until a later step. Library folders stay empty aside from a short readme in each.

## Launch

The sticker flow starts only when a project is opened in Paint 3D, and only if the toggle is on. There is no terminal command, and the desktop icon does not start the sticker flow. It opens the control panel. The user never starts the watcher by hand.

### Watcher deployment

Ship the watcher and the control panel as one installable app. A small WinForms program is the window, packaged with an Inno Setup installer (or an MSI) so Windows lists it under Settings > Apps > Installed apps. A bare Startup-folder shortcut is not the install method, because that would not appear in Remove Programs.

The installer registers the app in Add/Remove Programs, installs the program under `C:\Program Files\Paint 3D Sticker Loader\`, registers a logon startup entry, and places the custom desktop icon. After install, Windows starts the watcher at login with no click and no terminal. It runs silently and is always watching `Projects.json`.

When the installer finishes, it opens the app directly to `C:\Users\johnb\AppData\Local\StickerLibraries\Default`. That is the single generic default folder. It does not open PoE 1, PoE 2, or any other archive.

Uninstall from Remove Programs stops the watcher process and removes the startup entry, the desktop icon, the Program Files install, and any registry keys the installer created. Data under `C:\Users\johnb\AppData\Local\StickerLibraries` is left in place.

### Desktop control panel

The desktop icon is a real `.ico` file, not a shortcut with the Windows arrow. Design: a peeling sticker with a gold border on a dark red tile, at 16, 32, 48, and 256 pixels, so it stays sharp on the desktop. Double-clicking it opens the control panel. The installer creates this icon on the desktop during install and deletes it during uninstall.

The control panel is that same small WinForms window. It shows:

- An on/off switch for auto-start when a project opens. The switch writes `C:\Users\johnb\AppData\Local\StickerLibraries\auto-start.txt` (`on` or `off`). The watcher keeps running either way.
- Status text: "Watching" when the watcher process is running and reading `Projects.json`, or "Not running" when it is not.
- A live list of projects that have had stickers loaded through the Add sticker flow. The watcher records each successful load in `C:\Users\johnb\AppData\Local\StickerLibraries\loaded-projects.json`. Each row shows the project name from `Projects.json` and the archive folder that was loaded (the Checkpoint mirror name, or a custom archive such as `PoE 1`). The list refreshes when a load finishes and when a project opens. Projects with no sticker load do not appear.
- A **New Archive** button. This creates a custom-named folder, such as `PoE 1` or `PoE 2`, before any Paint 3D project exists. The folder is empty, with no PNGs, under `C:\Users\johnb\AppData\Local\StickerLibraries`. It is not a Checkpoint mirror. The create-folder dialog shows this warning, in this wording: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it." Custom-named folders are not created in Explorer or in the file dialog. The project-open flow may still create a Checkpoint-named mirror when that folder is missing.

### Watcher signals

The watcher does not key off the Paint 3D process starting. `Projects.json` is queried live. An open shows up as a new or changed `WorkingFolder` entry: `Path` points at `WorkingFolder` or `WorkingFolder (n)`, and `SourceId` points at the saved project that was opened. The watcher remembers the last `Id`, `Path`, and `DateTime` it has already handled. When a WorkingFolder entry appears or its `DateTime` changes, that is a project open.

### Toggle

The toggle is stored next to the libraries as `C:\Users\johnb\AppData\Local\StickerLibraries\auto-start.txt` containing `on` or `off`. The watcher process stays running either way.

- **On.** When a project opens, the watcher starts the flow below.
- **Off.** The watcher keeps watching and does not start the flow. The script never runs.

## Save As backup

This is a separate trigger from the project-open flow. It runs when the user saves a project with Save As. A normal save does not run it.

`Textures` is Paint 3D's live folder at `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures`. The loader reads it and does not store sticker archives there. It is not inside a WorkingFolder or a Checkpoint.

The watcher keeps the last set of Checkpoint paths from `Projects.json`.

- **Save As.** A brand-new Checkpoint folder appears on disk, and `Projects.json` gains a new line for it: a new `Id`, an empty `SourceId`, and a `Path` that was not in the previous snapshot. When that happens, copy the entire `Textures` folder into its own archive named after that project's `Name`, under `C:\Users\johnb\AppData\Local\StickerLibraries\SaveArchives\<project name>\`. Do not put the copy inside the Checkpoint folder. Paint 3D deletes files inside a Checkpoint when a later normal save replaces it, and that would destroy the backup.
- **Normal save.** The existing Checkpoint folder is rewritten and its `DateTime` changes. No new Checkpoint path appears. Do not copy `Textures`.

The copy includes every sticker PNG in `Textures` at the moment of the Save As. Opening a project only changes a WorkingFolder entry and does not run this backup.

## Flow

This is the only project-open behavior. The user does not pick a project from a list, and the user does not press `Ctrl+L` or navigate to a folder. The Checkpoint folder name is the archive name.

1. The watcher sees a new or changed `WorkingFolder` entry in `Projects.json`.
2. It identifies the opened project by the exact Checkpoint folder name, for example `Checkpoint (14)`. That name comes from the saved project's `Path`. Do not hard-code the number.
3. It looks for `C:\Users\johnb\AppData\Local\StickerLibraries\Checkpoint (14)` (the same name as that Checkpoint folder). If a custom archive was created ahead of time with **New Archive**, and the Paint 3D project was created with that archive's name, this path is that archive. If the mirrored folder does not exist, the watcher creates it. A newly created mirror has no PNGs.
4. The watcher opens that folder. No folder confirmation step.
5. One-time setup, if the **Add sticker** coordinates are not recorded yet: the user clicks **Add sticker** so the script records that button.
6. The script counts the PNG files in the mirror folder and announces the count out loud, for example: "There are 12 stickers in this folder."
7. The script asks: add all, or select some?
   - **Add all.** The script runs the Add-sticker loop for every PNG in the folder.
   - **Select some.** The script pauses. The user Control-clicks the files they want in the open file dialog. When the user confirms that selection, the script adds only those chosen files, one by one, via **Add sticker**. No other files are added.
8. Add-sticker loop, for each chosen PNG:
   - Click **Add sticker**.
   - Wait for the file dialog.
   - Put that file's full path in the file name box and press Enter.
   - Wait until the dialog closes before the next file.

Paint 3D's picker accepts one file per **Add sticker** click, so the loop repeats once per chosen PNG.
