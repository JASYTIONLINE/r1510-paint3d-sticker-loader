# Paint 3D Sticker Autoloader — script plan

Paint 3D does not keep the custom-sticker menu inside a project. This app refills that menu for the current session from a sticker library. The next time a project opens, tiles go back to the program icon. The PNGs stay in the library, so the load can run again.

## Locations

- Installed application: `C:\Program Files\Paint 3D Sticker Autoloader\`
- Shared sticker folder (not inside any project): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures`
- Projects index (read live): `C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Projects\Projects.json`
- Libraries root: `C:\Users\johnb\AppData\Local\StickerLibraries`
- First-install folder: `C:\Users\johnb\AppData\Local\StickerLibraries\Default`, empty of PNGs. When the installer finishes, the app opens this folder. It does not open PoE 1, PoE 2, or a Checkpoint mirror.
- Project mirrors: a subfolder whose name is the opened project's Checkpoint folder name, for example `Checkpoint (14)`. The folder name is the mapping. There is no project-to-archive map file.
- Custom archives: folders such as `PoE 1` and `PoE 2`, created only with **New Archive** before a Paint 3D project exists. They are not Checkpoint mirrors.

Sticker libraries, the run-at-startup toggle, and Save As archives stay in `C:\Users\johnb\AppData\Local\StickerLibraries`. They are not stored under Paint 3D's LocalState folder. The program itself is installed to Program Files. Do not hard-code Checkpoint numbers. Read the live Checkpoint folder name from `Projects.json`.

Do not move or copy existing sticker PNGs until a later step. Library folders stay empty aside from a short readme in each.

## Launch

The sticker flow starts only when a project is opened in Paint 3D, and only if the toggle is on. There is no terminal command, and the desktop icon does not start the sticker flow. It opens the control panel. The user never starts the watcher by hand.

### Watcher deployment

Ship the watcher and the control panel as one installable WPF app, packaged with an Inno Setup installer (or an MSI) so Windows lists it under Settings > Apps > Installed apps. A bare Startup-folder shortcut is not the install method, because that would not appear in Remove Programs.

