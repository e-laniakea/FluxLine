#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Deploy')]
param(
    [Parameter(Mandatory=$true,ParameterSetName='Package')][switch]$PackageOnly,
    [Parameter(ParameterSetName='Deploy')][switch]$Rotate
)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$base=Split-Path -Parent $PSScriptRoot
$wranglerVersion='4.173.1'
$files=@('scripts\Quick-Deploy.ps1','scripts\Deploy-Cloud.ps1','scripts\Portable-Node.ps1',
    'cloud\wrangler.jsonc','cloud\worker.mjs','cloud\protocol.mjs','cloud\viewer.html')

function Get-LaniakeaFile([string]$Relative) {
    $file=Join-Path $base $Relative
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {throw "缺少 $Relative。请解压完整压缩包。"}
    if ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "请使用普通文件，发现链接 $Relative"
    }
    return $file
}

# Packaging is offline and uses only public files from a fixed list.
function New-LaniakeaCloudPackage {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Add-Type -AssemblyName System.IO.Compression
    $version=(Get-Content -Raw -Encoding UTF8 -LiteralPath (Get-LaniakeaFile 'package.json') | ConvertFrom-Json).version
    if ($version -cnotmatch '\A3\.6\.(0|[1-9][0-9]{0,4})\z') {throw '版本格式不符合 3.6 发布要求。'}
    $name="Laniakea-$version"
    $exe=Get-LaniakeaFile "release\$name-win-x64.exe"
    $portable=Get-LaniakeaFile 'dist\Laniakea-Portable.exe'
    $exeHash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    if ($exeHash -ne (Get-FileHash -LiteralPath $portable -Algorithm SHA256).Hash -or
        (Get-Item -LiteralPath $portable).VersionInfo.FileVersion -ne "$version.0") {
        throw '请重新执行 npm.cmd run pack:release 并核对版本。'
    }
    $launcher=Get-LaniakeaFile 'scripts\开始部署.cmd'
    $manifest=$files+@('README.md','docs\DEPLOY.md','docs\PRIVACY.md','docs\QUICKSTART.md')
    foreach ($entry in $manifest) { [void](Get-LaniakeaFile $entry) }
    $out=Join-Path $base "release\$name-Cloud-win-x64.zip"
    $tmp=$out+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
    $zip=[IO.Compression.ZipFile]::Open($tmp,[IO.Compression.ZipArchiveMode]::Create)
    try {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$portable,'Laniakea-Portable.exe')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$launcher,'开始部署.cmd')
        foreach ($entry in $manifest) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Get-LaniakeaFile $entry),$entry.Replace('\','/'))
        }
    } finally { $zip.Dispose() }
    if (Test-Path -LiteralPath $out) {
        [IO.File]::Replace($tmp,$out,[System.Management.Automation.Language.NullString]::Value)
    } else { [IO.File]::Move($tmp,$out) }
    $hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $out).Hash
    [IO.File]::WriteAllLines("$out.sha256",[string[]]@(
        "$hash  $name-Cloud-win-x64.zip",
        "$exeHash  $name-win-x64.exe"
    ),[Text.Encoding]::ASCII)
    Write-Host "已生成 $out 及校验清单。"
}

function Test-LaniakeaTray {
    $running=$null
    try {return [Threading.Mutex]::TryOpenExisting('Local\Laniakea.Tray.v36',[ref]$running)}
    finally {if ($running) { $running.Dispose() }}
}

function Find-LaniakeaProgram([string]$Name) {
    $cmd=Get-Command -Name $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) {return $cmd.Source}
    return $null
}

function Get-LaniakeaWrangler([string]$Npm) {
    $dir=Join-Path $env:LOCALAPPDATA "Laniakea\Tools\wrangler-$wranglerVersion"
    $local=Join-Path $dir 'node_modules\.bin\wrangler.cmd'
    $global=Find-LaniakeaProgram 'wrangler.cmd'
    foreach ($candidate in @($local,$global)) {
        if ($candidate -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            $reported=& $candidate --version
            if ($LASTEXITCODE -eq 0 -and @($reported) -contains $wranglerVersion) {return $candidate}
        }
    }
    Write-Host "正在将 Wrangler $wranglerVersion 安装到当前用户的 Laniakea 工具目录…"
    [void][IO.Directory]::CreateDirectory($dir)
    Push-Location -LiteralPath $dir
    try {
        & $Npm install --prefix . --no-audit --no-fund --ignore-scripts --include=optional --save-exact --registry=https://registry.npmjs.org/ "wrangler@$wranglerVersion" | Out-Host
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $local -PathType Leaf)) {
            throw 'Wrangler 安装失败。请检查 npm 的网络访问。'
        }
        $reported=& $local --version
        if ($LASTEXITCODE -ne 0 -or @($reported) -notcontains $wranglerVersion) {throw 'Wrangler 版本校验失败。'}
    } finally { Pop-Location }
    return $local
}

function Get-LaniakeaSession([string]$Wrangler) {
    # whoami --json returns membership information, never request raw tokens.
    $saved=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        $info=(& $Wrangler whoami --json 2>$null | Out-String)
        $code=$LASTEXITCODE
    } finally { $ErrorActionPreference=$saved }
    if ($code -ne 0) {
        if ($info -match '"loggedIn"\s*:\s*false') {return $null}
        throw '无法确认 Cloudflare 授权状态，请检查网络后重试。'
    }
    try { $session=ConvertFrom-Json -InputObject $info } catch {throw 'Wrangler 未返回可识别的登录状态。'}
    if (!$session.loggedIn) {return $null}
    return $session
}

