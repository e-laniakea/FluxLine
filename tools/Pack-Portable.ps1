# Local packaging only. Signing requires explicit parameters. No install, upload or host registration.
[CmdletBinding()]
param(
    [switch]$WithSetup,
    [switch]$WithSource,
    [switch]$RequireSigned,
    [string]$Thumbprint='',
    [string]$TimestampUrl='',
    [string]$SignTool='',
    [string]$Repository=''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$previousRepo = $env:LANIAKEA_REPOSITORY
if ($Repository -ne '') { $env:LANIAKEA_REPOSITORY=$Repository }
function Sign-Package([string]$Path) {
    if (!$Thumbprint) { return }
    & $SignTool sign /fd SHA256 /sha1 $Thumbprint /s My /tr $TimestampUrl /td SHA256 $Path
    if ($LASTEXITCODE -ne 0) { throw "Signature or timestamp failed: $Path" }
    & $SignTool verify /pa /all /tw $Path
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed: $Path" }
    $check = Get-AuthenticodeSignature -LiteralPath $Path
    if ($check.Status -ne 'Valid' -or $check.SignerCertificate.Thumbprint -ne $Thumbprint -or !$check.TimeStamperCertificate) {
        throw "Unexpected signer or missing timestamp: $Path"
    }
}
function Checksum([string]$file) {
    $sha = (Get-LaniakeaHash $file).ToLowerInvariant()
    [IO.File]::WriteAllText("$file.sha256","$sha  "+[IO.Path]::GetFileName($file)+[Environment]::NewLine,[Text.Encoding]::ASCII)
    Write-Output "$([IO.Path]::GetFileName($file))  $sha"
}
function Archive([string]$zip,[System.Collections.IDictionary]$list) {
    $temp = Join-Path $dest ([guid]::NewGuid().ToString('N')+'.tmp')
    $handle = [IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
    try {
        foreach ($name in $list.Keys) {
            $file = Get-Item -LiteralPath (Join-Path $root $list[$name]) -Force
            if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected file: $name" }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($handle,$file.FullName,$name)
        }
    } finally { $handle.Dispose() }
    [IO.File]::Move($temp,$zip)
    Checksum $zip
}
Push-Location -LiteralPath $root
try {
    if ($RequireSigned -and !$Thumbprint) { throw 'Signing is required: specify an existing code-signing certificate thumbprint.' }
    if (!$Thumbprint -and ($TimestampUrl -or $SignTool)) { throw 'Signing parameters are incomplete.' }
    if ($Thumbprint) {
        if ($Thumbprint -notmatch '^[a-fA-F0-9]{40}$' -or $TimestampUrl -notmatch '^https://[^\s]+$') { throw 'Provide the certificate thumbprint and HTTPS RFC 3161 endpoint.' }
        if (!$SignTool) { $SignTool=(Get-Command signtool.exe -CommandType Application).Source }
        if (!(Test-Path -LiteralPath $SignTool -PathType Leaf)) { throw 'SignTool not found' }
        $cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
        if (!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date)) { throw 'Certificate not usable' }
    } else { Write-Warning 'UNSIGNED: local preview only. SHA-256 is not a signature.' }
    $version = (Get-Content -LiteralPath 'package.json' -Raw -Encoding UTF8 | ConvertFrom-Json).version
    $chrome = (Get-Content -LiteralPath 'browser\manifest.json' -Raw -Encoding UTF8 | ConvertFrom-Json).version
    if ($version -notmatch '^\d+\.\d+\.\d+$' -or $chrome -ne $version) { throw 'Check the project and extension versions.' }
    . (Join-Path $PSScriptRoot 'Release-Files.ps1')
    $manifest=Get-LaniakeaFiles $root
    $release=Join-Path $root 'release'
    $dest=Join-Path $root ('dist\release-'+[guid]::NewGuid().ToString('N'))
    $zip = Join-Path $dest "Laniakea-$version-Portable-win-x64.zip"
    $app = Join-Path $dest "Laniakea-$version-win-x64.exe"
    $addon = Join-Path $dest "Laniakea-$version-Chrome.zip"
    $setup = Join-Path $dest "Laniakea-$version-Setup-win-x64.exe"
    $source = Join-Path $dest "Laniakea-$version-Source.zip"
    $targets=@($zip,$app,$addon)
    if($WithSetup){ $targets+=$setup }
    if($WithSource){ $targets+=$source }
    foreach ($target in $targets) {
        $item=Join-Path $release ([IO.Path]::GetFileName($target))
        if ((Test-Path -LiteralPath $item) -or (Test-Path -LiteralPath "$item.sha256")) { throw "Output exists. Move the previous file and checksum before rebuilding: $item" }
    }
    [void][IO.Directory]::CreateDirectory($dest)

    & node.exe build.cjs --test
    if ($LASTEXITCODE -ne 0) { throw 'Offline tests failed.' }
    & node.exe build.cjs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    $exe = Get-Item -LiteralPath 'dist\Laniakea-Portable.exe'
    if ($exe.VersionInfo.FileVersion -ne "$version.0") { throw 'Executable version mismatch.' }
    Sign-Package $exe.FullName
    $entries=$manifest.Portable
    if (-not ($entries.Keys -like 'LICENSE*')) { Write-Warning 'No license file found. For local review only.' }
    foreach ($entry in $entries.Values) {
        $file = Get-Item -LiteralPath $entry
        if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected file: $entry" }
    }
    if($WithSetup){
        $work=Join-Path $root 'dist\installer'
        if(Test-Path -LiteralPath $work){
            $item=Get-Item -LiteralPath $work
            if(!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Invalid staging folder'}
            $parent=(Resolve-Path -LiteralPath (Join-Path $root 'dist')).ProviderPath
            if($item.FullName -ne (Join-Path $parent 'installer')){throw 'Unexpected installer location'}
            Move-Item -LiteralPath $item.FullName -Destination (Join-Path $parent ('installer-'+[guid]::NewGuid().ToString('N')))
        }
        & (Join-Path $PSScriptRoot 'New-Installer.ps1') -Entries $entries -Version $version -Work $work
        Sign-Package (Join-Path $work 'Laniakea.msi')
        & node.exe build.cjs --setup
        if ($LASTEXITCODE -ne 0) { throw 'Setup build failed.' }
        $bootstrapper=Get-Item -LiteralPath 'dist\Laniakea-Setup.exe'
        if ($bootstrapper.VersionInfo.FileVersion -ne "$version.0") { throw 'Setup version mismatch.' }
        Sign-Package $bootstrapper.FullName
        [IO.File]::Copy($bootstrapper.FullName,$setup,$false)
        Checksum $setup
    }
    [IO.File]::Copy($exe.FullName,$app,$false)
    Checksum $app
    Archive $addon $manifest.Chrome
    Archive $zip $entries
    if($WithSource){ Archive $source $manifest.Source }
    # Keep incomplete builds out of release. Verify before making any package visible.
    & (Join-Path $PSScriptRoot 'Test-Release.ps1') -ReleaseDirectory $dest -FreshPreviews -SkipSource:(!$WithSource) -SkipSetup:(!$WithSetup)
    [void][IO.Directory]::CreateDirectory($release)
    foreach($target in $targets){
        $out=Join-Path $release ([IO.Path]::GetFileName($target))
        [IO.File]::Move($target,$out)
        [IO.File]::Move("$target.sha256","$out.sha256")
    }
    [IO.Directory]::Delete($dest,$false)
    Write-Output "Release verified: $release"
} finally { $env:LANIAKEA_REPOSITORY=$previousRepo; Pop-Location }
