# SuperTray

Modern minimal Windows 11 system tray icon manager built with WinUI 3 and C# (.NET 10 LTS).

## Direct Downloads (Latest Release)

| Package | Architecture | Size | Notes |
| --- | --- | --- | --- |
| [**SuperTray-MSIX-x64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-MSIX-x64.zip) | Windows 11 x64 | ~11.5 MB | **Recommended** — slim MSIX + `install-msix.cmd` (auto-installs missing runtimes) |
| [**SuperTray-MSIX-ARM64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-MSIX-ARM64.zip) | Windows 11 ARM64 | ~11.5 MB | Slim MSIX + `install-msix.cmd` (auto-installs missing runtimes) |
| [**SuperTray-Portable-x64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-Portable-x64.zip) | Windows 11 x64 | ~86 MB | Self-contained — extract & run `SuperTray.exe` with no install |
| [**SuperTray-Portable-ARM64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-Portable-ARM64.zip) | Windows 11 ARM64 | ~83 MB | Self-contained — extract & run `SuperTray.exe` with no install |

Browse release notes on the [**Latest Release**](https://github.com/jamesbuckley-source/SuperTray/releases/latest) page or verify integrity with [**SHA256SUMS.txt**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SHA256SUMS.txt).

## Features

- **Clean WinUI 3 interface** designed for Windows 11 (x64 & ARM64).
- **Direct system tray visibility management** for `NotifyIconSettings` (promote/show or hide tray icons without hunting through Windows Settings).
- **Optional Startup integration** via Windows `StartupTask` (`SuperTrayStartupTask`, disabled by default).
- **Available as both an MSIX package and a self-contained Portable ZIP**.
- **Built-in GitHub Releases auto-updater** with daily checks, SHA-256 checksum verification, and one-click update support for both MSIX and Portable installs.

---

## Auto-Updates

- SuperTray checks **GitHub Releases** automatically once a day (and can also be triggered manually from **Settings** or the **tray menu**).
- Downloaded packages are verified against the release's `SHA256SUMS.txt` checksums before applying updates.
- Updates are supported for both **MSIX** (via `install-msix.ps1 -LaunchAfterInstall`) and **Portable** installations.
- Pushing a `v*` tag (e.g., `v1.1.0`) triggers the GitHub Actions workflow to build `x64` and `ARM64` MSIX/Portable ZIPs, generate `SHA256SUMS.txt`, and automatically publish a new GitHub Release.

---

## Installation

Download the **MSIX** or **Portable** build for your architecture (`x64` or `ARM64`) from the [Direct Downloads](#direct-downloads-latest-release) table above or the [Latest Release](https://github.com/jamesbuckley-source/SuperTray/releases/latest) page.

### Option 1: Slim MSIX Package (Recommended, ~11.5 MB)

1. Download [**SuperTray-MSIX-x64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-MSIX-x64.zip) (or [**ARM64**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-MSIX-ARM64.zip)) and extract it.
2. Double-click **`install-msix.cmd`** (or run `powershell -ExecutionPolicy Bypass -File .\install-msix.ps1`).
3. The installer automatically checks for **.NET 10 Runtime** and **Windows App Runtime 1.8**, installing either only if missing on your PC, trusts the signing certificate (`SuperTray.cer`), and installs the MSIX via `Add-AppxPackage`.
4. Launch **SuperTray** from the Start menu.

> **Why `install-msix.cmd` / `install-msix.ps1`?**  
> SuperTray declares the scoped `unvirtualizedResources` capability so it can write directly to the real Windows tray registry key (`HKCU\Control Panel\NotifyIconSettings`). Windows requires trusting the signing certificate and installing via `Add-AppxPackage` for sideloaded packages with this capability.

### Option 2: Portable Unpackaged ZIP

1. Download [**SuperTray-Portable-x64.zip**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-Portable-x64.zip) (or [**ARM64**](https://github.com/jamesbuckley-source/SuperTray/releases/latest/download/SuperTray-Portable-ARM64.zip)) and extract it to any folder.
2. Run **`SuperTray.exe`** directly — no installation, certificate trust, or .NET / Windows App SDK runtime pre-install required (`WindowsAppSDKSelfContained=true` and `SelfContained=true`).

---

## How `NotifyIconSettings` & Scoped `unvirtualizedResources` Work

Windows 11 stores per-application system tray icon promotion/visibility state in the user registry under:

```text
HKEY_CURRENT_USER\Control Panel\NotifyIconSettings
```

By default, MSIX-packaged desktop apps receive a **virtualized** per-app copy of `HKCU` writes, meaning changes made inside the package would not be visible to Explorer (`explorer.exe`) or persist outside the container.

SuperTray's [`Package.appxmanifest`](src/SuperTray/Package.appxmanifest) opts out **only** that key using Windows 11 flexible virtualization:

```xml
<virtualization:RegistryWriteVirtualization>
  <virtualization:ExcludedKeys>
    <virtualization:ExcludedKey>HKEY_CURRENT_USER\Control Panel\NotifyIconSettings</virtualization:ExcludedKey>
  </virtualization:ExcludedKeys>
</virtualization:RegistryWriteVirtualization>
```

paired with `<rescap:Capability Name="unvirtualizedResources" />`. All other app state stays cleanly isolated inside the MSIX container.

---

## Building Locally

### Prerequisites

- Windows 11 (or Windows 10 22H2+)
- [.NET 10 SDK (LTS)](https://dotnet.microsoft.com/download/dotnet/10.0) (`10.0.x`)
- [Visual Studio 2022 / 2026](https://visualstudio.microsoft.com/) with:
  - **.NET desktop development** workload
  - **Windows App SDK C# templates** / Windows 11 SDK (`10.0.22621.0` / `10.0.26100.0`)

### Run Unit Tests

```bash
dotnet test tests/SuperTray.Tests/SuperTray.Tests.csproj -c Release
```

### Build MSIX Package (x64 or ARM64)

Open `SuperTray.sln` in Visual Studio 2022, choose `Release | x64` (or `Release | ARM64`), or build via MSBuild from a Developer PowerShell:

```powershell
msbuild src/SuperTray/SuperTray.csproj `
  /t:Restore,Build `
  /p:Configuration=Release `
  /p:Platform=x64 `
  /p:GenerateAppxPackageOnBuild=true `
  /p:UapAppxPackageBuildMode=SideloadOnly
```

### Build Portable Unpackaged App

```powershell
dotnet publish src/SuperTray/SuperTray.csproj `
  -c Release `
  -r win-x64 `
  -p:Platform=x64 `
  -p:WindowsPackageType=None `
  -p:WindowsAppSDKSelfContained=true `
  -p:SelfContained=true `
  -o artifacts/SuperTray-Portable-x64
```
