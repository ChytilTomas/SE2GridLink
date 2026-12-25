# Hooks the game's code with the Release build of the plugin and refuses every single change of code once in turn, then several in a row. Starts no game.
$ErrorActionPreference = "Stop"
$repo = Split-Path (Split-Path $PSScriptRoot)
$game = ([xml](Get-Content (Join-Path $repo "Game2Dir.local.props") -Raw)).Project.PropertyGroup.Game2Dir
$out = Join-Path $repo "bin\hooktests"
dotnet build $PSScriptRoot -c Release -o $out --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
$cases = @("0 0", "1 100000") + (1..24 | ForEach-Object { "$_ 1"; "$_ 3" })
$bad = 0
foreach ($c in $cases) {
    $n = $c -split ' '
    $line = & (Join-Path $out "GridLink.HookTests.exe") $game (Join-Path $repo "bin\Release\SE2GridLink.dll") $n[0] $n[1]
    if ("$line" -notmatch '^OK') { $bad++; "$line" }
}
"$($cases.Count) cases, $bad failed"
exit [int]($bad -gt 0)
