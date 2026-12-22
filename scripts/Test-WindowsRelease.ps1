#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateRange(1,1000)] [int] $Cycles = 20
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$id = [Guid]::NewGuid().ToString('N')
$output = Join-Path $root "obj/verify-$id"
$previous = @{}
foreach ($name in 'LEAGUE_TEST_CYCLES','LEAGUE_TEST_PACKAGE','LEAGUE_TEST_SIGNED') {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}

# Test-only key stays in memory. Never publish this package or use it as an update source.
$key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    & (Join-Path $PSScriptRoot 'Publish-Windows.ps1') -SigningKey $key -Output $output
    $zip = Join-Path $output 'LeagueHistory-win-x64.zip'
    if ((Get-FileHash -LiteralPath $zip).Hash -ne (Get-Content -LiteralPath "$zip.sha256").Split(' ')[0]) {
        throw 'Incorrect sidecar digest.'
    }
    $extracted = Join-Path $output 'check'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip,$extracted)
    dotnet build (Join-Path $root 'Tests/League.Tests.csproj') -c Release "-p:BaseOutputPath=bin/verify-$id/"
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    $runner = Join-Path $root "Tests/bin/verify-$id/Release/net10.0-windows"
    foreach ($file in 'League.Tests.dll','League.Tests.runtimeconfig.json','League.Tests.deps.json') {
        Copy-Item -LiteralPath (Join-Path $runner $file) -Destination $extracted
    }
    $env:LEAGUE_TEST_PACKAGE = $zip
    $env:LEAGUE_TEST_SIGNED = '1'
    $env:LEAGUE_TEST_CYCLES = [string]$Cycles
    dotnet (Join-Path $extracted 'League.Tests.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Signed package checks failed.' }
}
finally {
    $key.Dispose()
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
}
