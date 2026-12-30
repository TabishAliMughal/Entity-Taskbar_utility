# Entity Taskbar

A free, open-source (MIT) Windows 11 utility that sets the taskbar position (left, right, top, bottom), colour, transparency and icon alignment separately for every attached monitor, and exposes every taskbar, tray and Start option Windows offers as a setting you can change or restore. No DLL injection, no explorer patching. Distributed as installers and portable zips on [GitHub releases](https://github.com/TabishAliMughal/Entity-Taskbar_utility/releases) (not on the Microsoft Store). The builds are not signed yet, so Windows SmartScreen warns on first run.

Status: build 26.12.31, unsigned. The docs live in the Entity root repo (TabishAliMughal/Entity) at `Utilities/Entity-Taskbar_utility/docs/`. Clean-VM and multi-monitor verification is still open (see `docs/test-plan.md`).

Formerly "Entity Vertical Taskbar" (up to 26.12.29); installing or starting the new build carries your settings and pinned apps over.

Supports every Windows 11 release (21H2 onwards), x64 and ARM64. App id: `EntityCorporation.VerticalTaskbar`.

Stack: C# / .NET 10 LTS, WPF, Win32 interop (P/Invoke), Inno Setup installer.

## Docs
- [PRD](docs/PRD.md)
- [Requirements](docs/requirements.md)
- [Architecture](docs/architecture.md)
- [Spikes (technical unknowns with results)](docs/spikes.md)
- [Feature inventory (every option, one checkbox each)](docs/feature-inventory.md)
- [Implementation guide](docs/app.md), [test plan](docs/test-plan.md), [release process](docs/release.md), [signing options](docs/signing.md), [Store listing prep](docs/store-listing.md)
- [Release plan and build sequence](docs/roadmap.md)
- [Competitor and technical analysis](docs/competitor-analysis.md)

## Setup
Prerequisites: Windows 11, .NET 10 SDK (pinned in `global.json`), Inno Setup 6 (installer only).

```
dotnet test src/Tests -c Release
dotnet run --project src/App
dotnet publish src/App -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -o artifacts/publish-x64
ISCC /DArch=x64 /DAppVersion=26.12.31 /DSourceDir=artifacts\publish-x64 installer\EntityTaskbar.iss
```
Use `-r win-arm64` and `/DArch=arm64` for ARM64.

## Usage
Run `EntityTaskbar.exe`; it lives in the tray. Open Settings from the tray icon or by right-clicking a custom bar; drag the bar's inner edge to resize it. Changing an option applies it; values on the general taskbar page apply to every screen and a screen page overrides them for that screen ("Use global" removes the override). Reset puts one option back, "Restore my original settings" puts everything back. `--restore` restores Windows values and exits (the uninstaller uses it). A `portable.flag` beside the exe keeps data beside the exe. The bars are floating glass; if they look solid, turn on Settings > Personalisation > Colours > Transparency effects. More in `docs/app.md`.

## Licence

MIT, see [LICENSE](LICENSE). Copyright (c) 2026 Entity Corporation.
