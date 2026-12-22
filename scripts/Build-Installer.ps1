#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Package,
    [string] $Output
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Package).ProviderPath
if (-not $Output) { $Output = Join-Path (Split-Path $source) 'LeagueHistory-Setup-win-x64.exe' }
if ([IO.Path]::GetExtension($Output) -ne '.exe' -or [IO.Path]::GetExtension($source) -ne '.zip') {
    throw 'Expected a .zip source and a .exe output path.'
}
$file = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetFileName($file) -eq 'League.exe') { throw 'Do not replace the application executable.' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../WindowsInstaller')).ProviderPath
$icon = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../favicon.ico')).ProviderPath
$expected = ((Get-Content -LiteralPath "$source.sha256" -Raw) -split '\s+')[0]
if ($expected -notmatch '^[0-9a-fA-F]{64}$') { throw 'Invalid ZIP checksum sidecar.' }
$stage = [IO.Directory]::CreateTempSubdirectory('LeagueInstallerBuild-').FullName
try {
    $payload = Join-Path $stage 'package.zip'
    $hash = Join-Path $stage 'digest.txt'
    $binary = Join-Path $stage 'LeagueHistorySetup.exe'
    Copy-Item -LiteralPath $source -Destination $payload
    $actual = (Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash
    if ($actual -ne $expected) { throw 'Source ZIP checksum mismatch.' }
    [IO.File]::WriteAllText($hash,$actual,[Text.Encoding]::ASCII)
    $options = @(
        '/nologo','/codepage:65001','/target:winexe','/platform:x64','/optimize+',"/out:$binary",
        "/win32manifest:$project\installer.manifest","/win32icon:$icon",
        "/resource:$payload,package","/resource:$hash,digest",
        '/reference:System.IO.Compression.dll','/reference:Microsoft.CSharp.dll',
        '/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',
        "$project\Package.cs","$project\Installer.cs"
    )
    & $compiler @options
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    $digest = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::Move($binary,$file,$true)
    [IO.File]::WriteAllText("$file.sha256",$digest + '  ' + [IO.Path]::GetFileName($file) + [Environment]::NewLine)
    Write-Output "Unsigned per-user installer $file"
    Write-Output "SHA256 $digest"
}
finally {
    $folder = Get-Item -LiteralPath $stage
    if ($folder.Parent.FullName -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or
        $folder.Name -notlike 'LeagueInstallerBuild-*' -or $folder.LinkType) { throw 'Unexpected build directory.' }
    Remove-Item -LiteralPath $folder.FullName -Force -Recurse
}
