# Paint 3D Sticker Autoloader

Paint 3D Sticker Autoloader puts your custom sticker PNGs back into Paint 3D's sticker menu for the project you have open. When a project opens, the watcher matches that project's Checkpoint folder name to a folder of the same name under `C:\Users\johnb\AppData\Local\StickerLibraries`, creates the folder if it is missing, and loads the PNGs from it. The dashboard lists every sticker archive and its PNG count, copies PNGs into the selected archive, and turns run-at-startup on or off. Saving a project with Save As copies the shared Textures folder into an archive named after the project, outside Paint 3D's Checkpoint folders.

## Features

- On project open, matches the Checkpoint folder name, such as `Checkpoint (14)`, to a subfolder of the same name in StickerLibraries, and creates that folder when it is missing
- Loads that folder's PNGs into the sticker menu, announces how many there are, then adds all of them or only the ones you Control-click
- Save As copies the shared Textures folder into a project-named archive outside the Checkpoint folder. A normal save does not
- Dashboard from the desktop icon: folder inventory with one radio selection and a PNG count per folder, New Archive, Add stickers (copies PNGs into the selected folder), a Running status, the Paint 3D Sticker Autoloader toggle with Run at startup, About v0.1.0, and Exit
- The window X hides the dashboard to the system tray and leaves the watcher running. Click the tray icon to open it again. Exit is the only full shutdown: it warns you, and OK stops the watcher with no tray icon left behind
- New Archive creates an empty custom-named folder before a Paint 3D project exists. The create-folder dialog says: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it."
- First install opens the empty Default folder at `C:\Users\johnb\AppData\Local\StickerLibraries\Default`

The full specification is in [docs/PLAN.md](docs/PLAN.md).

## Requirements

- Windows 10 or Windows 11
- Paint 3D. Microsoft retired it in November 2024 and removed it from the Microsoft Store. An already installed copy still runs
- .NET 8 runtime, bundled self-contained with the app. The build machine needs the .NET 8 SDK. The installed app does not

## Install

Run `Paint-3D-Sticker-Autoloader_0.1.0.exe`.

Windows shows a User Account Control prompt during installation and a second prompt during uninstallation. Choose Yes on each prompt so setup can continue.

- Installs the program to `C:\Program Files\Paint 3D Sticker Autoloader`
- Creates the Windows startup entry for the watcher
- Places the desktop icon
- Registers in Add/Remove Programs, and uninstall removes the program, the startup entry, and the desktop icon

Sticker archives, the toggle, and Save As backups stay in `C:\Users\johnb\AppData\Local\StickerLibraries`. Uninstall leaves that folder in place. When the installer finishes, it opens the app directly to the Default folder.

## Build

On a machine with the .NET 8 SDK:

```powershell
dotnet build src\Paint3DStickerLoader.sln
```

## Code signing

Release builds for the public GitHub repository are signed with [SignPath](https://signpath.io/). See [docs/SIGNING.md](docs/SIGNING.md).

## Donate

[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://github.com/sponsors/JASYTIONLINE)

Support this project through [GitHub Sponsors](https://github.com/sponsors/JASYTIONLINE).
