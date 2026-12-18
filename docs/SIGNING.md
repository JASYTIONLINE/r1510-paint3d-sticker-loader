# Code signing

Release builds of Paint 3D Sticker Loader will be signed with [SignPath](https://signpath.io/). SignPath is the chosen method because the free plan covers public GitHub repositories.

Signing happens in the GitHub Actions workflow for a public repo. The certificate stays with SignPath. This project will not buy a local code-signing certificate and will not check a private key into the repository.

The installer that lands in Program Files, and the watcher it registers at login, should be the signed artifacts. Unsigned local builds are for development only.

The SignPath organization, project, and signing policy will be filled in when the GitHub repository is public and the workflow exists.
