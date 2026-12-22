#Requires -Version 7.4
[CmdletBinding()]
param(
    [System.Security.Cryptography.ECDsa] $SigningKey,
    [string] $Output = (Join-Path $PSScriptRoot '../artifacts')
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../League.csproj'
$stage = Join-Path $PSScriptRoot ("../obj/publish-" + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
$publicKey = ''
if ($null -ne $SigningKey) {
    if ($SigningKey.KeySize -ne 256) { throw 'Use a 256-bit ECDSA publisher key.' }
    $publicKey = [Convert]::ToBase64String($SigningKey.ExportSubjectPublicKeyInfo())
}
dotnet publish $project -c Release -r win-x64 --self-contained true -o $stage "-p:ReleasePublisher=$publicKey"
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$folder = [IO.Directory]::CreateDirectory($Output).FullName
$zip = Join-Path $folder 'LeagueHistory-win-x64.zip'
$temp = Join-Path $stage 'package.tmp'
$payload = @(Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object Extension -NotIn '.pdb','.xml')
$required = 'League.dll','League.exe','League.runtimeconfig.json','League.deps.json','coreclr.dll','hostfxr.dll','e_sqlite3.dll','PresentationFramework.dll'
foreach ($item in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $item) -PathType Leaf)) { throw "Incomplete package, missing $item" }
}
$archive = [IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $payload) {
        $name = [IO.Path]::GetRelativePath($stage,$file.FullName).Replace('\','/')
        if ($name -notmatch '^(League\.exe|createdump\.exe|League\.(deps|runtimeconfig)\.json|[a-z0-9_.-]+\.dll|[a-z-]+/[a-z0-9_.-]+\.resources\.dll|runtimes/win-x64/native/WebView2Loader\.dll)$' -or $name -match 'League\.Tests') {
            throw "Unexpected release file $name"
        }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$name)
    }
}
finally { $archive.Dispose() }
$version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'League.dll')).Version.ToString(3)
$digest = (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash
if ($null -ne $SigningKey) {
    $payloadBytes = [Text.Encoding]::ASCII.GetBytes("LeagueHistory-win-x64.zip`n$version`n$digest")
    $method = [Security.Cryptography.HashAlgorithmName]::SHA256
    $signature = $SigningKey.SignData($payloadBytes,$method)
    if (-not $SigningKey.VerifyData($payloadBytes,$signature,$method)) { throw 'Signature check failed.' }
    [IO.File]::WriteAllText("$temp.sig",[Convert]::ToBase64String($signature))
}
elseif (Test-Path -LiteralPath "$zip.sig") { throw 'Use a separate output directory for unsigned builds.' }
[IO.File]::Move($temp,$zip,$true)
if ($null -ne $SigningKey) { [IO.File]::Move("$temp.sig","$zip.sig",$true) }
[IO.File]::WriteAllText("$zip.sha256",$digest.ToLowerInvariant() + "  LeagueHistory-win-x64.zip`n")
Write-Output "$version / $($payload.Count) files / $digest"
Write-Output $stage
Write-Output $zip