function Connect-LaniakeaCloud([string]$Wrangler) {
    $session=Get-LaniakeaSession $Wrangler
    if (!$session) {
        Write-Host '请在 Cloudflare 官网登录并确认 Wrangler 授权。'
        & $Wrangler login --scopes account:read user:read workers_scripts:write | Out-Host
        if ($LASTEXITCODE -ne 0) {throw '授权未完成，部署已停止。'}
        $session=Get-LaniakeaSession $Wrangler
        if (!$session) {throw '尚未成功登录 Cloudflare。'}
    }
    $accounts=@($session.accounts | Where-Object { $_.id -cmatch '\A[0-9A-Fa-f]{32}\z' })
    if (!$accounts.Count) {throw '未找到可用的 Cloudflare 账户。请完成注册后重试。'}
    if ($env:CLOUDFLARE_ACCOUNT_ID) {
        if ($accounts.id -notcontains $env:CLOUDFLARE_ACCOUNT_ID) {throw '当前登录不包含指定的 Cloudflare 账户。'}
        return
    }
    $index=1
    if ($accounts.Count -gt 1) {
        Write-Host '请选择自己的 Cloudflare 账户。更新已有部署时请选原账户。'
        for ($i=0; $i -lt $accounts.Count; ++$i) {
            $display=([string]$accounts[$i].name) -replace '[\p{C}]',''
            Write-Host ("{0}. {1}" -f ($i+1),$display)
        }
        if (![int]::TryParse((Read-Host '输入账户序号'),[ref]$index) -or $index -lt 1 -or $index -gt $accounts.Count) {
            throw '未选择有效账户。'
        }
    }
    $env:CLOUDFLARE_ACCOUNT_ID=$accounts[$index-1].id
}

if ($PackageOnly) { New-LaniakeaCloudPackage; return }
if (![Environment]::Is64BitOperatingSystem) {throw '需要 Windows x64。'}
Write-Host 'Laniakea · 部署到自己的 Cloudflare 账户'
Write-Host '本配置支持 Workers Free。请核对账户套餐，超出免费限制时同步可能暂停。'
Write-Host '电脑将加密上传最近的额度快照。持有配对链接的人可以查看额度并请求刷新。'
Write-Host '请先右键托盘图标退出旧版。已有 3.6 配置会继续使用，首次部署可能需要浏览器授权。'
foreach ($file in $files) { [void](Get-LaniakeaFile $file) }
if (Test-Path -LiteralPath (Join-Path $base '开始部署.cmd') -PathType Leaf) {
    [void](Get-LaniakeaFile '开始部署.cmd')
} else {
    [void](Get-LaniakeaFile 'scripts\开始部署.cmd')
}
while (Test-LaniakeaTray) {
    if ((Read-Host '请退出当前 3.6 托盘。退出后按回车继续，输入 Q 取消') -eq 'Q') {throw '部署已取消。'}
}
if ($Rotate -and (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Laniakea\3.6\cloud-pending.dpapi'))) {
    throw '上次部署未完成。请先运行一次普通部署，再重新轮换。'
}
. (Get-LaniakeaFile 'scripts\Portable-Node.ps1')
$previousPath=$env:PATH
$runtime=$null
$previousAccount=$env:CLOUDFLARE_ACCOUNT_ID
$previousMetrics=$env:WRANGLER_SEND_METRICS
$previousColor=$env:NO_COLOR
Push-Location -LiteralPath $base
try {
    $env:WRANGLER_SEND_METRICS='false'
    $env:NO_COLOR='1'
    $runtime=Initialize-LaniakeaNode
    $npm=$runtime.Npm
    if (Test-Path -LiteralPath (Join-Path $base 'Laniakea-Portable.exe') -PathType Leaf) {
        $exe=Get-LaniakeaFile 'Laniakea-Portable.exe'
    } else {
        [void](Get-LaniakeaFile 'scripts\build.cjs')
        Write-Host '检测到源码包，正在编译 Windows 程序…'
        & $npm run pack:exe | Out-Host
        if ($LASTEXITCODE -ne 0) { throw '请安装 Visual Studio Build Tools 及 .NET Framework 4.8 桌面开发工具，或改用 Releases 的 Cloud-win-x64.zip。' }
        $exe=Get-LaniakeaFile 'dist\Laniakea-Portable.exe'
    }
    $check=Start-Process -FilePath $exe -ArgumentList '--self-check' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode -ne 0) {throw '看板自检未通过，部署已停止。'}
    $cli=Get-LaniakeaWrangler $npm
    Connect-LaniakeaCloud $cli
    if (Test-LaniakeaTray) {throw '看板已被重新打开，请先退出后重试。'}
    Write-Host '正在部署独立的云端看板…'
    & (Get-LaniakeaFile 'scripts\Deploy-Cloud.ps1') -Wrangler $cli -Rotate:$Rotate
} finally {
    Pop-Location
    $env:PATH=$previousPath
    $env:CLOUDFLARE_ACCOUNT_ID=$previousAccount
    $env:WRANGLER_SEND_METRICS=$previousMetrics
    $env:NO_COLOR=$previousColor
    if ($runtime -and $runtime.Temporary) {
        try { Remove-LaniakeaNode $runtime.Temporary }
        catch { Write-Warning "临时工具目录仍在使用，可稍后清理 $($runtime.Temporary)" }
    }
}
Write-Host '部署完成。右键托盘图标选择「手机配对」，打开 Android 应用扫码配对。'
Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) -WindowStyle Normal
