# Source

The .NET solution will live in this folder. No application code yet.

Sticker data lives in `C:\Users\johnb\AppData\Local\StickerLibraries`, not under Paint 3D's LocalState folder. On first install the app opens the empty Default folder. On project open, match the Checkpoint folder name to a subfolder of the same name and create that mirror if it is missing. There is no project pick, no Ctrl+L step, and no project-to-archive map file. New Archive creates a custom-named folder, such as PoE 1 or PoE 2, before a project exists. The create-folder dialog must show: "Be sure to create your 3D project using the name of this folder archive, or when you open a new project, the auto loader will create a new folder with no stickers in it."
