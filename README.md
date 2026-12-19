# Paint 3D Sticker Autoloader

Paint 3D no longer keeps your custom stickers with the project you made them for. Microsoft retired the app in November 2024. An installed copy still opens, but every project shares one temporary sticker folder. Switch projects, and that folder can be emptied. The stickers disappear from the menu.

Paint 3D Sticker Autoloader keeps a separate set of stickers for each project. Come back later, and those stickers are still there. You choose which ones to add, and Paint 3D can use them again.

The one rule that makes this work: the project name and the sticker folder name have to match.

## Getting Paint 3D

You need Paint 3D for this to be useful. Microsoft removed it from the Microsoft Store on November 4, 2024, so there is no official download anymore. If it is already on your computer, keep it. Do not uninstall it expecting to get it back from Microsoft.

If you do not have it, one place people look is the blog onlinecomputertips.com. The YouTube video How to Add Microsoft Paint 3D Back to Windows 11 links to this zip file:

https://onlinecomputertips.com/wp-content/uploads/2026/04/paint3d.zip

That link is only a pointer. onlinecomputertips.com is a third-party site. It is not affiliated with, verified by, or endorsed by this project or by Microsoft. This project does not host the Paint 3D file, does not distribute it, and does not guarantee that the download is safe. You download at your own risk.

On December 18, 2026, at 11:30 PM, this project checked that zip file and it was a genuine Microsoft-signed Paint 3D AppxBundle, version 2024.2405.19017.0, with no bundled extras. That check is only for that moment. The file or page can change at any time, and this project takes no responsibility for what the site offers after that check.

## Your sticker folders

Each project gets its own sticker folder, called a vault. The vault is named after the project. A project named `kitchen-model` keeps its stickers in a vault named `kitchen-model`.

Those vaults live outside Paint 3D, so a Paint 3D save or a project switch cannot wipe them. They are stored in:

`C:\Users\johnb\AppData\Local\StickerLibraries`

A brand-new project that you have not named yet is called `Untitled`. The app can keep a vault for it, but the dashboard does not show that vault in the list.

## The watcher

The watcher stays running quietly and notices when you open a project in Paint 3D. It then makes sure that project's vault exists and updates the dashboard.

It does not add stickers for you, and it does not empty Paint 3D's sticker folder. It only gets the vault ready. You still pick the stickers.

You can turn this off from the dashboard. Closing the dashboard window does not stop the watcher. Use Exit when you want it fully stopped.

## The dashboard

The dashboard is the window from the desktop icon. It shows your vaults and gives you the controls for them.

Each row shows the vault name and how many images it holds. From that row you can copy the name, hide the vault, or delete it. The buttons at the bottom open Paint 3D, create a vault, add stickers, open the selected vault's folder, or uninstall the app.

You do not have to leave the dashboard open. Hide to tray, or the close button, puts it away and leaves the watcher running. Click the tray icon to open it again.

## Creating a vault and copying its name

You can create a vault before the Paint 3D project exists, or let the app create one when the project opens. Either way, the names must match.

**Create vault** asks for a name, makes the folder, and reminds you to use that same name in Paint 3D. **Copy vault name** copies the exact folder name so you can paste it as the project name. That saves you from a typo that would point the project at the wrong folder, or at an empty one.

## Hiding and deleting

Hide clears a vault off the dashboard and leaves the folder and its stickers on the computer. **Show hidden vaults** lets you bring hidden vaults back.

Delete removes the vault after you confirm its name. The app will not delete the vault for the project that is open in Paint 3D right now.

## Adding stickers

You add stickers from Paint 3D. This app just opens the file window in the right folder and then lets you choose.

For a named project, that folder is the project's vault. For a new unnamed project, it is your Pictures folder. If you confirm a file, the app copies that sticker into the project's vault. If you cancel, nothing is copied.

The app also keeps an eye on the stickers you add inside Paint 3D. When a new sticker image shows up there, it copies that image into the current project's vault. If Paint 3D is briefly using that folder and the app cannot watch it, the app keeps trying until it can.

On the dashboard, **Add stickers** copies image files you choose into the selected vault. **Edit vault** opens that folder so you can look through the files yourself.

## Installing

The installer puts the app on your computer, adds a desktop icon, and starts the watcher when you sign in to Windows. Windows will ask for permission to install, and again to uninstall.

Uninstall removes the app and leaves your sticker vaults in place.

## Signing

A public download is meant to be signed, so Windows can tell it came from this project. Signing is planned, but it is not turned on yet. Builds made on this computer are unsigned. The remaining setup is described in [docs/SIGNING.md](docs/SIGNING.md).

## Building it yourself

If you want to build the app from this project, you need the .NET 8 SDK. Making the installer also needs Inno Setup 6. People who install the finished app do not need either of those.

```powershell
dotnet publish src\Watcher\Paint3DStickerLoader.Watcher.csproj -c Release -r win-x64 --self-contained true -o src\Watcher\bin\Release\net8.0-windows\win-x64\publish
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" setup.iss
```

Then run `installer\3D-Sticker-Autoloader-Setup.exe`.

## License

MIT. See [LICENSE](LICENSE).
