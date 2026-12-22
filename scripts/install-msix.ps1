<#
.SYNOPSIS
    1-click installer for the SuperTray MSIX package.

.DESCRIPTION
    Installs the SuperTray signing certificate (if present and not yet trusted) into
    Cert:\LocalMachine\TrustedPeople, then installs the MSIX package using Add-AppxPackage.

    Why Add-AppxPackage is used:
    SuperTray declares the scoped `unvirtualizedResources` restricted capability in
    Package.appxmanifest so it can write directly to:
        HKEY_CURRENT_USER\Control Panel\NotifyIconSettings
    instead of an isolated per-app virtual registry hive. Sideloading a package with
    this capability requires trusting its signing certificate and installing via
    Add-AppxPackage.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

Write-Host "=== SuperTray MSIX Installer ===" -ForegroundColor Cyan

$msix = Get-ChildItem -Path $PSScriptRoot -Filter '*.msix' -File | Select-Object -First 1
if (-not $msix) {
    Write-Error "No .msix package found in '$PSScriptRoot'. Make sure install-msix.ps1 is in the same folder as the .msix file."
}

Write-Host "Package : $($msix.Name)"

$cer = Get-ChildItem -Path $PSScriptRoot -Filter '*.cer' -File | Select-Object -First 1
if ($cer) {
    Write-Host "Cert    : $($cer.Name)"

    $certObj = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer.FullName)
    $thumbprint = $certObj.Thumbprint
    $trustedStore = 'Cert:\LocalMachine\TrustedPeople'

    $alreadyTrusted = Get-ChildItem -Path $trustedStore -ErrorAction SilentlyContinue |
        Where-Object { $_.Thumbprint -eq $thumbprint }

    if ($alreadyTrusted) {
        Write-Host "Certificate ($thumbprint) is already trusted in $trustedStore." -ForegroundColor DarkGray
    }
    else {
        $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
        $isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

        if ($isAdmin) {
            Write-Host "Importing certificate into $trustedStore..." -ForegroundColor Yellow
            Import-Certificate -FilePath $cer.FullName -CertStoreLocation $trustedStore | Out-Null
        }
        else {
            Write-Host "Administrator permission is required once to trust the signing certificate in $trustedStore." -ForegroundColor Yellow
            Write-Host "Accept the UAC prompt to continue..." -ForegroundColor Yellow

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

        Write-Host "Certificate trusted successfully." -ForegroundColor Green
    }
}
else {
    Write-Warning "No .cer certificate file found in '$PSScriptRoot'. Assuming the package signer is already trusted."
}

# Install via Add-AppxPackage so scoped unvirtualizedResources (HKCU\Control Panel\NotifyIconSettings) is honored
Write-Host "Installing $($msix.Name) via Add-AppxPackage..." -ForegroundColor Cyan
Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown

Write-Host ""
Write-Host "SuperTray has been installed successfully!" -ForegroundColor Green
Write-Host "You can launch SuperTray from the Windows Start menu." -ForegroundColor White
