# Verify a local build against this checkout. No installation, browser, or account access.
[CmdletBinding()]
param(
    [string]$ReleaseDirectory='',
    [switch]$SkipSetup,
    [switch]$SkipSource,
    [switch]$FreshPreviews
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'Release-Files.ps1')
$root=Split-Path -Parent $PSScriptRoot
if(!$ReleaseDirectory){$ReleaseDirectory=Join-Path $root 'release'}
$version=(Get-Content -LiteralPath (Join-Path $root 'package.json') -Encoding UTF8 -Raw | ConvertFrom-Json).version
if($version -notmatch '^3\.6\.\d+$'){throw 'Unexpected release version'}
$files=Get-LaniakeaFiles $root

function Get-CheckedArtifact([string]$Suffix){
    $name="Laniakea-$version-$Suffix"
    $path=Join-Path $ReleaseDirectory $name
    $hash=(Get-LaniakeaHash $path).ToLowerInvariant()
    $line=[IO.File]::ReadAllText("$path.sha256").TrimEnd([char[]]"`r`n")
    if($line -cne "$hash  $name"){throw "Invalid SHA-256 or filename: $name"}
    return $path
}
function Assert-SameFile([string]$Left,[string]$Right){
    if((Get-LaniakeaHash $Left) -ne (Get-LaniakeaHash $Right)){
        throw "Build differs from archive: $Right"
    }
}
function Test-PackageZip([string]$Path,[System.Collections.IDictionary]$Manifest,[string]$Destination){
    $zip=[IO.Compression.ZipFile]::OpenRead($Path)
    $checked=[ordered]@{}
    try {
        if($zip.Entries.Count -ne $Manifest.Count){throw "Unexpected entry count: $Path"}
        foreach($entry in $zip.Entries){
            $name=$entry.FullName
            if($name -cnotin $Manifest.Keys -or $checked.Contains($name)){throw "Unexpected or duplicate ZIP name: $name"}
            if($entry.Length -le 0 -or $entry.Length -ge 50000000){throw "Invalid size: $name"}
            $target=Join-Path $Destination $name
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$target,$false)
            # A later test run may have rendered different mock times.
            if($name -like 'docs/*.png' -and !$FreshPreviews){
                $png=[IO.File]::ReadAllBytes($target)
                if($png.Length -lt 32 -or [BitConverter]::ToString($png,0,8) -ne '89-50-4E-47-0D-0A-1A-0A'){
                    throw "Bad preview: $name"
                }
            }else{
                Assert-SameFile $target (Join-Path $root $Manifest[$name])
            }
            $checked[$name]=$target
        }
    } finally { $zip.Dispose() }
    Write-Host "OK  SHA-256, exact ZIP manifest and contents: $([IO.Path]::GetFileName($Path)) ($($checked.Count) files)"
    return $checked
}
function Test-Binary([string]$Path){
    if([Diagnostics.FileVersionInfo]::GetVersionInfo($Path).FileVersion -ne "$version.0"){throw "Wrong version: $Path"}
    $check=Start-Process -FilePath $Path -WorkingDirectory ([IO.Path]::GetDirectoryName($Path)) -ArgumentList '--self-check' -PassThru -WindowStyle Hidden
    try {
        if(!$check.WaitForExit(20000)){ $check.Kill(); throw "Self-check timed out: $Path" }
        if($check.ExitCode -ne 0){throw "Self-check failed: $Path"}
    } finally { $check.Dispose() }
    Write-Host "OK  version and self-check: $([IO.Path]::GetFileName($Path))"
}

$scratch=Join-Path $root ('dist\verify-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $scratch)
try {
    $zip=Get-CheckedArtifact 'Portable-win-x64.zip'
    $portable=Test-PackageZip $zip $files.Portable (Join-Path $scratch '便携版 Portable')
    Test-Binary $portable['Laniakea-Portable.exe']
    $app=Get-CheckedArtifact 'win-x64.exe'
    Assert-SameFile $app $portable['Laniakea-Portable.exe']
    Test-Binary $app
    $addon=Get-CheckedArtifact 'Chrome.zip'
    $null=Test-PackageZip $addon $files.Chrome (Join-Path $scratch 'Chrome')
    if(!$SkipSource){
        $src=Get-CheckedArtifact 'Source.zip'
        $null=Test-PackageZip $src $files.Source (Join-Path $scratch 'source')
    }
    if(!$SkipSetup){
        $setup=Get-CheckedArtifact 'Setup-win-x64.exe'
        Assert-SameFile $setup (Join-Path $root 'dist\Laniakea-Setup.exe')
        Test-Binary $setup
        $msiDir=[IO.Directory]::CreateDirectory((Join-Path $scratch 'installer')).FullName
        & (Join-Path $PSScriptRoot 'Test-Installer.ps1') -SetupPath $setup -Version $version -Work $msiDir -Expected $portable
    }
    Write-Host "OK  Laniakea $version local release verified without installation"
} finally {
    $base=[IO.Path]::GetFullPath((Join-Path $root 'dist'))
    $actual=(Resolve-Path -LiteralPath $scratch).ProviderPath
    if([IO.Path]::GetDirectoryName($actual) -eq $base -and [IO.Path]::GetFileName($actual) -match '^verify-[0-9a-f]{32}$' -and
        !((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
