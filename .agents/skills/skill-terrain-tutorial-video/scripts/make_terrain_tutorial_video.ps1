param(
    [Parameter(Mandatory = $true)][string]$MapFolder,
    [Parameter(Mandatory = $true)][string]$OutputFolder,
    [int]$Apm = 240,
    [double]$PlaybackSpeed = 0.15,
    [int]$Fps = 60,
    [string]$MusicFile = "",
    [string]$AssetPack = $env:REALM_ASSET_PACK,
    [string]$GodotBin = $env:GODOT_BIN,
    [string]$CliExe = "",
    [string]$ClientProject = "",
    [switch]$Build,
    [switch]$KeepRaw
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $MapFolder)) { throw "Map folder not found: $MapFolder" }
$MapFolder = (Resolve-Path -LiteralPath $MapFolder).Path
$repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
if ([string]::IsNullOrWhiteSpace($ClientProject)) { $ClientProject = Join-Path $repoRoot "Realm.Client" }
if ([string]::IsNullOrWhiteSpace($CliExe)) { $CliExe = Join-Path $repoRoot "Realm.Tools.Cli\bin\Debug\net10.0\win-x64\Realm.Tools.Cli.exe" }
if (-not (Test-Path -LiteralPath $CliExe)) { throw "Realm CLI not found: $CliExe" }

if ([string]::IsNullOrWhiteSpace($GodotBin)) {
    $candidates = @(
        $env:GODOT_BIN,
        "C:\Program Files\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe",
        "C:\Program Files\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe",
        "C:\Program Files\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64_console.exe",
        "C:\Program Files\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64.exe"
    )
    $GodotBin = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($GodotBin) -or -not (Test-Path -LiteralPath $GodotBin)) {
    throw "Godot .NET binary not found. Set GODOT_BIN to the Godot 4.x mono executable."
}

$ffmpegCommand = Get-Command ffmpeg -ErrorAction SilentlyContinue
if ($null -eq $ffmpegCommand) { throw "ffmpeg was not found on PATH. Install ffmpeg and run the script again." }
$ffmpeg = $ffmpegCommand.Source

if ([string]::IsNullOrWhiteSpace($AssetPack)) {
    $packCandidates = @(
        "D:\Realm_Asset_Generation\Asset_Pack",
        "C:\Program Files (x86)\Steam\steamapps\workshop\content\5537420\3861388872"
    )
    $AssetPack = $packCandidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ "Assets\audio\music") } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($MusicFile) -and ([string]::IsNullOrWhiteSpace($AssetPack) -or -not (Test-Path -LiteralPath $AssetPack))) {
    throw "Asset_Pack not found. Pass -AssetPack <folder>, set REALM_ASSET_PACK, or pass -MusicFile."
}

New-Item -ItemType Directory -Force -Path $OutputFolder | Out-Null
$OutputFolder = (Resolve-Path -LiteralPath $OutputFolder).Path
$harness = Join-Path $OutputFolder "harness"
$rawVideo = Join-Path $OutputFolder "terrain_tutorial_raw.avi"
$resultFolder = Join-Path $harness "result"
$musicFolder = Join-Path $OutputFolder "music"
New-Item -ItemType Directory -Force -Path $musicFolder | Out-Null
if (Test-Path -LiteralPath $rawVideo) { Remove-Item -LiteralPath $rawVideo -Force }
if (Test-Path -LiteralPath $harness) { Remove-Item -LiteralPath $harness -Recurse -Force }

if ($Build) {
    dotnet build (Join-Path $repoRoot "Realm.Tools.Cli\Realm.Tools.Cli.csproj") -c Debug -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Realm.Tools.Cli build failed." }
    dotnet build (Join-Path $ClientProject "Realm.Client.csproj") -c Debug -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Realm.Client build failed." }
}

Write-Host "Preparing tutorial harness..."
$speedText = $PlaybackSpeed.ToString([System.Globalization.CultureInfo]::InvariantCulture)
& $CliExe mapgen tutorial-prepare $MapFolder -o $harness --apm $Apm --playback-speed $speedText
if ($LASTEXITCODE -ne 0) { throw "mapgen tutorial-prepare failed with exit code $LASTEXITCODE." }
$startMap = Join-Path $harness "start-map"
$target = Join-Path $harness "target"
$replay = Join-Path $harness "replay.json"

