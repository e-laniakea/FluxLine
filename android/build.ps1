# Windows x64. Dependencies: JDK 11+ and Android SDK Platform 34 / Build Tools 34+.
# Run from PowerShell with .\build.ps1. JAVA_HOME and ANDROID_HOME are supported.
[CmdletBinding()]
param(
    [string]$SdkDir = $env:ANDROID_HOME,
    [string]$JdkDir = $env:JAVA_HOME,
    [string]$BuildToolsDir,
    [string]$SigningDir = (Join-Path $env:LOCALAPPDATA 'FluxLine\AndroidDashboardSigning'),
    [switch]$RunTests,
    [switch]$TestOnly
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Find-ToolRoot([string[]]$Roots, [string]$RequiredFile) {
    foreach ($folder in $Roots) {
        if ($folder -and (Test-Path -LiteralPath (Join-Path $folder $RequiredFile) -PathType Leaf)) {
            return (Resolve-Path -LiteralPath $folder).Path
        }
    }
    throw "Missing Android build dependency $RequiredFile. Set JAVA_HOME and ANDROID_HOME or use -JdkDir, -SdkDir, -BuildToolsDir."
}

function Invoke-BuildTool([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$([System.IO.Path]::GetFileName($Program)) exited with code $LASTEXITCODE."
    }
}

$sdkPaths = @($SdkDir, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk")
$jdkPaths = @($JdkDir, "$env:ProgramFiles\Android\Android Studio\jbr")
$javaRoot = Join-Path $env:ProgramFiles 'Java'
if (Test-Path -LiteralPath $javaRoot -PathType Container) {
    $jdkPaths += @(Get-ChildItem -LiteralPath $javaRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -ExpandProperty FullName)
}
$javac = Get-Command javac.exe -ErrorAction SilentlyContinue
if ($javac) { $jdkPaths += Split-Path -Parent (Split-Path -Parent $javac.Source) }
$bin = Join-Path (Find-ToolRoot $jdkPaths 'bin\javac.exe') 'bin'
$platformPaths = @()
foreach ($folder in $sdkPaths) {
    if ($folder) {
        foreach ($api in @('35','34','36')) {
            $platformPaths += Join-Path $folder "platforms\android-$api"
            $platformPaths += Join-Path $folder "android-$api"
        }
    }
}
$platform = Find-ToolRoot $platformPaths 'android.jar'
$androidJar = Join-Path $platform 'android.jar'
$targetApi = if ($platform -match 'android-(\d+)$') { $Matches[1] } else { '34' }
$toolPaths = @($BuildToolsDir)
foreach ($folder in $sdkPaths) {
    if ($folder) {
        $installed = Get-ChildItem -LiteralPath (Join-Path $folder 'build-tools') -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and [Version]$_.Name -ge [Version]'34.0.0' } |
            Sort-Object { [Version]$_.Name } -Descending
        foreach ($version in $installed) { $toolPaths += $version.FullName }
        $toolPaths += Join-Path $folder 'android-14'
    }
}
$bt = Find-ToolRoot $toolPaths 'aapt2.exe'
$aapt = Join-Path $bt 'aapt2.exe'
$signer = Join-Path $bt 'lib\apksigner.jar'
$java = Join-Path $bin 'java.exe'
$manifest = Join-Path $PSScriptRoot 'AndroidManifest.xml'
$src = Join-Path $PSScriptRoot 'src'
$res = Join-Path $PSScriptRoot 'res'
$assets = Join-Path $PSScriptRoot 'assets'
$dist = Join-Path $PSScriptRoot 'dist'
$work = Join-Path $PSScriptRoot ('build\' + [Guid]::NewGuid().ToString('N'))
$classes = Join-Path $work 'classes'
$generated = Join-Path $work 'generated'
foreach ($dir in @($classes,$generated,$dist)) { [void][IO.Directory]::CreateDirectory($dir) }

# Compile only the ZXing sources used by the decoder to keep the APK small.
$zxing = Join-Path $PSScriptRoot 'build\deps\core-3.5.4-sources.jar'
$zxingHash = 'A611E3B63B661AEB2A81B8B4F4BDE2DAACE1E2976ADBB37917A674A0019C8FAC'
if (!(Test-Path -LiteralPath $zxing -PathType Leaf)) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($zxing))
    $download = Join-Path $work 'zxing.download'
    $uri = 'https://repo.maven.apache.org/maven2/com/google/zxing/core/3.5.4/core-3.5.4-sources.jar'
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $download -TimeoutSec 60
    if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $zxingHash) {throw 'ZXing download checksum failed.'}
    [IO.File]::Copy($download,$zxing,$false)
}
if ((Get-FileHash -LiteralPath $zxing -Algorithm SHA256).Hash -ne $zxingHash) {throw 'Cached ZXing checksum failed.'}
if (!(Test-Path -LiteralPath "$assets\ZXing-LICENSE.txt" -PathType Leaf)) {throw 'Missing ZXing license.'}

