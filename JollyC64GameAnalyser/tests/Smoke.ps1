$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Get-ChildItem $root -Recurse -File | Where-Object { $_.Extension -in '.xaml','.csproj','.slnx' -and $_.FullName -notmatch '[\\/](obj|bin)[\\/]' } | ForEach-Object { [void][xml](Get-Content $_.FullName -Raw) }
dotnet build (Join-Path $root 'JollyC64GameAnalyser.slnx') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
