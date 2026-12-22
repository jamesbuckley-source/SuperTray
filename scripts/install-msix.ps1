<#
.SYNOPSIS
    1-click installer for the slim SuperTray MSIX package with automatic dependency detection.

.DESCRIPTION
    1. Checks for .NET 10 Runtime and Windows App Runtime 1.8 on the host PC,
       automatically downloading and installing any missing runtime.
    2. Imports the SuperTray signing certificate (if present and not yet trusted) into
       Cert:\LocalMachine\TrustedPeople.
    3. Installs the slim MSIX package using Add-AppxPackage (retrying after updating
       Windows App Runtime 1.8 if an older 1.8 framework build was installed).

    Why Add-AppxPackage is used:
    SuperTray declares the scoped `unvirtualizedResources` restricted capability in
    Package.appxmanifest so it can write directly to:
        HKEY_CURRENT_USER\Control Panel\NotifyIconSettings
    instead of an isolated per-app virtual registry hive. Sideloading a package with
    this capability requires trusting its signing certificate and installing via
    Add-AppxPackage.
#>

[CmdletBinding()]
param(
    [switch]$LaunchAfterInstall
)

$ErrorActionPreference = 'Stop'

Write-Host "=== SuperTray MSIX Installer ===" -ForegroundColor Cyan

$msix = Get-ChildItem -Path $PSScriptRoot -Filter '*.msix' -File | Select-Object -First 1
if (-not $msix) {
    Write-Error "No .msix package found in '$PSScriptRoot'. Make sure install-msix.ps1 is in the same folder as the .msix file."
}

# Detect package target architecture (arm64 vs x64)
if ($msix.Name -match '(?i)arm64') {
    $targetArch = 'arm64'
    $appxArch = 'Arm64'
}
else {
    $targetArch = 'x64'
    $appxArch = 'X64'
}

Write-Host "Package : $($msix.Name) ($targetArch)"

function Test-DotNet10Installed {
    $sharedDir = Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.NETCore.App'
    if (Test-Path $sharedDir) {
        $match = Get-ChildItem -Path $sharedDir -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -like '10.*' } |
            Select-Object -First 1
        if ($match) {
            return $true
        }
    }

    $dotnetCmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue
    if ($dotnetCmd) {
        try {
            $runtimes = & dotnet --list-runtimes 2>$null
            if ($runtimes -match 'Microsoft\.NETCore\.App\s+10\.') {
                return $true
            }
        }
        catch {
            # Ignore fallback probe errors.
        }
    }

    return $false
}

function Install-DotNet10Runtime {
    param([string]$Arch)

    Write-Host "Installing .NET 10 Desktop Runtime ($Arch)..." -ForegroundColor Yellow

    $winget = Get-Command 'winget' -ErrorAction SilentlyContinue
    if ($winget) {
        Write-Host "Running winget install Microsoft.DotNet.DesktopRuntime.10..." -ForegroundColor DarkGray
        & winget install --id Microsoft.DotNet.DesktopRuntime.10 --exact --architecture $Arch --accept-source-agreements --accept-package-agreements --silent
        if ($LASTEXITCODE -eq 0 -and (Test-DotNet10Installed)) {
            Write-Host ".NET 10 Desktop Runtime installed via winget." -ForegroundColor Green
            return
        }
        Write-Warning "winget did not complete .NET 10 installation (exit code $LASTEXITCODE). Falling back to direct Microsoft installer..."
    }

    $url = "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-$Arch.exe"
    $tempInstaller = Join-Path $env:TEMP "SuperTray-dotnet10-runtime-$Arch.exe"

    try {
        Write-Host "Downloading $url ..." -ForegroundColor DarkGray
        Invoke-WebRequest -Uri $url -OutFile $tempInstaller -UseBasicParsing

        Write-Host "Running .NET 10 Desktop Runtime installer (approve UAC if prompted)..." -ForegroundColor Yellow
        $proc = Start-Process -FilePath $tempInstaller -ArgumentList @('/install', '/quiet', '/norestart') -Verb RunAs -Wait -PassThru
        if ($proc.ExitCode -ne 0 -and $proc.ExitCode -ne 3010) {
            throw ".NET 10 Desktop Runtime installer exited with code $($proc.ExitCode)."
        }

        Write-Host ".NET 10 Desktop Runtime installed successfully." -ForegroundColor Green
    }
    finally {
        Remove-Item -Path $tempInstaller -Force -ErrorAction SilentlyContinue
    }
}

function Test-WinAppRuntime18Installed {
    param([string]$ExpectedAppxArch)

    $pkg = Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.1.8' -ErrorAction SilentlyContinue |
        Where-Object { $_.Architecture -eq $ExpectedAppxArch } |
        Select-Object -First 1

    return ($null -ne $pkg)
}

