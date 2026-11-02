param([switch]$Launch)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts\pkg'
Get-Process PCustom.App -ErrorAction SilentlyContinue | Stop-Process -Force
# Killing PCustom (dock + watchdog) skips its own restore; bring the native taskbar back if it was hidden.
& (Join-Path $PSScriptRoot 'restore-taskbar.ps1')
dotnet publish (Join-Path $root 'src\PCustom.App\PCustom.App.csproj') -c Debug -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
Copy-Item (Join-Path $root 'packaging\AppxManifest.xml') $out -Force
Copy-Item (Join-Path $root 'packaging\Assets') $out -Recurse -Force
Add-AppxPackage -Register (Join-Path $out 'AppxManifest.xml') -ForceApplicationShutdown
$pfn = (Get-AppxPackage -Name PCustom).PackageFamilyName
Write-Host "Registered $pfn"
if ($Launch) { Start-Process "shell:AppsFolder\$pfn!App" }
