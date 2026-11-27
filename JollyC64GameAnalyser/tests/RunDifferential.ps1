$ErrorActionPreference = 'Stop'
$root = Join-Path ([System.IO.Path]::GetTempPath()) ('jolly-diff-' + [guid]::NewGuid())
try {
    dotnet run --project "$PSScriptRoot/Differential/Differential.csproj" -- $root
    if ($LASTEXITCODE -ne 0) { throw 'Translation generation failed' }
    dotnet run --project "$PSScriptRoot/DifferentialRunner/DifferentialRunner.csproj" "-p:GeneratedRoot=$root"
    if ($LASTEXITCODE -ne 0) { throw 'Differential comparison failed' }
} finally { if (Test-Path $root) { Remove-Item $root -Recurse -Force } }
