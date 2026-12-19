# Source

The .NET solution will live in this folder. No application code yet.

The dashboard title is Paint 3D Sticker Autoloader. The window X hides it to the system tray and leaves the watcher running. Exit is the only full shutdown. Sticker data lives in `C:\Users\johnb\AppData\Local\StickerLibraries`, not under Paint 3D's LocalState folder. The dashboard lists every subfolder there, with a radio button and a PNG count. Add stickers copies PNGs into the selected folder. On first install the app opens the empty Default folder. On project open, match the Checkpoint folder name to a subfolder of the same name and create that mirror if it is missing. New Archive creates a custom-named folder before a project exists. The create-folder dialog must show: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it."
