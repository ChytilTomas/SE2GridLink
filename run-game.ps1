# Build -> copy to bin\Deploy -> launch Space Engineers 2 with the plugin.
# The game locks the DLL it loaded, so it always runs a deploy COPY and the build output stays writable.
#   run-game.ps1            build, deploy, launch
#   run-game.ps1 -NoLaunch  build + deploy only (then start the game yourself, e.g. from Steam)
#   run-game.ps1 -NoBuild   deploy + launch the last build
# Game folder: the retail Steam install - this machine's Game2Dir.local.props, else found through
# Steam by tools\find-game.ps1 (then remembered in Game2Dir.local.props).
#   run-game.ps1 -AllPlugins  also load the plugins and mods that are enabled in the SE2PL plugin loader (its config is only read)
#   run-game.ps1 -Show  print the arguments and start nothing
#   run-game.ps1 -ExtraMod <file.vrgproj>  load this mod project too (test content)
#   run-game.ps1 -NoPlugin  start the game without any plugin or mod
#   run-game.ps1 -From <folder>  start the GridLink of an unpacked package instead of bin\Deploy; nothing is built or copied
#   run-game.ps1 -DataFolder <folder>  the game keeps worlds, autosaves and settings in that folder instead of the usual one (-appData:)
param([switch]$NoBuild, [switch]$NoLaunch, [switch]$AllPlugins, [string]$From, [string]$DataFolder, [switch]$NoPlugin, [string]$ExtraMod, [switch]$Show)
$ErrorActionPreference = "Stop"

$repo = $PSScriptRoot
$name = "SE2GridLink"
$deployDir = if ($From) { (Resolve-Path $From).Path } else { Join-Path $repo "bin\Deploy" }
$deployed = Join-Path $deployDir "$name.dll"
$deployedMod = Join-Path $deployDir "Mod"

$localProps = Join-Path $repo "Game2Dir.local.props"

function Resolve-GameDir {
    # 1. this machine's remembered path, 2. find it through Steam.
    if (Test-Path $localProps) {
        $m = [regex]::Match((Get-Content $localProps -Raw), '<Game2Dir>([^<]+)</Game2Dir>')
        if ($m.Success -and (Test-Path (Join-Path $m.Groups[1].Value "Game2.Simulation.dll"))) { return $m.Groups[1].Value }
    }
    $line = & (Join-Path $repo "tools\find-game.ps1") | Select-Object -First 1
    if ($line -notmatch '^Steam\|') { throw "$line" }
    $dir = ($line -split '\|')[1]
    $xml = "<Project><PropertyGroup><Game2Dir>$dir</Game2Dir></PropertyGroup></Project>"
    [IO.File]::WriteAllText($localProps, $xml, [Text.UTF8Encoding]::new($false))
    Write-Host "Found Space Engineers 2 at $dir (saved to Game2Dir.local.props)"
    return $dir
}

$gameDir = Resolve-GameDir
$gameExe = Join-Path $gameDir "SpaceEngineers2.exe"

if (Get-Process SpaceEngineers2 -ErrorAction SilentlyContinue) {
    throw "Space Engineers 2 is running and has the deployed DLL locked. Close the game first."
}

if ($From) { if (-not (Test-Path $deployed)) { throw "No $name.dll in $deployDir" } }
else {
if (-not $NoBuild) {
    dotnet build $repo -c Debug "-p:Game2Dir=$gameDir" --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Build failed." }
}

$built = Join-Path $repo "bin\Debug\$name.dll"
if (-not (Test-Path $built)) { throw "No build output at $built" }
New-Item -ItemType Directory -Force $deployDir | Out-Null
Copy-Item (Join-Path $repo "bin\Debug\*.dll") $deployDir -Force   # plugin + 0Harmony.dll
Copy-Item (Join-Path $repo "bin\Debug\*.pdb") $deployDir -Force -ErrorAction SilentlyContinue
# The emitter's model: the SDK export of mod\GridLink, kept in plugin-content\Mod. After a new export into bin\Build-mod copy it there
# and set "Type" in GridLink.vrgproj back to "Unknown" (the build checks it): as "Mod" it gets into the mod list of every world that is saved.
$content = Join-Path $repo "plugin-content\Mod"
$cache = "Content\contentcache.vrb"
$export = Join-Path $repo "bin\Build-mod\$cache"
if ((Test-Path $export) -and (Get-FileHash $export).Hash -ne (Get-FileHash (Join-Path $content $cache)).Hash) { Write-Warning "bin\Build-mod differs from plugin-content\Mod: copy the new export there." }
if (Test-Path $deployedMod) { Remove-Item $deployedMod -Recurse -Force }
Copy-Item $content $deployedMod -Recurse
}
Write-Host "Deployed: $deployed"
Write-Host "Plugin log: $env:APPDATA\SpaceEngineers2\GridLink\"
Write-Host "Game log:   $env:APPDATA\SpaceEngineers2\Temp\Logs\"

if ($NoLaunch) {
    Write-Host "Not launching. Start later with: run-game.ps1 -NoBuild"
    exit 0
}

Write-Host "Launching: $gameExe"
# Quote the argument: a path with spaces is otherwise split by the OS argument parser.
# SteamAppId marks the start as coming from Steam, so the game does not relaunch itself through Steam. Steam would add the stored
# launch options (the SE2PL plugin loader) in front, and the game reads only the first -plugins: argument.
$env:SteamAppId = "1133870"; $env:SteamGameId = "1133870"
$plugins = @($deployed)
$arguments = @()
$mods = @(Get-ChildItem $deployedMod -Filter *.vrgproj -ErrorAction SilentlyContinue | ForEach-Object FullName)
if ($ExtraMod) { $mods += (Resolve-Path $ExtraMod).Path }
if ($AllPlugins) {
    $config = Get-Content (Join-Path $env:APPDATA "SpaceEngineers2\PluginLoader\config.json") -Raw | ConvertFrom-Json
    $others = @($config.enabled | Where-Object { $_ -and (Split-Path $_ -Leaf) -ne "$name.dll" })
    foreach ($dll in $others) { if (-not (Test-Path -LiteralPath $dll)) { throw "Enabled plugin not found: $dll" } }
    $plugins = $others + $plugins
    $mods += @($others | ForEach-Object { Get-ChildItem (Join-Path (Split-Path $_) "Mod") -Filter *.vrgproj -ErrorAction SilentlyContinue } | ForEach-Object FullName)
}
if ($mods) { $arguments += "`"-projectPaths:$((@(Join-Path (Split-Path $gameDir) 'GameData\Vanilla\Vanilla.vrgproj') + $mods) -join ';')`"" }
$arguments = @("`"-plugins:$($plugins -join ';')`"") + $arguments
if ($NoPlugin) { $arguments = @() }     # the plain game, for testing a world without GridLink
if ($DataFolder) { New-Item -ItemType Directory -Force $DataFolder | Out-Null; $arguments += "`"-appData:$((Resolve-Path $DataFolder).Path)`"" }
Write-Host "Arguments: $arguments"
if ($Show) { exit 0 }
if ($arguments) { Start-Process $gameExe -WorkingDirectory $gameDir -ArgumentList $arguments } else { Start-Process $gameExe -WorkingDirectory $gameDir }
