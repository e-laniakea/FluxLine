# Share a fixed allowlist between the packer and verifier. Never glob a user's build folder.
function Get-LaniakeaHash([string]$Path){
    # Windows PowerShell invoked from npm may inherit a different module path.
    $stream=[IO.File]::OpenRead($Path)
    try {
        $sha=[Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}
function Get-LaniakeaFiles([string]$Root) {
    $portable=[ordered]@{'Laniakea-Portable.exe'='dist/Laniakea-Portable.exe'}
    $source=[ordered]@{}
    foreach($name in '先读我.txt','PRIVACY.md','browser/manifest.json','browser/worker.js',
        'browser/read-page.js','browser/grant-page.js','browser/star20.png','browser/star64.png','browser/star128.png',
        'browser/popup.html','browser/popup.css','browser/popup.js'){
        $portable[$name]=$name
        $source[$name]=$name
    }
    foreach($name in 'LICENSE','LICENSE.md','LICENSE.txt','NOTICE','THIRD_PARTY_NOTICES.md'){
        if(Test-Path -LiteralPath (Join-Path $Root $name) -PathType Leaf){
            $portable[$name]=$name
            $source[$name]=$name
        }
    }
    foreach($name in '.gitignore','README.md','Laniakea.csproj','package.json','package-lock.json','app.manifest','build.cjs',
        'assets/icon.ico','assets/star.png','assets/PackIcon.ps1','tools/Pack-Portable.ps1','tools/Release-Files.ps1',
        'tools/New-Installer.ps1','tools/Setup.cs','tools/Test-Release.ps1','tools/Test-Installer.ps1',
        'tests/read-page.test.cjs','tests/worker.test.cjs','tests/grant-page.test.cjs','tests/popup.test.cjs'){
        $source[$name]=$name
    }
    $groups=[ordered]@{
        '.'='BrowserLink ChatChart ChatPanel ChromeSetup DesktopOptions DesktopTheme ExtensionBundle GrantPanel Panel PanelActions PanelUpdates Program SetupPanel ThemeIcon Tray TrayBrowser TrayMenu TrayQueries TrayPlugin'
        'core'='AccountLabel AgyUsage BrowserMeter ChatUsage CodexClient GrantUsage Json ReleaseChannel Snapshot Sources TaskCounts UsageStore WebReadings'
        'tests'='AccountLabelTests AgyTests BrowserLinkTests BrowserMeterTests CodexClientTests DesktopTests GrantTests MenuTests OnboardingTests TaskCountsTests ThemeIconTests TrayStoreTests TrayTests TrialServices WebReadingsTests'
    }
    foreach($dir in $groups.Keys){
        $prefix=if($dir -eq '.') {''} else {"$dir/"}
        foreach($file in $groups[$dir].Split(' ')){
            $name=$prefix+$file+'.cs'
            $source[$name]=$name
        }
        # build.cjs compiles all .cs files in these directories. Refuse accidental additions.
        foreach($file in (Get-ChildItem -LiteralPath (Join-Path $Root $dir) -File -Filter '*.cs' -Force)){
            if(!$source.Contains($prefix+$file.Name)){throw "Review new build input before packaging: $($file.Name)"}
        }
    }
    foreach($name in 'welcome','welcome-light','browser','tray','tray-light','chat','chat-light','codex-only','chat-11'){
        $source["docs/$name.png"]="dist/checks/$name.png"
    }
    $addon=[ordered]@{}
    foreach ($key in $portable.Keys) {
        if ($key.StartsWith('browser/')) { $addon[$key.Substring(8)]=$portable[$key] }
    }
    return @{Portable=$portable;Source=$source;Chrome=$addon}
}
