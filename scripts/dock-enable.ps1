# Turns the dock on (or off with -Off) in PCustom's settings file while PCustom is NOT running,
# for verification runs without clicking the settings toggle. PCustom reads it at its next start.
param([switch]$Off)
$ErrorActionPreference = 'Stop'
if (Get-Process PCustom.App -ErrorAction SilentlyContinue) { throw 'Stop PCustom first (it would overwrite the file).' }
$files = @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\settings.json' })
$files += Join-Path $env:LOCALAPPDATA 'PCustom\settings.json'
foreach ($f in $files | Where-Object { Test-Path $_ }) {
    $j = Get-Content $f -Raw | ConvertFrom-Json
    $pins = if ($j.PSObject.Properties['Dock'] -and $j.Dock) { $j.Dock.Pins } else { $null }
    $j | Add-Member -Force -NotePropertyName Dock -NotePropertyValue ([pscustomobject]@{ Enabled = -not $Off; Pins = $pins })
    $j | ConvertTo-Json -Depth 10 | Set-Content $f -Encoding utf8
    Write-Host "$f -> Dock.Enabled=$(-not $Off)"
}
