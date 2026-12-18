# Paint 3D Sticker Loader

Paint 3D Sticker Loader puts custom sticker PNGs back into Paint 3D's sticker menu for the project you have open. Archives start as PoE 2 and PoE 1, and you can add your own. A watcher starts when Windows logs in, and when a Paint 3D project opens it can load that project's archive. A desktop control panel turns that behavior on or off, lists projects that already have stickers loaded, and creates new archives. Saving a project with Save As copies the shared Textures folder into an archive named after the project, outside Paint 3D's Checkpoint folders.

## Features

- Loads sticker PNGs into Paint 3D's custom sticker menu for the current session
- PoE 2, PoE 1, and custom archives created from the control panel
- Starts the load flow only when a project is opened, and only while the toggle is on
- Watcher installed with the app so it starts at login and watches `Projects.json`
- Control panel with an on/off switch, a running status line, the loaded-projects list, and New Archive
- Save As backup of the shared Textures folder into a project-named archive
- Spoken count of stickers, then add all or Control-click a selection

## Requirements

- Windows 10 or Windows 11
- Paint 3D from the Microsoft Store (`Microsoft.MSPaint`)

## Donate

[![Sponsor on GitHub](https://img.shields.io/badge/Sponsor-GitHub-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://github.com/sponsors/JASYTIONLINE)

Support this project through [GitHub Sponsors](https://github.com/sponsors/JASYTIONLINE).

## Build / Install

Build and installer steps will be added when the application is implemented. The installed app is planned for Program Files. Sticker libraries and watcher settings stay in AppData. See [docs/PLAN.md](docs/PLAN.md). Code signing will use SignPath; see [docs/SIGNING.md](docs/SIGNING.md).
