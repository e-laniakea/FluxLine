#Requires -Version 5.1
# Only the ZIP is cached. Verify it on every use and run a fresh private copy.
# Release and pinned checksum: https://nodejs.org/en/blog/release/v24.24.0
$nodeRelease='24.24.0'
$nodePackage="node-v$nodeRelease-win-x64"
$nodeDigest='97cde0e6f2bfc44422cdb37ea507ca06f257b8bd70852ee532d44684e46561fc'

function Test-LaniakeaRuntime([string]$Node,[string]$Npm,[string]$Required='') {
    if (!$Node -or !$Npm) { return $false }
    try {
        $info=& $Node -p 'process.versions.node+String.fromCharCode(32)+process.arch' 2>$null
        if ($LASTEXITCODE -ne 0 -or $info -notmatch '\A(\d+\.\d+\.\d+) x64\z') {return $false}
        $version=$Matches[1]
        if ([version]$version -lt [version]'22.19.0' -or ($Required -and $version -cne $Required)) {return $false}
        $npmInfo=& $Npm --version 2>$null
        return ($LASTEXITCODE -eq 0 -and $npmInfo -match '\A\d+\.\d+\.\d+\z')
    } catch { return $false }
}

function Get-LaniakeaToolRoot {
    $dir=[IO.Path]::GetFullPath($env:LOCALAPPDATA)
    foreach ($part in 'Laniakea','Tools') {
        $dir=Join-Path $dir $part
        $folder=[IO.Directory]::CreateDirectory($dir)
        if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw '请检查 Laniakea 工具目录中的链接。'}
    }
    return $dir
}

function Receive-LaniakeaNode([string]$Target) {
    Write-Host "正在从 nodejs.org 下载 Node.js $nodeRelease x64 便携版，约 38 MB…"
    $url="https://nodejs.org/dist/v$nodeRelease/$nodePackage.zip"
    $prior=[Net.ServicePointManager]::SecurityProtocol
    $client=New-Object Net.WebClient
    try {
        [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
        $client.DownloadFile($url,$Target)
    } catch {
        throw '无法下载 Node.js，请检查网络能否访问 https://nodejs.org/ 后重试。'
    } finally {
        $client.Dispose()
        [Net.ServicePointManager]::SecurityProtocol=$prior
    }
}

function Test-LaniakeaNodeZip([string]$Path) {
    if (!(Test-Path -LiteralPath $Path -PathType Leaf)) {return $false}
    if ((Get-Item -Force -LiteralPath $Path).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Node.js 压缩包不能是链接。'
    }
    return ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $nodeDigest)
}

function Expand-LaniakeaNode([string]$Path,[string]$Folder) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Add-Type -AssemblyName System.IO.Compression
    # Hash and extract from the same read-only handle. Do not trust an unpacked cache.
    $stream=[IO.File]::OpenRead($Path)
    try {
        if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $nodeDigest) {
            throw 'Node.js 压缩包 SHA-256 校验失败，部署已停止。'
        }
        $stream.Position=0
        $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            foreach ($entry in $archive.Entries) {
                $key=$entry.FullName.Replace('\','/')
                if (!$key.StartsWith("$nodePackage/",[StringComparison]::Ordinal) -or
                    $key -match '[:\x00]|//|(^|/)\.{1,2}(/|$)|[ .](/|$)') {
                    throw 'Node.js 压缩包含无效路径。'
                }
            }
            [IO.Compression.ZipFileExtensions]::ExtractToDirectory($archive,$Folder)
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
}

function Remove-LaniakeaNode([string]$Folder) {
    if (!$Folder) {return}
    $full=[IO.Path]::GetFullPath($Folder)
    if ([IO.Path]::GetDirectoryName($full) -ne (Get-LaniakeaToolRoot) -or
        [IO.Path]::GetFileName($full) -cnotmatch '\Atemp-node-[a-f0-9]{12}\z') {throw '拒绝清理工具目录外的路径。'}
    if (!(Test-Path -LiteralPath $full -PathType Container)) {return}
    if ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {throw '请检查临时目录链接。'}
    [IO.Directory]::Delete($full,$true)
}

function Initialize-LaniakeaNode {
    $node=Get-Command -Name node.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    $npm=Get-Command -Name npm.cmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($node -and $npm -and (Test-LaniakeaRuntime $node.Source $npm.Source)) {
        Write-Host '正在使用已安装的 Node.js 和 npm。'
        return [pscustomobject]@{Npm=$npm.Source; Temporary=''}
    }

    $dir=Get-LaniakeaToolRoot
    $zip=Join-Path $dir "$nodePackage.zip"
    if (!(Test-LaniakeaNodeZip $zip)) {
        $download=Join-Path $dir ([Guid]::NewGuid().ToString('N')+'.part')
        try {
            Receive-LaniakeaNode $download
            if (!(Test-LaniakeaNodeZip $download)) {throw 'Node.js 下载文件 SHA-256 校验失败，部署已停止。'}
            if ([IO.File]::Exists($zip)) {
                [IO.File]::Replace($download,$zip,[System.Management.Automation.Language.NullString]::Value)
            } else {
                [IO.File]::Move($download,$zip)
            }
        } finally { if ([IO.File]::Exists($download)) {[IO.File]::Delete($download)} }
    }
    Write-Host "正在校验并准备 Node.js $nodeRelease 便携版…"
    $temp=Join-Path $dir ('temp-node-'+[Guid]::NewGuid().ToString('N').Substring(0,12))
    if (Test-Path -LiteralPath $temp) {throw '临时目录冲突，请重试。'}
    $priorPath=$env:PATH
    try {
        Expand-LaniakeaNode $zip $temp
        $bin=Join-Path $temp $nodePackage
        $npmPath=Join-Path $bin 'npm.cmd'
        $env:PATH=$bin+';'+$priorPath
        if (!(Test-LaniakeaRuntime (Join-Path $bin 'node.exe') $npmPath $nodeRelease)) {throw 'Node.js 便携版自检失败，请检查系统限制。'}
        return [pscustomobject]@{Npm=$npmPath; Temporary=$temp}
    } catch {
        $env:PATH=$priorPath
        Remove-LaniakeaNode $temp
        throw
    }
}
