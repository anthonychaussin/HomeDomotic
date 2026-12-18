$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

foreach ($name in @("labels.json", "scenario-steps.json")) {
    $source = Join-Path $root "shared\$name"
    if (-not (Test-Path $source)) { throw "Source introuvable : $source" }
    $targets = @(
        (Join-Path $root "src\HomeDomotic.Server\wwwroot\$name"),
        (Join-Path $root "android\app\src\main\assets\$name")
    )
    foreach ($target in $targets) {
        $dir = Split-Path -Parent $target
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
        Copy-Item -Path $source -Destination $target -Force
        Write-Host "Synced -> $target"
    }
}
