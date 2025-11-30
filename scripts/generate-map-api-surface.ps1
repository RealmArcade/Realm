param(
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"

$rootDir = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath -or [string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $rootDir "MapApiSurface.baseline.json"
}

$mapApiProj = Join-Path $rootDir "Realm.MapAPI\Realm.MapAPI.csproj"

& dotnet build "$mapApiProj" -c Debug "-p:RealmMapApiSurfaceBaselineOut=$OutputPath" --no-incremental -v q -nologo
if ($LASTEXITCODE -ne 0) {
    throw "Failed to regenerate the map API surface baseline through Realm.MapAPI"
}

if (-not (Test-Path $OutputPath)) {
    throw "The build did not write a map API surface baseline to $OutputPath"
}

Write-Host "Wrote the map API surface baseline to $OutputPath"
