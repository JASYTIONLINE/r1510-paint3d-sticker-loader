# Case Study: Paint 3D Sticker Autoloader

This is a case study of a Windows desktop app I built to keep custom Paint 3D stickers with the project they belong to. Version 0.1.0. MIT license.

## The problem

Paint 3D does not store the custom-sticker menu inside a project. Every project shares one live folder:

`C:\Users\johnb\AppData\Local\Packages\Microsoft.MSPaint_8wekyb3d8bbwe\LocalState\Textures`

Adding a sticker writes a PNG there. Opening another project, or simply coming back later, clears that menu. The tiles fall back to the program icon. The images are not kept per project, and Paint 3D can wipe `Textures` on the next open. There is no library I can point at and say "these stickers belong to this project."

A saved project is a Checkpoint folder under `LocalState\Projects`, indexed by `Projects.json`. A normal save rewrites that Checkpoint. Anything I stored inside it would be destroyed on the next save. The live edit copy is a WorkingFolder, also listed in `Projects.json`. Opening a project creates or changes a WorkingFolder line. It does not mean the Checkpoint was rewritten.

Microsoft retired Paint 3D in 2024 and removed it from the Store. The installed package still runs, and it cannot be patched. The fix has to live outside the app.

## What I built

Paint 3D Sticker Autoloader is one WPF process. It watches Paint 3D, keeps a vault of sticker PNGs per project, and loads that vault back into the sticker menu when the project opens.

The vault is `C:\Users\johnb\AppData\Local\StickerLibraries`. Each subfolder is named for the Paint 3D project, not for `Checkpoint (14)` or `WorkingFolder (2)`. Several saves of one project share that one folder. The dashboard lists those folders, with a PNG count, and can create a folder or copy PNGs into it.

Four pieces run together:

1. **Project-open watcher.** Every two seconds it reads `Projects.json`. A project open is a WorkingFolder line that is new or whose path or `DateTime` changed. The first read is a baseline and does not fire. The project's `Name` is the vault folder. `SourceId` points at the Checkpoint it was opened from, and that name is recorded in `archive.json` inside the vault folder. An empty `SourceId`, which is what Untitled projects have, does not throw. The folder is still created from the project name. A blank name creates nothing.

2. **Load flow.** If the dashboard toggle is on, opening a project drives Paint 3D's Add sticker button with UI Automation, opens the vault folder, and adds the top-level PNGs. The user can add all of them or pick some. The toggle off leaves the process polling and skips this flow. Exit is the only thing that stops the process.

3. **Textures watcher.** A `FileSystemWatcher` on Paint 3D's live `Textures` folder treats a new PNG as a sticker that was just added. Paint 3D can write several files in one burst, so the events are debounced and each file is copied once into the current project's vault folder. The dashboard reloads when that copy lands.

4. **Startup sync.** If Paint 3D (`PaintStudio.View`) is already running when the dashboard opens, the app reads `Projects.json`, picks the WorkingFolder with the newest `DateTime`, and copies any live `Textures` PNGs that are missing from that one vault folder. It does not fan the same images out to every project.

The dashboard window is the control panel. The X button hides it to the tray and leaves the watchers running. Clicking the tray icon shows it again and reloads the list. Minimize is a normal minimize. Exit asks for confirmation, then shuts the process down and removes the tray icon.

## Design decisions

**The vault is outside the Checkpoint.** A normal save replaces the files inside a Checkpoint. A sticker archive stored there would not survive the next save. `StickerLibraries` sits under the user profile, next to Paint 3D, not inside it. Uninstall leaves that folder in place.

**One folder per project name.** I first mirrored Checkpoint folder names. That produced a vault entry for every save, including empty Checkpoint folders when a project had no `SourceId`. The rule I settled on is the project name only. Untitled with an empty checkpoint still gets `StickerLibraries\Untitled` and an `archive.json`.

**Startup sync targets the last-opened project only.** `Textures` is one shared folder. Copying it into every name in `Projects.json` would stamp the current stickers onto old projects. The open project is the WorkingFolder line with the latest `DateTime`, which is the same signal the project-open watcher uses.

