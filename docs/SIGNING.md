# Code signing

Release builds of Paint 3D Sticker Loader are signed with [SignPath](https://signpath.io/). SignPath is the chosen method because the free plan covers public GitHub repositories.

Signing happens in the GitHub Actions workflow `.github/workflows/sign-release.yml`. The certificate stays with SignPath. This project does not buy a local code-signing certificate and does not check a private key into the repository.

The workflow signs `Paint3DStickerLoader.Watcher.exe` first, rebuilds the Inno Setup installer from that signed watcher, then signs `installer\3D-Sticker-Autoloader-Setup.exe`. The installer that lands in Program Files, and the watcher it registers at login, should be those signed artifacts. Unsigned local builds are for development only.

## Required GitHub settings

The workflow reads these values. They are not in the repository yet.

- Secret `SIGNPATH_API_TOKEN`
- Variable `SIGNPATH_ORGANIZATION_ID`
- Variable `SIGNPATH_PROJECT_SLUG`
- Variable `SIGNPATH_SIGNING_POLICY_SLUG`
- Variable `SIGNPATH_WATCHER_ARTIFACT_CONFIGURATION_SLUG`
- Variable `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION_SLUG`

## Manual SignPath setup

1. Create a SignPath organization and add the predefined GitHub.com trusted build system.
2. Install the SignPath GitHub App and allow access to `JASYTIONLINE/r1510-paint3d-sticker-loader`.
3. Create a SignPath project linked to that repository.
4. Create one artifact configuration for the watcher exe and one for the installer exe. Each uploaded GitHub artifact is a single file, not a zip.
5. Create a signing policy that can sign both artifact configurations.
6. Create a SignPath API token with submitter permission and store it as the GitHub secret `SIGNPATH_API_TOKEN`.
7. Store the organization id, project slug, signing policy slug, and both artifact configuration slugs as the GitHub variables named above.
8. Run the **Sign release artifacts** workflow, or push the `release` tag after those values exist.
