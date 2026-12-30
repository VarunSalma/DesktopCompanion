# External Character Asset Directory

Place independent character pack folders here (or in `%LOCALAPPDATA%\DesktopCompanion\Characters\`).
Character assets are never compiled into application binaries.

## Quick Start

- **Built-in (inside the app location):** Drop any Live2D model folder (containing `.model3.json`) into `assets\characters\` next to `DesktopCompanion.App.exe` (or into this repo folder before building so it copies automatically on build). The app creates that folder on startup and auto-discovers raw `.model3.json` folders as **`[Built-in]`** — `character.manifest.json` is optional.
- **Imported (per-user):** Open **Desktop Companion**, click **Import Model**, and pick any Live2D `.model3.json` file (for example, from your official `CubismSdkForNative-5-r.6/Samples/Resources` folder). The app safely copies the model folder to `%LOCALAPPDATA%\DesktopCompanion\Characters\` and generates `character.manifest.json` automatically.

## Manual `character.manifest.json` Template

```json
{
  "schemaVersion": 1,
  "id": "local.hiyori",
  "displayName": "Hiyori",
  "description": "Local Live2D Cubism sample model",
  "author": "Live2D Inc.",
  "version": "1.0.0",
  "tier": "free",
  "modelEntryFile": "Hiyori.model3.json",
  "defaultScale": 1.0
}
```

## Overlay Controls

- **Move cursor** over the character: smooth head, body, and eye tracking.
- **Single-click** (when stationary or locked): triggers a random action motion (`.motion3.json`).
- **Double-click**: cycles through facial expressions (`.exp3.json`) and back to neutral.
- **Drag**: repositions the companion window on the desktop.
