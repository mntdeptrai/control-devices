# control-devices (MirrorDevices)

Lightweight desktop app + local Control API + MCP server for mirroring and controlling Android phones and PDAs over USB at 60fps.

## Features
- **Windows Desktop App**: Lightweight .NET 8 WinForms app with embedded `scrcpy` 60fps OpenGL viewport, device picker, and quick navigation bar (`Back`, `Home`, `Recents`, `Power`, `Vol+`, `Vol-`, `Shot`).
- **macOS & Linux Host**: Native .NET 8 host that auto-connects the first USB Android/PDA device, launches `scrcpy`, and exposes the local Control API.
- **Local Control API (`http://127.0.0.1:17321`)**: Fast HTTP/JSON endpoints (`/status`, `/snapshot`, `/click`, `/swipe`, `/type`, `/key`, `/launch`, `/batch`, `/screenshot`) backed by a persistent `adb shell` session (~5ms per tap).
- **MCP Server (`mcp/pda-mcp.mjs`)**: Zero-dependency Node.js stdio MCP server exposing `pda_status`, `pda_snapshot`, `pda_click`, `pda_swipe`, `pda_type`, `pda_key`, `pda_launch`, `pda_batch`.

## Prerequisites
- `adb` and `scrcpy` installed on `PATH` (on Windows, you can also drop `scrcpy-win64` into `tools/scrcpy/`).
- Enable **USB Debugging** on the Android/PDA device.

## Run from Source
```bash
dotnet build -c Release
dotnet run -c Release
```

## MCP Configuration
```json
{
  "mirrordevices-pda": {
    "command": "node",
    "args": ["<path-to-repo>/mcp/pda-mcp.mjs"]
  }
}
```

## Release Builds
Pushing a version tag (`v*`, e.g. `v1.0.1`) automatically builds and publishes installers + portable archives for:
- Windows (`MirrorDevices-Setup-win-x64.exe` with bundled `scrcpy` & `adb`, plus `MirrorDevices-win-x64.zip`)
- macOS Apple Silicon (`MirrorDevices-osx-arm64.dmg` + `.tar.gz`)
- macOS Intel (`MirrorDevices-osx-x64.dmg` + `.tar.gz`)
- Linux (`MirrorDevices-linux-x64.deb` + `.tar.gz`)