function Install-WinAppRuntime18 {
    param([string]$Arch)

    Write-Host "Installing Windows App Runtime 1.8 ($Arch)..." -ForegroundColor Yellow

    $url = "https://aka.ms/windowsappsdk/1.8/1.8.260804001/windowsappruntimeinstall-$Arch.exe"
    $tempInstaller = Join-Path $env:TEMP "SuperTray-WindowsAppRuntime18-$Arch.exe"

    try {
        Write-Host "Downloading $url ..." -ForegroundColor DarkGray
        Invoke-WebRequest -Uri $url -OutFile $tempInstaller -UseBasicParsing

        Write-Host "Running Windows App Runtime 1.8 installer (approve UAC if prompted)..." -ForegroundColor Yellow
        $proc = Start-Process -FilePath $tempInstaller -ArgumentList @('--quiet', '--force') -Verb RunAs -Wait -PassThru
        if ($proc.ExitCode -eq 0) {
            Write-Host "Windows App Runtime 1.8 installed successfully." -ForegroundColor Green
            return
        }

        Write-Warning "Direct Windows App Runtime installer exited with code $($proc.ExitCode). Trying winget fallback..."
    }
    catch {
        Write-Warning "Direct download/install failed ($($_.Exception.Message)). Trying winget fallback..."
    }
    finally {
        Remove-Item -Path $tempInstaller -Force -ErrorAction SilentlyContinue
    }

    $winget = Get-Command 'winget' -ErrorAction SilentlyContinue
    if ($winget) {
        & winget install --id Microsoft.WindowsAppRuntime.1.8 --exact --accept-source-agreements --accept-package-agreements
        if ($LASTEXITCODE -eq 0) {
            Write-Host "Windows App Runtime 1.8 installed via winget." -ForegroundColor Green
            return
        }
    }

    throw "Failed to install Windows App Runtime 1.8 ($Arch). Please install it from https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/downloads and re-run this script."
}

# 1. Ensure .NET 10 Runtime is present
Write-Host ""
Write-Host "[1/3] Checking runtime dependencies..." -ForegroundColor Cyan

if (Test-DotNet10Installed) {
    Write-Host "  [OK] .NET 10 Runtime detected." -ForegroundColor Green
}
else {
    Write-Host "  [Missing] .NET 10 Runtime not found." -ForegroundColor Yellow
    Install-DotNet10Runtime -Arch $targetArch
}

# 2. Ensure Windows App Runtime 1.8 is present
if (Test-WinAppRuntime18Installed -ExpectedAppxArch $appxArch) {
    Write-Host "  [OK] Windows App Runtime 1.8 ($appxArch) detected." -ForegroundColor Green
}
else {
    Write-Host "  [Missing] Windows App Runtime 1.8 ($appxArch) not found." -ForegroundColor Yellow
    Install-WinAppRuntime18 -Arch $targetArch
}

# 3. Trust signing certificate if needed
Write-Host ""
Write-Host "[2/3] Checking signing certificate..." -ForegroundColor Cyan

$cer = Get-ChildItem -Path $PSScriptRoot -Filter '*.cer' -File | Select-Object -First 1
if ($cer) {
    Write-Host "  Cert : $($cer.Name)"

    $certObj = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer.FullName)
    $thumbprint = $certObj.Thumbprint
    $trustedStore = 'Cert:\LocalMachine\TrustedPeople'

    $alreadyTrusted = Get-ChildItem -Path $trustedStore -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $thumbprint }

    if ($alreadyTrusted) {
        Write-Host "  [OK] Certificate ($thumbprint) is already trusted." -ForegroundColor Green
    }
    else {
        $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
        $isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

        if ($isAdmin) {
            Write-Host "  Importing certificate into $trustedStore..." -ForegroundColor Yellow
            Import-Certificate -FilePath $cer.FullName -CertStoreLocation $trustedStore | Out-Null
        }
        else {
            Write-Host "  Administrator permission is required once to trust the signing certificate." -ForegroundColor Yellow
            Write-Host "  Accept the UAC prompt to continue..." -ForegroundColor Yellow

            $escapedCer = $cer.FullName.Replace("'", "''")
            $elevatedCmd = "Import-Certificate -FilePath '$escapedCer' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null"

            try {
                $proc = Start-Process -FilePath 'powershell.exe' `
                    -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $elevatedCmd) `
                    -Verb RunAs `
                    -Wait `
                    -PassThru

                if ($proc.ExitCode -ne 0) {
                    throw "Certificate import exited with code $($proc.ExitCode)."
                }
            }
            catch {
                Write-Error ("Failed to import signing certificate into Cert:\LocalMachine\TrustedPeople. " +
                    "Re-run this script in an Administrator PowerShell prompt, or run:`n" +
                    "  Import-Certificate -FilePath `"$($cer.FullName)`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople`n" +
                    "Details: $_")
            }
        }

        Write-Host "  [OK] Certificate trusted successfully." -ForegroundColor Green
    }
}
else {
    Write-Warning "No .cer certificate file found in '$PSScriptRoot'. Assuming the package signer is already trusted."
}

# 4. Install MSIX via Add-AppxPackage (auto-updating Windows App Runtime 1.8 if a newer minor revision is required)
Write-Host ""
Write-Host "[3/3] Installing $($msix.Name) via Add-AppxPackage..." -ForegroundColor Cyan

try {
    Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown
}
catch {
    $msg = $_.Exception.Message
    if ($msg -match 'WindowsAppRuntime\.1\.8' -or $msg -match '0x80073CF3') {
        Write-Warning "An updated Windows App Runtime 1.8 build is required by this package. Updating automatically and retrying..."
        Install-WinAppRuntime18 -Arch $targetArch
        Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown
    }
    else {
        throw
    }
}

Write-Host ""
Write-Host "SuperTray has been installed successfully!" -ForegroundColor Green
Write-Host "You can launch SuperTray from the Windows Start menu." -ForegroundColor White

if ($LaunchAfterInstall) {
    try {
        $pkg = Get-AppxPackage -Name 'SuperTray.App' | Select-Object -First 1
        if ($pkg -and $pkg.PackageFamilyName) {
            Write-Host "Launching SuperTray..." -ForegroundColor Cyan
            Start-Process explorer.exe "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
        }
        else {
            Write-Warning "Installed package 'SuperTray.App' was not found for relaunch."
        }
    }
    catch {
        Write-Warning "Failed to relaunch SuperTray automatically: $($_.Exception.Message)"
    }
}
