# Builds artifacts\release\PCustomSetup.exe: a single file that installs PCustom on another PC.
#   1. publishes PCustom self-contained (the .NET runtime goes inside: nothing to download),
#   2. packs it as an MSIX and signs it with a self-signed "CN=PCustom" certificate kept in this
#      user's certificate store (created the first time; never written to the repository),
#   3. builds the setup exe carrying the package and the public certificate. The setup never asks
#      for administrator rights: it installs the package if Windows already trusts the certificate,
#      otherwise it copies the same files into the user's folder (no notification reading there).
# The package version is the manifest's; raise it (-Version) for an update to install over an older one.
# -Lite builds the edition without Claude Code and crypto (PCustomSetup-Lite.exe).
param([string]$Version, [switch]$Lite)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$release = Join-Path $root 'artifacts\release'
$setupName = if ($Lite) { 'PCustomSetup-Lite' } else { 'PCustomSetup' }
$edition = if ($Lite) { 'Lite' } else { 'Full' }
$layout = Join-Path $release 'layout'
$payload = Join-Path $root 'installer\PCustom.Setup\payload'
$kit = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Directory |
    Where-Object { Test-Path (Join-Path $_.FullName 'x64\makeappx.exe') } | Sort-Object Name | Select-Object -Last 1
if (-not $kit) { throw 'Windows SDK not found (makeappx.exe / signtool.exe)' }
$makeappx = Join-Path $kit.FullName 'x64\makeappx.exe'
$signtool = Join-Path $kit.FullName 'x64\signtool.exe'

Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $release "$setupName.exe") -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $layout, $payload | Out-Null

# 1. PCustom with its own runtime.
# The exe carries the package's version: outside the package (the per-user install) it is the only place the app can read it.
[xml]$manifest = Get-Content (Join-Path $root 'packaging\AppxManifest.xml') -Raw
if ($Version) { $manifest.Package.Identity.Version = $Version }
dotnet publish (Join-Path $root 'src\PCustom.App\PCustom.App.csproj') -c Release -r win-x64 --self-contained true -o $layout --nologo `
    -p:Edition=$edition -p:Version=$($manifest.Package.Identity.Version)
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Copy-Item (Join-Path $root 'packaging\Assets') $layout -Recurse -Force
$manifest.Save((Join-Path $layout 'AppxManifest.xml'))
$publisher = $manifest.Package.Identity.Publisher

# 2. Pack and sign (the signing certificate is the code-signing one made here for this publisher).
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Subject -eq $publisher -and $_.NotAfter -gt (Get-Date) } |
    Sort-Object NotAfter | Select-Object -Last 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -KeyUsage DigitalSignature -FriendlyName 'PCustom package signing' `
        -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(10) `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    Write-Host "Created signing certificate $($cert.Thumbprint)"
}
$msix = Join-Path $payload 'PCustom.msix'
& $makeappx pack /d $layout /p $msix /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /s My $msix | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'signtool failed' }
Export-Certificate -Cert $cert -FilePath (Join-Path $payload 'PCustom.cer') | Out-Null

# 3. The setup exe.
$setupOut = Join-Path $release 'setup'
dotnet publish (Join-Path $root 'installer\PCustom.Setup\PCustom.Setup.csproj') -c Release -o $setupOut --nologo `
    -p:AssemblyName=$setupName
if ($LASTEXITCODE -ne 0) { throw 'setup publish failed' }
Move-Item (Join-Path $setupOut "$setupName.exe") $release -Force
Remove-Item $setupOut, $layout -Recurse -Force
$exe = Get-Item (Join-Path $release "$setupName.exe")
Write-Host ("Built {0} ({1:N0} MB), package {2}" -f $exe.FullName, ($exe.Length / 1MB), $manifest.Package.Identity.Version)