Write-Host "Recording tutorial replay with Godot movie maker (1920x1080, ${Fps} fps, speed $PlaybackSpeed)..."
$argumentList = @(
    "--path", $ClientProject,
    "--write-movie", $rawVideo,
    "--fixed-fps", $Fps,
    "res://Testing/TerrainTutorialReplay.tscn",
    "--",
    "--map=$startMap",
    "--replay=$replay",
    "--output=$resultFolder"
)
$previousSpeed = $env:REALM_TUTORIAL_SPEED
$env:REALM_TUTORIAL_SPEED = $PlaybackSpeed.ToString([System.Globalization.CultureInfo]::InvariantCulture)
try {
    $process = Start-Process -FilePath $GodotBin -ArgumentList $argumentList -PassThru -Wait
    $godotExit = $process.ExitCode
}
finally {
    if ($null -eq $previousSpeed) { Remove-Item Env:REALM_TUTORIAL_SPEED -ErrorAction SilentlyContinue }
    else { $env:REALM_TUTORIAL_SPEED = $previousSpeed }
}
Write-Host "Godot replay exit code: $godotExit"
if ($godotExit -ne 0) { throw "Godot replay failed with exit code $godotExit. Check $resultFolder\tutorial_report.txt." }
if (-not (Test-Path -LiteralPath $rawVideo) -or (Get-Item -LiteralPath $rawVideo).Length -eq 0) { throw "Godot did not write a movie file: $rawVideo" }

Write-Host "Verifying cloned map..."
$verifyOutput = & $CliExe mapgen tutorial-verify $startMap $target 2>&1
$verifyExit = $LASTEXITCODE
$verifyOutput | ForEach-Object { Write-Host $_ }
if ($verifyExit -ne 0) { throw "mapgen tutorial-verify failed with exit code $verifyExit." }

# Pick random background music from Asset_Pack unless the user gave one.
if ([string]::IsNullOrWhiteSpace($MusicFile)) {
    $musicDir = Join-Path $AssetPack "Assets\audio\music"
    $candidates = @(Get-ChildItem -LiteralPath $musicDir -Filter "*.raud" -File -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) { throw "No .raud music files found in $musicDir" }
    $musicSource = ($candidates | Get-Random).FullName
}
else {
    if (-not (Test-Path -LiteralPath $MusicFile)) { throw "Music file not found: $MusicFile" }
    $musicSource = (Resolve-Path -LiteralPath $MusicFile).Path
}

$musicStem = [System.IO.Path]::GetFileNameWithoutExtension($musicSource)
$musicOgg = Join-Path $musicFolder ($musicStem + ".ogg")
Write-Host "Converting background music: $musicSource"
if (Test-Path -LiteralPath $musicOgg) { Remove-Item -LiteralPath $musicOgg -Force }
# The CLI shows the Realm UGC agreement warning on stdin; answer Y to continue.
"Y" | & $CliExe audio_convert -i $musicSource -o $musicOgg | ForEach-Object { Write-Host $_ }
$audioExit = $LASTEXITCODE
if ($audioExit -ne 0 -or -not (Test-Path -LiteralPath $musicOgg) -or (Get-Item -LiteralPath $musicOgg).Length -eq 0) {
    throw "Could not convert music file '$musicSource' to OGG (exit $audioExit). Check the UGC agreement prompt and the Asset_Pack path."
}

$mapLeaf = Split-Path -Leaf $MapFolder
if ($mapLeaf -ieq "map") {
    $parentLeaf = Split-Path -Leaf (Split-Path -Parent $MapFolder)
    if (-not [string]::IsNullOrWhiteSpace($parentLeaf)) { $mapLeaf = $parentLeaf }
}
if ([string]::IsNullOrWhiteSpace($mapLeaf)) { $mapLeaf = "map" }
$safeName = ($mapLeaf -replace '[^A-Za-z0-9_-]', '_')
$videoOut = Join-Path $OutputFolder ($safeName + "_terrain_tutorial.mp4")
Write-Host "Encoding final video with background music: $videoOut"
$ffmpegArgs = @(
    "-y", "-hide_banner", "-loglevel", "warning",
    "-i", $rawVideo,
    "-stream_loop", "-1", "-i", $musicOgg,
    "-filter_complex", "[1:a]volume=0.7[a]",
    "-map", "0:v:0", "-map", "[a]",
    "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-pix_fmt", "yuv420p",
    "-r", "$Fps",
    "-c:a", "aac", "-b:a", "192k",
    "-shortest", "-movflags", "+faststart",
    $videoOut
)
& $ffmpeg @ffmpegArgs
if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $videoOut) -or (Get-Item -LiteralPath $videoOut).Length -eq 0) { throw "ffmpeg did not create the final video: $videoOut" }

if (-not $KeepRaw) { Remove-Item -LiteralPath $rawVideo -Force -ErrorAction SilentlyContinue }

$infoPath = Join-Path $OutputFolder "terrain_tutorial_video_info.txt"
@(
    "map_folder=$MapFolder",
    "harness_folder=$harness",
    "start_map=$startMap",
    "target=$target",
    "replay=$replay",
    "verify=PASS",
    "music_source=$musicSource",
    "music_ogg=$musicOgg",
    "video=$videoOut",
    "apm=$Apm",
    "playback_speed=$PlaybackSpeed",
    "fps=$Fps",
    "resolution=1920x1080"
) | Set-Content -LiteralPath $infoPath -Encoding UTF8

Write-Host "TUTORIAL_VIDEO=$videoOut"
Write-Host "MUSIC_USED=$musicSource"
Write-Host "TUTORIAL_VERIFY=PASS"
Write-Host "VIDEO_INFO=$infoPath"
exit 0
