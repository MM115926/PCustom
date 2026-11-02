# Drives the dock without touching the cursor: creates (or removes) a flag file the app polls.
#   dock-dryrun   persistent: hide nothing, log what would be hidden (read when the dock starts)
#   dock-show     one-shot: hold the dock revealed       dock-hide   one-shot: release it
#   dock-overflow one-shot: toggle the tray overflow row dock-start  one-shot: open Start
#   dock-dump     one-shot: log items and tray counts (no titles)
param([Parameter(Mandatory)][string]$Flag, [switch]$Remove)
$ErrorActionPreference = 'Stop'
$dirs = @(Join-Path $env:LOCALAPPDATA 'PCustom\debug')
$dirs += Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\debug' }
foreach ($d in $dirs) {
    $f = Join-Path $d $Flag
    if ($Remove) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
    else { New-Item -ItemType Directory -Force $d | Out-Null; Set-Content -Path $f -Value '' }
}
Write-Host "$(if ($Remove) { 'removed' } else { 'set' }) $Flag in $($dirs.Count) location(s)"