Write-Host "JDK $bin"
Write-Host "Android $androidJar"
Write-Host "Build tools $bt"
if ($RunTests -or $TestOnly) {
    $testClasses = Join-Path $work 'test-classes'
    [void][IO.Directory]::CreateDirectory($testClasses)
    Invoke-BuildTool "$bin\javac.exe" @('-encoding','UTF-8','-sourcepath',$zxing,'-d',$testClasses,
        "$src\com\fluxline\dashboard\ScanCode.java", "$PSScriptRoot\tests\ScanCodeTests.java",
        "$src\com\fluxline\dashboard\Dashboard.java", "$PSScriptRoot\tests\DashboardTests.java",
        "$src\com\fluxline\dashboard\Cloud.java", "$PSScriptRoot\tests\CloudTests.java")
    Invoke-BuildTool $java @('-cp',$testClasses,'com.fluxline.dashboard.DashboardTests')
    $vectors = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\checks'
    $cloudArgs = @('-cp',$testClasses,'com.fluxline.dashboard.CloudTests')
    if (Test-Path -LiteralPath "$vectors\sample.html") { $cloudArgs += $vectors }
    Invoke-BuildTool $java $cloudArgs
    Invoke-BuildTool $java @('-cp',$testClasses,'com.fluxline.dashboard.ScanCodeTests',$vectors)
    if ($TestOnly) { return }
}
Invoke-BuildTool $aapt @('compile','--dir',$res,'-o',"$work\resources.zip")
$link = @('link','-I',$androidJar,'--manifest',$manifest,'--java',$generated,
          '--min-sdk-version','26','--target-sdk-version',$targetApi,'-o',"$work\unsigned.apk")
if (Test-Path -LiteralPath $assets -PathType Container) { $link += @('-A',$assets) }
Invoke-BuildTool $aapt ($link + "$work\resources.zip")
function Confirm-Manifest([string]$Path) {
    $info = (Invoke-BuildTool $aapt @('dump','badging',$Path)) -join [Environment]::NewLine
    foreach ($required in "package: name='com.fluxline.dashboard'", "versionCode='10000'", "versionName='1.0.0'", "targetSdkVersion:'$targetApi'", "launchable-activity:") {
        if (!$info.Contains($required)) { throw "APK validation failed for $required." }
    }
    if (!$info.Contains("sdkVersion:'26'") -and !$info.Contains("minSdkVersion:'26'")) {
        throw "APK validation failed for minSdkVersion:'26'."
    }
    $permissions = (Invoke-BuildTool $aapt @('dump','permissions',$Path)) -join [Environment]::NewLine
    foreach ($expected in 'android.permission.INTERNET','android.permission.ACCESS_NETWORK_STATE','android.permission.CAMERA') {
        if (!$permissions.Contains($expected)) {throw "Missing Android permission metadata $expected"}
    }
    $matchesFound=[regex]::Matches($permissions,'android\.permission\.[A-Z_]+')
    foreach ($permission in $matchesFound) {
        if($permission.Value -notin @('android.permission.INTERNET','android.permission.ACCESS_NETWORK_STATE','android.permission.CAMERA')){
           throw "Unexpected Android permission"
        }
    }
    return $info
}
[void](Confirm-Manifest "$work\unsigned.apk")
$sources = @(Get-ChildItem -LiteralPath $src,$generated -Recurse -Filter '*.java' -File |
              Sort-Object FullName | Select-Object -ExpandProperty FullName)
$compiler = @('-encoding','UTF-8','-source','8','-target','8','-bootclasspath',
              "$bt\core-lambda-stubs.jar;$androidJar",'-sourcepath',$zxing,'-d',$classes)