**I removed the Save As backup.** An earlier version copied all of `Textures` into `StickerLibraries\<project>\TexturesBackup` when a new Checkpoint appeared. That copy had to live outside the Checkpoint for the same wipe reason. Once the Textures watcher and the startup sync were copying new PNGs into the vault as they were added, the Save As copy was a second archive of the same files. I deleted it, including its log line. The live path is still the shared `Textures` folder. Nothing is written into a Checkpoint.

**WinExe, not a console app.** The project was a console executable, so launching the dashboard opened a terminal behind the window. `OutputType` is `WinExe`. The watchers and the WPF window are the same process. There is no console for the user to close by mistake.

**The dashboard list is not a one-time snapshot.** The first version loaded `StickerLibraries` when the window opened and only again after New Archive, Add stickers, or Clear All. A folder created a few seconds later, by a project open or a Save As, stayed invisible until restart. A `FileSystemWatcher` on the vault reloads the list when a subfolder is added, removed, or changed. Restoring the window from the tray reloads it too. `config.json` and `watcher.log` are ignored so a log write does not rebuild the list.

## Stack

- .NET 8, WPF for the dashboard, Windows Forms for the tray icon
- `FileSystemWatcher` on the vault and on Paint 3D's `Textures` folder
- UI Automation and `SendKeys` for the Add sticker dialog. Paint 3D accepts one file per click, so the load loop repeats
- Inno Setup 6 installer: self-contained win-x64 publish, Program Files, startup shortcut, desktop icon, Add/Remove Programs. Uninstall task-kills the watcher before it deletes files, and it does not delete `StickerLibraries`
- SignPath is the planned release signing path. The 0.1.0 build in this repo is not signed yet. That is documented in `docs/SIGNING.md`

The installed app does not need a separate .NET runtime. The SDK is only for building.

## How I built it

I shipped it in slices, and a few of those slices were replaced once I had watched Paint 3D actually behave.

- **Watcher.** Read `Projects.json`, tell a WorkingFolder open from a Checkpoint save, and do nothing on the first poll.
- **Dashboard.** Inventory, New Archive, Add stickers, the on/off toggle, tray hide, and Exit.
- **Load flow.** Create the vault folder, count PNGs, and drive Add sticker. A console test covers the folder rules without touching Paint 3D.
- **Save As backup.** Copy `Textures` on a new Checkpoint. I later removed this.
- **Installer.** One EXE, UAC on install and again on uninstall, data folder preserved.
- **Corrections after using it.** Project-name vaults, refresh when the vault changes, copy new `Textures` PNGs into the open project, startup sync for the last-opened project only, no console window.

## What went wrong, and what I changed

**Paint 3D clears the sticker menu.** The PNGs can still be on disk while the menu shows the program icon. `GetThumbnailAsync` is returning an icon, and the Store package cannot be patched. The app reloads the vault on the next project open instead of trying to fix Paint 3D.

**Untitled projects have an empty checkpoint name.** `Projects.json` has a WorkingFolder, a name, and a blank `SourceId`. The first loader required a Checkpoint name and threw. The exception was swallowed, so the dashboard showed nothing and no folder appeared. The fallback is the project name. A blank name still creates nothing.

**The dashboard looked empty when the files were already there.** The window had opened before the vault folder existed, and nothing asked it to look again. That is why the list reloads on vault changes, on project open, and when the window comes back from the tray.

**A File Explorer window can lie.** I put a Debug shortcut on the OneDrive desktop. A stale Explorer window did not list it. A new Explorer window, and the shell namespace, did. The shortcut was never missing from disk.

**A console window is not a harmless extra.** Users close it and think they quit the app. The subsystem is Windows, not console.

**Installer UAC is two prompts, on purpose.** Install and uninstall both need administrator rights. A silent flag hides the wizard. It does not skip the consent prompt when the machine is set to ask.

## What this case is about

The interesting part is not the WPF grid. It is refusing to treat Paint 3D's files as a database. `Projects.json` is a live index that Paint 3D rewrites. `Textures` is a session cache that gets wiped. A Checkpoint is a save slot that gets replaced. The durable copy has to sit outside all three, be named for the project the user recognizes, and update when Paint 3D writes a PNG rather than when the user remembers to click Refresh.
