# Release Notes — 0.1.0

First public build of the Paint 3D Sticker Autoloader.

## What problem does this solve

When you switch projects inside Paint 3D, your textures folder gets wiped and every sticker you've loaded is gone. If you're mid-project with an ongoing library, you're re-adding the same stickers over and over. This tool auto-loads your sticker library every time so it survives between sessions. Every time you open a new project, it loads only the stickers from that project's dedicated sticker file. No mixing, no leftovers from another project. Built for long-term work — people creating hundreds of images from the same sticker library, not one-off pops.

## What it does

- When you open a project in Paint 3D, loads sticker PNGs from the StickerLibraries folder whose name matches that project's Checkpoint folder, such as `Checkpoint (14)`. If that folder is missing, the loader creates it, then counts the PNGs, announces the count, and adds all or a selection. You do not pick the project or navigate to the folder. Sticker archives live in `C:\Users\johnb\AppData\Local\StickerLibraries`, not in Paint 3D's LocalState folder.
- Auto-starts that flow whenever you open a project in Paint 3D (toggleable).
- Dashboard from the desktop icon. It lists every StickerLibraries folder with a radio button and a PNG count. Add stickers copies selected PNGs into the chosen folder. New Archive creates a custom-named folder, such as PoE 1 or PoE 2, before a Paint 3D project exists, and warns: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it." The bottom of the window shows Running, the Paint 3D Sticker Autoloader toggle with Run at startup, Exit, and About v0.1.0. The X button hides the dashboard to the system tray and leaves the watcher running. Exit is the only full shutdown, and it asks you to confirm first. First install opens the Default folder.
- On Save As, automatically backs up the shared Textures folder into a project-named archive outside the Checkpoint folder. Normal saves do not trigger a backup.

## Requirements

- Windows 10 or 11
- Paint 3D from the Microsoft Store
- .NET desktop runtime (noted by the installer; install it if Windows reports it is missing)

## Install

Run Paint-3D-Sticker-Autoloader_0.1.0.exe. It installs to Program Files, creates the Windows startup entry for the watcher, places the desktop icon, and registers in Add/Remove Programs for a clean uninstall. When the installer finishes, it opens the app directly to `C:\Users\johnb\AppData\Local\StickerLibraries\Default`.

Windows shows a User Account Control prompt during installation and a second prompt during uninstallation. Choose Yes on each prompt so setup can continue.

## Signing

Built binaries are signed via SignPath for public GitHub repos.

## Known issues

None reported yet. This is the initial release.
