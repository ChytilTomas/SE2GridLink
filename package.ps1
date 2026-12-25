# Builds Release and zips a package that a player can run without building anything. Never touches bin\Deploy, never starts the game.
#   dist\SE2GridLink_v<version>.zip and .zip.sha256; the version is the one in SE2GridLink.csproj.
$ErrorActionPreference = "Stop"
$repo = $PSScriptRoot
$name = "SE2GridLink"
$dist = Join-Path $repo "dist"
$stage = Join-Path $dist "stage"
$version = "$(dotnet msbuild (Join-Path $repo "$name.csproj") -getProperty:Version)".Trim()
if ($version -notmatch '^\d+\.\d+\.\d+') { throw "No version in $name.csproj" }

dotnet build (Join-Path $repo "$name.csproj") -c Release --no-incremental --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Release build failed" }
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

foreach ($f in "bin\Release\$name.dll", "bin\Release\0Harmony.dll", "tools\launch.cmd", "tools\launch.ps1", "tools\find-game.ps1",
    "tools\0Harmony-LICENSE.txt", "tools\SE2Core-LICENSE.txt", "LICENSE", "THIRD_PARTY_NOTICES.md", "CHANGELOG.md", "release\README.txt") { Copy-Item (Join-Path $repo $f) $stage }
Copy-Item (Join-Path $repo "plugin-content\Mod") (Join-Path $stage "Mod") -Recurse

# The game build the DLL was compiled against (this machine's Game2Dir), for the launcher.
$game2 = ([xml](Get-Content (Join-Path $repo "Game2Dir.local.props") -Raw)).Project.PropertyGroup.Game2Dir
$builtFor = (Get-Item (Join-Path $game2 "Game2.Simulation.dll")).VersionInfo.FileVersion
Set-Content (Join-Path $stage "built-for.txt") $builtFor -Encoding ascii

# Checks: the version is the same everywhere, and nothing of this machine or of development is in it.
$dll = Join-Path $stage "$name.dll"
if ((Get-Item $dll).VersionInfo.ProductVersion -ne $version) { throw "The DLL says $((Get-Item $dll).VersionInfo.ProductVersion), not $version" }
foreach ($f in "README.txt", "CHANGELOG.md") {
    $t = [IO.File]::ReadAllText((Join-Path $stage $f))
    if (-not $t.Contains($version)) { throw "$f does not name version $version" }
}
if (-not [IO.File]::ReadAllText((Join-Path $stage "README.txt")).Contains($builtFor)) { throw "README.txt does not name game version $builtFor" }
$all = Get-ChildItem $stage -Recurse -File
$bad = $all | Where-Object { $_.Name -match '^(wrist|keys|settings)\.' -or $_.Extension -in '.pdb', '.props', '.log', '.meta', '.png', '.fbx', '.cs' }
if ($bad) { throw "Development files in the package: $($bad.Name -join ', ')" }
foreach ($f in $all) {
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    $text = [Text.Encoding]::UTF8.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes)
    if ($text -match ('[\\/]Users[\\/]' + [regex]::Escape($env:USERNAME)) -or $text.Contains($repo)) { throw "A path of this machine is in $($f.Name)" }
}

$sums = foreach ($f in $all | Sort-Object FullName) { '{0}  {1}' -f (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLower(), $f.FullName.Substring($stage.Length + 1).Replace('\', '/') }
[IO.File]::WriteAllText((Join-Path $stage "SHA256SUMS.txt"), ($sums -join "`n") + "`n")

# Forward slashes in the names: Compress-Archive in Windows PowerShell 5.1 writes backslashes, which other unzip tools take as part of the name.
$zip = Join-Path $dist "${name}_v$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in Get-ChildItem $stage -Recurse -File | Sort-Object FullName) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $f.FullName.Substring($stage.Length + 1).Replace('\', '/'))
    }
} finally { $archive.Dispose() }
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$zip.sha256", "$hash  $(Split-Path $zip -Leaf)`n")
Remove-Item $stage -Recurse -Force
Write-Host "Package: $zip ($($all.Count + 1) files, version $version, game $builtFor)"
Write-Host "SHA-256: $hash"