Invoke-BuildTool "$bin\javac.exe" ($compiler + $sources)
Invoke-BuildTool "$bin\jar.exe" @('cf',"$work\code.jar",'-C',$classes,'.')
Invoke-BuildTool $java @('-cp',"$bt\lib\d8.jar",'com.android.tools.r8.D8','--release',
                         '--min-api','26','--lib',$androidJar,'--output',$work,"$work\code.jar")
# Append DEX without recompressing the Android resources table.
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$archive = [IO.Compression.ZipFile]::Open("$work\unsigned.apk",[IO.Compression.ZipArchiveMode]::Update)
try {
    $dex = @(Get-ChildItem -LiteralPath $work -Filter 'classes*.dex' -File)
    if (!$dex.Count) { throw "D8 produced no executable code." }
    foreach ($file in $dex) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$file.Name,
              [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
Invoke-BuildTool "$bt\zipalign.exe" @('-f','-p','4',"$work\unsigned.apk","$work\aligned.apk")

# Keep the keystore out of the source tree. DPAPI protects its random password under
# the current Windows account. Preserve this directory for future in-place updates.
Add-Type -AssemblyName System.Security
$SigningDir = [IO.Path]::GetFullPath($SigningDir)
if (($SigningDir + '\').StartsWith($PSScriptRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Keep the Android signing folder outside the source tree."
}
[void][IO.Directory]::CreateDirectory($SigningDir)
$store = Join-Path $SigningDir 'fluxline.p12'
$protected = Join-Path $SigningDir 'fluxline.dpapi'
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$previous = $env:FLUXLINE_DASHBOARD_STORE_PASS
try {
    if (Test-Path -LiteralPath $protected -PathType Leaf) {
        $secret = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($protected),$null,$scope)
    } else {
        if (Test-Path -LiteralPath $store) { throw "Restore the missing DPAPI password file before signing." }
        $secret = New-Object byte[] 36
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($secret) } finally { $rng.Dispose() }
        $sealed = [Security.Cryptography.ProtectedData]::Protect($secret,$null,$scope)
        [IO.File]::WriteAllBytes($protected,$sealed)
    }
    $env:FLUXLINE_DASHBOARD_STORE_PASS = [Convert]::ToBase64String($secret)
    [Array]::Clear($secret,0,$secret.Length)
    if (!(Test-Path -LiteralPath $store -PathType Leaf)) {
        Invoke-BuildTool "$bin\keytool.exe" @('-genkeypair','-keystore',$store,'-alias','fluxline',
               '-storetype','PKCS12','-keyalg','RSA','-keysize','3072','-sigalg','SHA256withRSA',
               '-dname','CN=FluxLine Dashboard Personal','-validity','10950','-storepass:env','FLUXLINE_DASHBOARD_STORE_PASS',
               '-keypass:env','FLUXLINE_DASHBOARD_STORE_PASS','-noprompt')
    }
    Invoke-BuildTool $java @('-jar',$signer,'sign','--ks',$store,'--ks-key-alias','fluxline',
        '--ks-pass','env:FLUXLINE_DASHBOARD_STORE_PASS','--key-pass','env:FLUXLINE_DASHBOARD_STORE_PASS',
        '--v4-signing-enabled','false','--out',"$work\FluxLine-Android.apk","$work\aligned.apk")
} finally { $env:FLUXLINE_DASHBOARD_STORE_PASS = $previous }

$signed = Join-Path $work 'FluxLine-Android.apk'
Invoke-BuildTool $java @('-jar',$signer,'verify','--verbose','--print-certs',$signed)
Invoke-BuildTool "$bt\zipalign.exe" @('-c','-p','4',$signed)
$badging = Confirm-Manifest $signed
Write-Host "OK  Internet, connectivity and optional camera permissions only."
if ((Get-Item -LiteralPath $signed).Length -ge 50000000) { throw "The APK must be under 50 MB." }
Write-Output $badging
$apk = Join-Path $dist 'FluxLine-Android.apk'
Copy-Item -LiteralPath $signed -Destination $apk -Force
Get-Item -LiteralPath $apk | Select-Object FullName,Length
Get-FileHash -LiteralPath $apk -Algorithm SHA256 | Format-List Hash
