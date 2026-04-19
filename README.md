# Clipcat Windows

Receive photos from Clipcat Android directly into your Windows clipboard, save folder, or preview editor.

## Table of Contents
- [Features](#features)
- [Basic Usage](#basic-usage)
- [Installation](#installation)
- [Uninstall](#uninstall)
- [Troubleshooting](#troubleshooting)
- [Privacy and Security](#privacy-and-security)
- [Works With](#works-with)
- [Developer Setup](#developer-setup)
- [Packaging](#packaging)
- [GitHub Actions Releases](#github-actions-releases)
- [Settings](#settings)
- [Firewall](#firewall)

## Features
- Tray-first app flow (no forced main window)
- QR-based pairing with Android app
- Configurable listening port
- Copy to clipboard, save to folder, and preview editor flow
- AES-GCM encrypted payload handling
- Optional launch-at-startup support

## Basic Usage
1. Start Clipcat (it lives in the system tray).
2. Click **Show Pairing QR**.
3. On Android, scan the QR in Clipcat.
4. Receive images; configure behavior under **Settings**.

## Installation

### Option 1: GitHub Releases
1. Download latest Windows release from:

   https://github.com/clipcat-app/clipcat-windows/releases
2. Run the provided executable/package.
3. Launch Clipcat and pair with Android.

### Option 2: Manual build
1. Install .NET 8 SDK.
2. Build from project folder:

```powershell
dotnet build Clipcat.csproj
```

3. Run app:

```powershell
dotnet run
```

## Uninstall

### Standard uninstall
- Remove Clipcat from Apps & Features (or via installer uninstaller).
- During uninstall, choose whether to keep or clear Clipcat app data when prompted.

### Full cleanup (settings + pairing)
1. If app data was kept during uninstall, delete:

   %APPDATA%\Clipcat
2. Optional: remove startup entry if still present:

   Task Manager -> Startup apps -> disable Clipcat

## Troubleshooting
- Android cannot connect: ensure both devices are on same local network and re-scan pairing QR.
- Port conflict: change listening port in settings.
- No image saved: verify save folder path permissions.
- Firewall blocking: allow app/private network or use firewall helper script.

## Privacy and Security
- Data transfer is local-network only.
- Payloads are encrypted with AES-GCM.
- Pairing identity is stored per-user in protected local storage.

## Works With
- Android sender:
  https://github.com/clipcat-app/clipcat-android

Compatibility note:
- Keep Android and Windows apps on recent releases to reduce protocol mismatch risk.

## Developer Setup
1. Install .NET 8 SDK.
2. Restore/build:

```powershell
dotnet restore
dotnet build Clipcat.csproj
```

3. Run:

```powershell
dotnet run
```

The solution file is at the repo root: `Clipcat.sln`.

## Packaging

### Portable package (zip)
```powershell
.\scripts\Build-WindowsPortable.ps1 -Version 1.0.0
```

Output:
- `artifacts/portable/Clipcat-win-x64-portable-1.0.0.zip`

### Installer package (Inno Setup)
```powershell
.\scripts\Build-WindowsInstaller.ps1 -Version 1.0.0
```

Output:
- `artifacts/installer/Clipcat-win-x64-setup-1.0.0.exe`

Installer behavior:
- Standard wizard installer (users can choose install directory).
- Uninstall asks whether to remove `%APPDATA%\Clipcat` app data.

## GitHub Actions Releases

Workflow file:
- `.github/workflows/windows-release.yml`

Behavior:
- Runs on tags like `v1.0.0` and on manual dispatch.
- Builds both portable zip and installer exe.
- Uploads artifacts and publishes them to the GitHub Release for the tag.

Suggested release flow:
1. Create and push tag:

   - `git tag v1.0.0`
   - `git push origin v1.0.0`
2. GitHub Actions builds packages automatically.
3. Release assets appear under the corresponding GitHub Release.

## Settings
- Settings file location: %APPDATA%\Clipcat\settings.json
- Includes receive behavior, theme, listening port, startup preference, and save folder

## Firewall
Use scripts/Add-FirewallRule.ps1 in an elevated PowerShell session if needed.