The installer registers the app in Add/Remove Programs, installs the program under `C:\Program Files\Paint 3D Sticker Autoloader\`, registers a logon startup entry, and places the custom desktop icon. After install, Windows starts the watcher at login with no click and no terminal. It runs silently and is always watching `Projects.json`.

When the installer finishes, it opens the app directly to `C:\Users\johnb\AppData\Local\StickerLibraries\Default`. That is the single generic default folder. It does not open PoE 1, PoE 2, or any other archive.

Uninstall from Remove Programs stops the watcher process and removes the startup entry, the desktop icon, the Program Files install, and any registry keys the installer created. Data under `C:\Users\johnb\AppData\Local\StickerLibraries` is left in place.

### Desktop control panel

The desktop icon is a real `.ico` file, not a shortcut with the Windows arrow. Design: a peeling sticker with a gold border on a dark red tile, at 16, 32, 48, and 256 pixels, so it stays sharp on the desktop. Double-clicking it opens the control panel. The installer creates this icon on the desktop during install and deletes it during uninstall.

The control panel is a WPF window titled Paint 3D Sticker Autoloader. Layout:

- Title bar at the top. The X button hides the dashboard to the system tray. The watcher keeps running and the process stays alive. Click the tray icon to open the dashboard again. The minimize button next to the X only minimizes the window and does not stop the watcher.
- A scrollable folder inventory of every subfolder under `C:\Users\johnb\AppData\Local\StickerLibraries`. Each row has a radio selector, the folder name, and the PNG count. Only one row can be selected.
- **New Archive** and **Add stickers** sit side by side under the list. Add stickers stays disabled until a row is selected. It opens a multi-select file dialog (Shift-click and Control-click) and copies the chosen PNGs into that folder. The originals stay where they were.
- Bottom left, under New Archive: a green status dot with "Running", then the toggle labeled **Paint 3D Sticker Autoloader** with **Run at startup** under it.
- Bottom right, in line with the status: **About v0.1.0**, and an **Exit** button near the bottom.
- **New Archive** creates an empty custom-named folder, such as `PoE 1` or `PoE 2`, before any Paint 3D project exists. The dialog shows this warning, in this wording: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it." The project-open flow may still create a Checkpoint-named mirror when that folder is missing.
- **Exit** is the only full shutdown. It shows this warning, with OK and Cancel: "This will shut the watcher off and you will need to start it from Programs again. If you just want to close this dashboard, hit the minimize button." OK calls `Application.Current.Shutdown()`, removes the tray icon, and stops the watcher. There is no tray fallback after OK. Cancel leaves the dashboard open. The X button does not show this warning.

### Watcher signals

The watcher does not key off the Paint 3D process starting. `Projects.json` is queried live. An open shows up as a new or changed `WorkingFolder` entry: `Path` points at `WorkingFolder` or `WorkingFolder (n)`, and `SourceId` points at the saved project that was opened. The watcher remembers the last `Id`, `Path`, and `DateTime` it has already handled. When a WorkingFolder entry appears or its `DateTime` changes, that is a project open.

### Toggle

The dashboard toggle is labeled Paint 3D Sticker Autoloader, with Run at startup under the name. It writes `C:\Users\johnb\AppData\Local\StickerLibraries\config.json` (`toggle` `on` or `off`). The watcher process stays running either way. The X button and the minimize button do not change the toggle and do not stop the watcher. Only Exit does.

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

## Backlog

- **Vault list auto-refresh.** The dashboard loads `StickerLibraries` subfolders once when the window opens, and reloads only when New Archive or Add stickers is clicked. There is no `FileSystemWatcher` or timer. Watch `C:\Users\johnb\AppData\Local\StickerLibraries` for new directories and call `RefreshArchives` on the UI thread. Also call that same refresh from the project-open event so a project-named folder the watcher creates shows up while the window is open.
- **Clear All (Beta).** The dashboard has a **Clear All (Beta)** button that asks for confirmation, then deletes every subfolder of `StickerLibraries` and refreshes the vault. It leaves `config.json` and `watcher.log`. Beta only. Remove this button before production.
- **Project-name vault.** The vault contains only project-named folders, never a folder per Checkpoint or WorkingFolder. Checkpoints for the same project share that one folder. When a project opens with an empty checkpoint name, fall back to the project name (for example `Untitled`), create `StickerLibraries\<project name>`, and write `archive.json` there. If the project name is blank, create nothing. Do not fall back to the WorkingFolder name.
- **Remove the Default folder.** Remove the code path that auto-creates a `Default` folder in `StickerLibraries` when no project name is available. The vault should only contain real project-named folders.
- **Textures watcher retry.** The Textures folder `FileSystemWatcher` subscription fails with Access denied when Paint 3D recreates the Textures folder at the same moment the watcher starts. Instead of a fixed delay, catch the subscription failure and retry with backoff until it succeeds.
- **Vault file-count refresh.** Dashboard file count does not refresh when new files are added to an existing vault folder. The folder watcher only catches new folders, not new files inside existing ones. The count should update on file changes too.
- **Count images, not only PNGs.** Replace the "PNGs" label with "images" throughout the dashboard and count all image types (JPEG, GIF, PNG, BMP, etc.), not just PNG files.
- **Dashboard reads the vault directly.** Dashboard needs to read the vault folder directly (all image types) rather than relying on the add-stickers flow to update counts.
- **Open vault in File Explorer.** Dashboard needs to open the vault folder in File Explorer when requested, so the user can browse and manage files inside the vault directly until they are done.
- **Check GitHub monetization.** Reminder only: review GitHub monetization settings for the account and for `JASYTIONLINE/r1510-paint3d-sticker-loader`, and confirm monetization is in place. Do not treat this as work to do until it is picked up.
