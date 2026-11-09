# Drives the dock without touching the cursor: creates (or removes) a flag file the app polls.
#   dock-dryrun   persistent: hide nothing, log what would be hidden (read when the dock starts)
#   dock-show     one-shot: hold the dock revealed       dock-hide   one-shot: release it
#   dock-overflow one-shot: toggle the tray overflow row dock-start  one-shot: open Start
#   dock-dump     one-shot: log items and tray counts (no titles)
#   dock-preview  one-shot: window previews of the first running app   dock-preview-hide  one-shot: hide them
#   dock-preview-group  one-shot: previews of the first app with windows laid out together   dock-group-pick  one-shot: bring that set back
#   dock-test-preview, dock-test-press, dock-test-menu, dock-test-menu-close, dock-test-click-card|close|right|middle|reveal, dock-test-endtask  one-shot: act only on windows titled PCustomTest
#   dock-restart  one-shot: stop and start the dock inside the running process (settings off/on)
#   info-forecast, info-ping  one-shot: show the info panel's forecast or ping card   info-detail-hide  one-shot: hide it
#   desk-preview-<boxId>  one-shot: preview a box's second file (with desk-preview-next-<boxId>: its third)   desk-preview-hide-<boxId>  one-shot: hide it
#   launcher-tasks, launcher-tasks-open, launcher-music  one-shot: open the launcher menu on that category   launcher-hide  one-shot: close it
#   search-spo, search-configuracion, search-calc (2+3*4), search-notas  one-shot: open the search box with that text   search-snap  one-shot: render it to logs/snap-search.png
#   settings-reimport   import the current settings again (PCustom restarts)
#   desk-menu-<id> / desk-folder-menu-<id> / desk-menu-snap-<id> / desk-menu-close-<id> / desk-fold-<id>
#   desk-list-<id> (icons/list view) / desk-rename-<id> + desk-rename-cancel-<id> (inline rename, no change) / desk-rules-<id>
#   desk-toggle (hide or show icons, boxes, notes) / desk-new-note / desk-icons-state
#   note-snap-<id> / note-menu-<id> / note-menu-snap-<id> / note-menu-close-<id> / note-delete-<id> (only an empty note)
#   rates-offline (next rate check acts as offline)
#   search-km, search-usd, search-bgn, search-apagar, search-descargas, search-vacio (history)
param([Parameter(Mandatory)][string]$Flag, [switch]$Remove, [switch]$Unpackaged)
$ErrorActionPreference = 'Stop'
$plain = Join-Path $env:LOCALAPPDATA 'PCustom\debug'
$packaged = @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter 'PCustom_*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'LocalCache\Local\PCustom\debug' })
# The packaged app also reads the unredirected folder once its redirected copy is gone, so a flag set in
# both places would fire twice (a toggle like dock-overflow would cancel itself). Set it in one place:
# the package folder when the package is installed, else (or with -Unpackaged) the plain folder.
# -Remove clears every location.
$dirs = if ($Remove) { @($plain) + $packaged } elseif ($Unpackaged -or $packaged.Count -eq 0) { @($plain) } else { $packaged }
foreach ($d in $dirs) {
    $f = Join-Path $d $Flag
    if ($Remove) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
    else { New-Item -ItemType Directory -Force $d | Out-Null; Set-Content -Path $f -Value '' }
}
Write-Host "$(if ($Remove) { 'removed' } else { 'set' }) $Flag in $($dirs.Count) location(s)"
