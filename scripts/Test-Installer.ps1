#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Package,
    [string] $Installer
)
$ErrorActionPreference = 'Stop'
$packageFile = (Resolve-Path -LiteralPath $Package).ProviderPath
$root = [IO.Directory]::CreateTempSubdirectory('LeagueInstallerTest-').FullName
try {
    if (-not $Installer) {
        $Installer = Join-Path $root 'LeagueHistory-Setup-win-x64.exe'
        & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Package $packageFile -Output $Installer
    }
    $installerFile = (Resolve-Path -LiteralPath $Installer).ProviderPath
    foreach ($file in $packageFile,$installerFile) {
        $expected = ((Get-Content -LiteralPath "$file.sha256" -Raw) -split '\s+')[0]
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) {
            throw 'Sidecar digest mismatch.'
        }
    }

    # Compile an isolated console runner using the same installation engine.
    # Read the packaged resources as data. Never run Setup or League.exe.
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $sources = Join-Path $PSScriptRoot '../WindowsInstaller'
    $runner = Join-Path $root 'OfflineChecks.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:InstallerChecks "/out:$runner" `
        /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
        (Join-Path $sources 'Package.cs') (Join-Path $sources 'InstallerChecks.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Installer checks could not compile.' }
    & $runner $installerFile $packageFile
    if ($LASTEXITCODE -ne 0) { throw 'Offline installation checks failed.' }
}
finally {
    $folder = Get-Item -LiteralPath $root
    if ($folder.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        $folder.Name -notlike 'LeagueInstallerTest-*' -or $folder.LinkType) { throw 'Unexpected test directory.' }
    Remove-Item -LiteralPath $folder.FullName -Force -Recurse
}
