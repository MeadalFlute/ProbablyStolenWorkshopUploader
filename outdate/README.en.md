[中文](README.md) | [EN](README.en.md)

# Probably Stolen Workshop Uploader

> **Status: discontinued and unusable since 2026-10-31.**
>
> Game update 1.0.0.6 (“Modding Security Update”) classifies mods that call Workshop write APIs
> (`CreateItem`, `StartItemUpdate`, `SetItem*`, `SubmitItemUpdate`) as `workshop-publish` hard flags:
> the scanner refuses to load them and `ModSteamGuard` blocks those calls at runtime. This mod can no
> longer be loaded, and it cannot publish or update Workshop items.

- Last version: 0.5.3
- Author: 米德
- License: [AGPL-3.0](LICENSE)
- Based on and adapted from BAKAOLC's
  [STS2-WorkshopUploaderMod](https://github.com/BAKAOLC/STS2-WorkshopUploaderMod) (AGPL-3.0).
  The original targets Slay the Spire 2; this project reimplements it for Probably Stolen's
  Unity / IMod stack.

## Maintaining the Workshop item now

In-game publishing no longer works. Use Valve's official **SteamCMD** outside the game; the full
template and steps are in [docs/STEAMCMD.md](docs/STEAMCMD.md). In short:

1. Prepare a content folder with `manifest.xml`, DLLs, etc. at its root.
2. Write `workshop.vdf` with `appid 4348910`, `publishedfileid` (0 for a new item), `contentfolder`,
   `previewfile`, title, description and tags.
3. Run `steamcmd +login <account> +workshop_build_item workshop.vdf +quit`; type the password and
   Steam Guard code into the SteamCMD console.

Do not use builds that claim to bypass the game's security checks.

## Repository

- `src/ProbablyStolenWorkshopUploader/`: mod source (netstandard2.1)
- `tests/`: offline tests
- `docs/`: historical guide, Workshop copy, SteamCMD guide
- `scripts/`: packaging, deployment, icon generation

Build (requires the game's `Managed` folder):

```powershell
dotnet build src\ProbablyStolenWorkshopUploader\ProbablyStolenWorkshopUploader.csproj -c Release
```

The historical usage guide is [docs/WORKSHOP-GUIDE.zh-CN.md](docs/WORKSHOP-GUIDE.zh-CN.md) (Chinese).

## Third parties and license

Source code is [AGPL-3.0](LICENSE). Third-party notices (CodeKicker.BBCode, Lucide/Feather, …) are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The game, Unity and Steamworks.NET come from the
player's own installation and are not redistributed here.
