param(
    [Parameter(Mandatory = $true)][string]$HarnessFolder,
    [string]$GodotBin = $env:GODOT_BIN,
    [string]$ClientProject = "",
    [string]$CliExe = "",
    [switch]$Build
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ClientProject)) { $ClientProject = Join-Path $repoRoot "Realm.Client" }
if ([string]::IsNullOrWhiteSpace($CliExe)) { $CliExe = Join-Path $repoRoot "Realm.Tools.Cli\bin\Debug\net10.0\win-x64\Realm.Tools.Cli.exe" }

$HarnessFolder = (Resolve-Path $HarnessFolder).Path
$startMap = Join-Path $HarnessFolder "start-map"
$target = Join-Path $HarnessFolder "target"
$result = Join-Path $HarnessFolder "result"
if (-not (Test-Path $startMap)) { throw "No start-map folder in $HarnessFolder. Run mapgen tutorial-prepare first." }
if (-not (Test-Path $target)) { throw "No target folder in $HarnessFolder. Run mapgen tutorial-prepare first." }
New-Item -ItemType Directory -Force -Path $result | Out-Null

if ([string]::IsNullOrWhiteSpace($GodotBin)) {
    $candidates = @(
        $env:GODOT_BIN,
        "C:\Program Files\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe",
        "C:\Program Files\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe",
        "C:\Program Files\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64_console.exe",
        "C:\Program Files\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64.exe"
    )
    $GodotBin = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($GodotBin) -or -not (Test-Path $GodotBin)) {
    throw "Godot .NET binary not found. Set GODOT_BIN to the Godot 4.x mono executable."
}

if ($Build) {
    dotnet build (Join-Path $ClientProject "Realm.Client.csproj") -c Debug -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Realm.Client build failed." }
}

Write-Host "Starting terrain tutorial replay with $GodotBin"
Write-Host "  start map: $startMap"
Write-Host "  target:    $target"
Write-Host "  result:    $result"

$argumentList = @(
    "--path", $ClientProject,
    "res://Testing/MultiplayerSimulationHarness.tscn",
    "--",
    "--role=terraintutorial",
    "--map=$startMap",
    "--target=$target",
    "--output=$result"
)
$process = Start-Process -FilePath $GodotBin -ArgumentList $argumentList -PassThru -Wait
$godotExit = $process.ExitCode
Write-Host "Godot replay exit code: $godotExit"
if (Test-Path (Join-Path $result "tutorial_report.txt")) {
    Write-Host "--- tutorial_report.txt ---"
    Get-Content (Join-Path $result "tutorial_report.txt")
}

if (Test-Path $CliExe) {
    Write-Host "--- mapgen tutorial-verify ---"
    & $CliExe mapgen tutorial-verify $startMap $target
    $verifyExit = $LASTEXITCODE
    if ($godotExit -ne 0 -or $verifyExit -ne 0) { exit 1 }
    exit 0
}

if ($godotExit -ne 0) { exit $godotExit }
Write-Host "CLI executable missing at $CliExe; run mapgen tutorial-verify manually."
exit 0
