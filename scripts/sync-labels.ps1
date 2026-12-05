$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root "shared\labels.json"
if (-not (Test-Path $source)) { throw "Source introuvable : $source" }

$targets = @(
    (Join-Path $root "src\HomeDomotic.Server\wwwroot\labels.json"),
    (Join-Path $root "android\app\src\main\assets\labels.json")
)

foreach ($target in $targets) {
    $dir = Split-Path -Parent $target
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
    Copy-Item -Path $source -Destination $target -Force
    Write-Host "Synced -> $target"
}
