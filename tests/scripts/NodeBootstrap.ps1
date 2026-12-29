#Requires -Version 5.1
# Standalone runtime checks. No Cloudflare settings, login or deployment.
[CmdletBinding()]
param([switch]$Online)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $root 'scripts\Portable-Node.ps1')
$originalPath=$env:PATH
$originalLocal=$env:LOCALAPPDATA
$testRoot=Join-Path $root ('obj\测试 Node '+[Guid]::NewGuid().ToString('N').Substring(0,8))
if (Test-Path -LiteralPath $testRoot) {throw 'Test folder already exists'}
$minimal="$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\WindowsPowerShell\v1.0"
function Assert-NodeFailure([scriptblock]$Action,[string]$Contains) {
    try {& $Action}
    catch {
        if ($_.Exception.Message.Contains($Contains)) {return}
        throw
    }
    throw "Expected failure containing $Contains"
}
function Test-PortableRuntime {
    $runtime=Initialize-LaniakeaNode
    try {
        if (!$runtime.Temporary -or !$runtime.Npm.StartsWith($runtime.Temporary+'\')) {throw 'Not the portable runtime'}
        if ((& node.exe --version) -cne "v$nodeRelease") {throw 'Wrong PATH version'}
        if ((& $runtime.Npm --version) -notmatch '^\d+\.\d+\.\d+$') {throw 'No npm'}
    } finally {
        $env:PATH=$minimal
        Remove-LaniakeaNode $runtime.Temporary
    }
    if (Test-Path -LiteralPath $runtime.Temporary) {throw 'Cleanup failed'}
}
try {
    $env:LOCALAPPDATA=$testRoot
    $dir=Get-LaniakeaToolRoot
    $cached=Join-Path $dir "$nodePackage.zip"
    $systemNode=Get-Command node.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $systemNpm=Get-Command npm.cmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($systemNode -and $systemNpm -and (Test-LaniakeaRuntime $systemNode.Source $systemNpm.Source)) {
        & {
            function Receive-LaniakeaNode {throw 'Unexpected network access'}
            $picked=Initialize-LaniakeaNode
            if ($picked.Temporary -or $picked.Npm -ne $systemNpm.Source -or $env:PATH -cne $originalPath) {throw 'PATH reuse failed'}
            'OK  existing x64 Node.js and npm reused, no download'
        }
    }
    $env:PATH=$minimal
    [IO.File]::WriteAllText($cached,'damaged cache')
    & {
        function Receive-LaniakeaNode([string]$Target) { [IO.File]::WriteAllText($Target,'damaged response') }
        Assert-NodeFailure { Initialize-LaniakeaNode } 'SHA-256'
        if ($env:PATH -cne $minimal -or (Get-ChildItem -LiteralPath $dir -Filter '*.part')) {throw 'Failed download leaked state'}
        'OK  damaged download rejected without executing or persisting it'
    }
    Assert-NodeFailure { Remove-LaniakeaNode $testRoot } '拒绝清理'
    Assert-NodeFailure { Expand-LaniakeaNode $cached $dir } 'SHA-256'
    & {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        Add-Type -AssemblyName System.IO.Compression
        $fixture=Join-Path $testRoot 'unsafe.zip'
        $zip=[IO.Compression.ZipFile]::Open($fixture,[IO.Compression.ZipArchiveMode]::Create)
        try { [void]$zip.CreateEntry("$nodePackage/../outside") } finally { $zip.Dispose() }
        # The fixture is trusted only inside this test scope.
        $nodeDigest=(Get-FileHash -LiteralPath $fixture -Algorithm SHA256).Hash
        Assert-NodeFailure { Expand-LaniakeaNode $fixture $dir } '无效路径'
        'OK  altered cache, unsafe ZIP path and cleanup outside runtime rejected'
    }
    if ($Online) {
        Test-PortableRuntime
        if (!(Test-LaniakeaNodeZip $cached)) {throw 'Missing verified ZIP'}
        & {
            function Receive-LaniakeaNode {throw 'Cache was not reused'}
            Test-PortableRuntime
        }
        'OK  first download, damaged cache recovery and offline reuse in Windows-only PATH'
    }
} finally {
    $env:PATH=$originalPath
    $env:LOCALAPPDATA=$originalLocal
    $expected=[IO.Path]::GetFullPath((Join-Path $root 'obj'))
    if ([IO.Path]::GetDirectoryName($testRoot) -eq $expected -and
        [IO.Path]::GetFileName($testRoot) -cmatch '\A测试 Node [a-f0-9]{8}\z' -and
        (Test-Path -LiteralPath $testRoot -PathType Container) -and
        !((Get-Item -LiteralPath $testRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($testRoot,$true)
    }
}
