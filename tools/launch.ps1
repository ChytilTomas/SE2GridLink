# Starts Space Engineers 2 (retail, Steam) with the SE2GridLink.dll sitting next to this script.
# A plugin needs the game build it was made for or newer - an older game refuses it. package.ps1
# records that build in built-for.txt; if Steam's install is older, update the game in Steam.
param([switch]$Show)      # only prints what would be started
$ErrorActionPreference = "Stop"
$plugin = Join-Path $PSScriptRoot "SE2GridLink.dll"
if (-not (Test-Path $plugin)) { throw "SE2GridLink.dll not found next to this script." }
$minVersion = [version]"0.0"
$builtFor = Join-Path $PSScriptRoot "built-for.txt"
if (Test-Path $builtFor) { [void][version]::TryParse((Get-Content $builtFor -Raw).Trim(), [ref]$minVersion) }

# Judge by output, not $LASTEXITCODE: a script that succeeds without calling exit leaves it unset,
# and in a fresh PowerShell an unset (null) exit code is -ne 0.
$line = & (Join-Path $PSScriptRoot "find-game.ps1") | Select-Object -First 1
if ($line -notmatch '^Steam\|') { throw "$line" }
$p = $line -split '\|'
$gameDir = $p[1]
$version = $null
[void][version]::TryParse($p[2], [ref]$version)
if ($version -and $version -lt $minVersion) {
    throw "This plugin needs Space Engineers 2 $minVersion or newer; Steam has $version installed. Update the game in Steam and run again."
}

$gameExe = Join-Path $gameDir "SpaceEngineers2.exe"
Write-Host "Game:   $gameExe ($version)"
Write-Host "Plugin: $plugin"
Write-Host "Log:    $env:APPDATA\SpaceEngineers2\GridLink\"
$arguments = @("`"-plugins:$plugin`"")
# The emitter on the wrist is a model in a mod of its own. The game takes the list as it is, so its own content comes first.
$mod = Join-Path $PSScriptRoot "Mod\GridLink.vrgproj"
$vanilla = Join-Path (Split-Path $gameDir) "GameData\Vanilla\Vanilla.vrgproj"
if ((Test-Path $mod) -and (Test-Path $vanilla)) { $arguments += "`"-projectPaths:$vanilla;$mod`"" }
else { Write-Warning "The Mod folder is missing: GridLink works, but the emitter will be a plain shape." }
Write-Host "Start:  $arguments"
if ($Show) { return }

if (Get-Process SpaceEngineers2 -ErrorAction SilentlyContinue) { throw "Space Engineers 2 is already running. Close it first." }
# Steam has to run. The game must not relaunch itself through Steam: launch options stored there would come first, and it reads only the first -plugins:.
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) {
    $steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamExe
    if (-not $steam -or -not (Test-Path $steam)) { throw "Start Steam first, then run this again." }
    Write-Host "Starting Steam ..."
    Start-Process $steam -ArgumentList "-silent"
    $end = (Get-Date).AddSeconds(90)
    while (-not (Get-ItemProperty "HKCU:\Software\Valve\Steam\ActiveProcess" -ErrorAction SilentlyContinue).ActiveUser) {
        if ((Get-Date) -gt $end) { throw "Steam is not signed in yet. Sign in, then run this again." }
        Start-Sleep 2
    }
}
$env:SteamAppId = "1133870"; $env:SteamGameId = "1133870"
Start-Process $gameExe -WorkingDirectory $gameDir -ArgumentList $arguments
