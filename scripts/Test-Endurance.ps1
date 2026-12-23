#Requires -Version 7.4
[CmdletBinding()]
param([ValidateRange(30,86400)][int]$Seconds=28800,[switch]$WorkspaceOnly)
$ErrorActionPreference="Stop"
$root=(Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$name="endurance-"+[guid]::NewGuid().ToString("N")
dotnet build (Join-Path $root "LeagueHistory.sln") -c Release "-p:BaseOutputPath=bin/$name/"
if($LASTEXITCODE){throw "Build failed"}
$before=$env:LEAGUE_SOAK_SECONDS
try{
    $env:LEAGUE_SOAK_SECONDS=[string]$Seconds
    $runner = Join-Path $root "Tests/bin/$name/Release/net10.0-windows/League.Tests.dll"
    if ($WorkspaceOnly) { dotnet $runner --workspace-endurance $Seconds }
    else { dotnet $runner }
    if($LASTEXITCODE){throw "Endurance test failed"}
}finally{
    [Environment]::SetEnvironmentVariable("LEAGUE_SOAK_SECONDS",$before)
}
