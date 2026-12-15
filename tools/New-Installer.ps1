# Windows Installer 5 + MakeCab, no network access or third-party packages.
# Author the package only. Do not install it on the developer's machine.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][System.Collections.IDictionary]$Entries,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Work
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$msi = Join-Path $Work 'Laniakea.msi'
if ($Version -notmatch '^3\.6\.\d{1,5}$' -or ([version]$Version).Build -gt 65535) { throw 'Only 3.6.x uses this installer family.' }
if (Test-Path -LiteralPath $msi) { throw 'Use a fresh installer staging folder.' }
[void][IO.Directory]::CreateDirectory($Work)

# Use short, ASCII-only cabinet keys. Paths and filenames (including CJK
# source names) never become MakeCab directives or local build paths in MSI.
$files = @()
$ddf = @('.OPTION EXPLICIT','.Set CabinetNameTemplate=Data.cab','.Set DiskDirectory1=.',
    '.Set MaxDiskSize=0','.Set Cabinet=on','.Set Compress=on','.Set CompressionType=MSZIP',
    '.Set InfFileName=Data.inf','.Set RptFileName=Data.rpt')
foreach ($entry in $Entries.GetEnumerator()) {
    $name = [IO.Path]::GetFileName($entry.Key)
    if ($name -eq '先读我.txt') { $name='FirstRun.txt' }
    if ($name -notmatch '^[a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9]+)?$') { throw "Invalid file name: $name" }
    $component = if ($entry.Key.StartsWith('browser/')) {'Extension'} else {'Dashboard'}
    $seq = $files.Count+1
    $key = 'F'+$seq.ToString('00')
    $short = $key+[IO.Path]::GetExtension($name).Substring(0,[Math]::Min(4,[IO.Path]::GetExtension($name).Length))
    $source = Get-Item -LiteralPath (Join-Path $root $entry.Value)
    if ($source.PSIsContainer -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Bad source' }
    Copy-Item -LiteralPath $source.FullName -Destination (Join-Path $Work $key)
    $files += [PSCustomObject]@{ Id=$key; Name=$name; Short=$short; Component=$component; Size=$source.Length; Seq=$seq }
    $ddf += $key
}
if ($files[0].Name -ne 'Laniakea-Portable.exe') { throw 'Primary executable must be F01.' }
[IO.File]::WriteAllLines((Join-Path $Work 'Data.ddf'),[string[]]$ddf,[Text.Encoding]::ASCII)
Push-Location -LiteralPath $Work
try {
    $output = & "$env:SystemRoot\System32\makecab.exe" /F Data.ddf 2>&1
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath 'Data.cab')) { throw "Cabinet failed: $output" }
} finally { Pop-Location }

function Invoke-Msi($object,[string]$name,[object[]]$values=@(),[string]$kind='InvokeMethod') {
    # Pipeline output can be wrapped in a PSObject (not a BSTR / IDispatch).
    for($i=0;$i -lt $values.Length;$i++){
        if($null -ne $values[$i]) { $values[$i]=$values[$i].PSObject.BaseObject }
    }
    $object.GetType().InvokeMember($name,$kind,$null,$object,$values)
}
function Free-Msi($object) { if ($null -ne $object) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($object) } }
function Sql([string]$query,$record=$null) {
    $view = $null
    try {
        $view = Invoke-Msi $db 'OpenView' @($query)
        if ($null -eq $record) { Invoke-Msi $view 'Execute' } else { Invoke-Msi $view 'Execute' @($record) }
        Invoke-Msi $view 'Close'
    } catch { throw "MSI SQL: $query : $_" }
    finally { Free-Msi $view }
}
function Table([string]$name,[string]$columns,[string]$keys) {
    $fields = ($columns -split ',') | ForEach-Object { $_.Trim() -replace '^([A-Za-z0-9_]+) ', '`$1` ' }
    $primary = ($keys -split ',') | ForEach-Object { '`'+$_.Trim()+'`' }
    Sql ('CREATE TABLE `'+$name+'` ('+($fields -join ', ')+' PRIMARY KEY '+($primary -join ', ')+')')
}
function Insert([string]$table,[string]$columns,[object[]]$values) {
    $fields = ($columns -split ',') | ForEach-Object { '`'+$_.Trim()+'`' }
    $slots = $values | ForEach-Object { '?' }
    if (@($fields).Count -ne $values.Count) { throw "Bad MSI row for $table" }
    $record = Invoke-Msi $installer 'CreateRecord' @($values.Count)
    try {
        for ($index=0; $index -lt $values.Count; $index++) {
            $v=$values[$index]
            if ($null -eq $v) { continue }
            if ($v -is [int] -or $v -is [long]) { Invoke-Msi $record 'IntegerData' @(($index+1),[int]$v) 'SetProperty' }
            elseif ($v -is [IO.FileInfo]) { Invoke-Msi $record 'SetStream' @(($index+1),$v.FullName) }
            else { Invoke-Msi $record 'StringData' @(($index+1),[string]$v) 'SetProperty' }
        }
        Sql ('INSERT INTO `'+$table+'` ('+($fields -join ', ')+') VALUES ('+($slots -join ', ')+')') $record
    } finally { Free-Msi $record }
}
function GuidText { [guid]::NewGuid().ToString('B').ToUpperInvariant() }
$installer=$db=$summary=$null
try {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = Invoke-Msi $installer 'OpenDatabase' @([string]$msi,[int]3)
    $summary = Invoke-Msi $db 'SummaryInformation' @(12) 'GetProperty'
    $props = @{1=1252;2='Installation Database';3='Laniakea 3.6';4='Laniakea';7='x64;1033';9=(GuidText);14=500;15=10;18='Laniakea Pack';19=2}
    foreach($property in $props.GetEnumerator()) { Invoke-Msi $summary 'Property' @([int]$property.Key,$property.Value) 'SetProperty' }
    Invoke-Msi $summary 'Persist'
    $upgrade='{840F7719-E330-4975-B740-8BCDE4B93F36}'
    Table Property 'Property CHAR(72) NOT NULL, Value CHAR(0) NOT NULL LOCALIZABLE' 'Property'
    $metadata = [ordered]@{
        ProductName='Laniakea 3.6'; ProductVersion=$Version; Manufacturer='Laniakea'; ProductLanguage='1033';
        ProductCode=(GuidText); UpgradeCode=$upgrade; INSTALLLEVEL='1'; ARPNOMODIFY='1'; ARPNOREPAIR='1';
        ARPPRODUCTICON='Star.ico'; SecureCustomProperties='PREVIOUS36;NEWER36'
    }
    foreach($p in $metadata.GetEnumerator()){Insert Property 'Property,Value' @($p.Key,$p.Value)}
    Table Icon 'Name CHAR(72) NOT NULL, Data OBJECT NOT NULL' 'Name'
    Insert Icon 'Name,Data' @('Star.ico',(Get-Item -LiteralPath (Join-Path $root 'assets\icon.ico')))
    Table Directory 'Directory CHAR(72) NOT NULL, Directory_Parent CHAR(72), DefaultDir CHAR(255) NOT NULL LOCALIZABLE' 'Directory'
    Insert Directory 'Directory,DefaultDir' @('TARGETDIR','SourceDir')
    Insert Directory 'Directory,Directory_Parent,DefaultDir' @('LocalAppDataFolder','TARGETDIR','.')
    Insert Directory 'Directory,Directory_Parent,DefaultDir' @('ProgramsDir','LocalAppDataFolder','Programs')
    Insert Directory 'Directory,Directory_Parent,DefaultDir' @('AppDir','ProgramsDir','LANIAK36|Laniakea-3.6')
    Insert Directory 'Directory,Directory_Parent,DefaultDir' @('BrowserDir','AppDir','browser')
    Insert Directory 'Directory,Directory_Parent,DefaultDir' @('ProgramMenuFolder','TARGETDIR','.')
    Table Feature 'Feature CHAR(38) NOT NULL, Feature_Parent CHAR(38), Title CHAR(64) LOCALIZABLE, Description CHAR(255) LOCALIZABLE, Display SHORT, Level SHORT NOT NULL, Directory_ CHAR(72), Attributes SHORT NOT NULL' 'Feature'
    Insert Feature 'Feature,Title,Display,Level,Directory_,Attributes' @('Main','Laniakea',1,1,'AppDir',0)
    Table Component 'Component CHAR(72) NOT NULL, ComponentId CHAR(38), Directory_ CHAR(72) NOT NULL, Attributes SHORT NOT NULL, Condition CHAR(255), KeyPath CHAR(72)' 'Component'
    Table FeatureComponents 'Feature_ CHAR(38) NOT NULL, Component_ CHAR(72) NOT NULL' 'Feature_,Component_'
    Table Registry 'Registry CHAR(72) NOT NULL, Root SHORT NOT NULL, Key CHAR(255) NOT NULL LOCALIZABLE, Name CHAR(255) LOCALIZABLE, Value CHAR(0) LOCALIZABLE, Component_ CHAR(72) NOT NULL' 'Registry'
    Table RemoveFile 'FileKey CHAR(72) NOT NULL, Component_ CHAR(72) NOT NULL, FileName CHAR(255) LOCALIZABLE, DirProperty CHAR(72) NOT NULL, InstallMode SHORT NOT NULL' 'FileKey'
    foreach ($id in 'Dashboard','Extension') {
        $folder = if ($id -eq 'Dashboard') {'AppDir'} else {'BrowserDir'}
        $guid = if ($id -eq 'Dashboard') {'{2A82CBC6-9B4B-45C9-AE0A-276AC538E806}'} else {'{29C178E4-4224-409B-8CC6-CF49E351D0C8}'}
        Insert Component 'Component,ComponentId,Directory_,Attributes,KeyPath' @($id,$guid,$folder,260,('Reg'+$id))
        Insert Registry 'Registry,Root,Key,Name,Value,Component_' @(('Reg'+$id),1,'Software\Laniakea\Installer36',$id,('['+$folder+']'),$id)
        Insert FeatureComponents 'Feature_,Component_' @('Main',$id)
        Insert RemoveFile 'FileKey,Component_,DirProperty,InstallMode' @(('Empty'+$id),$id,$folder,2)
    }
    Table File 'File CHAR(72) NOT NULL, Component_ CHAR(72) NOT NULL, FileName CHAR(255) NOT NULL LOCALIZABLE, FileSize LONG NOT NULL, Version CHAR(72), Language CHAR(20), Attributes SHORT, Sequence SHORT NOT NULL' 'File'
    foreach($file in $files){
        $revision = if ($file.Seq -eq 1) {"$Version.0"} else {$null}
        Insert File 'File,Component_,FileName,FileSize,Version,Attributes,Sequence' @($file.Id,$file.Component,($file.Short+'|'+$file.Name),$file.Size,$revision,512,$file.Seq)
    }
    Table Media 'DiskId SHORT NOT NULL, LastSequence SHORT NOT NULL, DiskPrompt CHAR(64) LOCALIZABLE, Cabinet CHAR(255), VolumeLabel CHAR(32), Source CHAR(72)' 'DiskId'
    Insert Media 'DiskId,LastSequence,Cabinet' @(1,$files.Count,'#Data.cab')
    Insert _Streams 'Name,Data' @('Data.cab',(Get-Item -LiteralPath (Join-Path $Work 'Data.cab')))
    Table Shortcut 'Shortcut CHAR(72) NOT NULL, Directory_ CHAR(72) NOT NULL, Name CHAR(128) NOT NULL LOCALIZABLE, Component_ CHAR(72) NOT NULL, Target CHAR(72) NOT NULL, Arguments CHAR(255), Description CHAR(255) LOCALIZABLE, Hotkey SHORT, Icon_ CHAR(72), IconIndex SHORT, ShowCmd SHORT, WkDir CHAR(72), DisplayResourceDLL CHAR(255), DisplayResourceId SHORT, DescriptionResourceDLL CHAR(255), DescriptionResourceId SHORT' 'Shortcut'
    Insert Shortcut 'Shortcut,Directory_,Name,Component_,Target,Description,ShowCmd,WkDir' @('StartMenu','ProgramMenuFolder','LANIAK36|Laniakea 3.6','Dashboard','[#F01]','Laniakea 3.6',1,'AppDir')
    Table Upgrade 'UpgradeCode CHAR(38) NOT NULL, VersionMin CHAR(20), VersionMax CHAR(20), Language CHAR(255), Attributes LONG NOT NULL, Remove CHAR(255), ActionProperty CHAR(72) NOT NULL' 'UpgradeCode,VersionMin,VersionMax,Language,Attributes'
    Insert Upgrade 'UpgradeCode,VersionMax,Attributes,ActionProperty' @($upgrade,$Version,512,'PREVIOUS36')
    Insert Upgrade 'UpgradeCode,VersionMin,Attributes,ActionProperty' @($upgrade,$Version,2,'NEWER36')
    Table LaunchCondition 'Condition CHAR(255) NOT NULL, Description CHAR(255) NOT NULL LOCALIZABLE' 'Condition'
    Insert LaunchCondition 'Condition,Description' @('Installed OR NOT NEWER36','A newer Laniakea 3.6 version is installed.')
    Insert LaunchCondition 'Condition,Description' @('Installed OR (VersionNT64 AND NOT ALLUSERS)','This package requires 64-bit Windows and a per-user installation.')
    Table CustomAction 'Action CHAR(72) NOT NULL, Type SHORT NOT NULL, Source CHAR(72), Target CHAR(255), ExtendedType LONG' 'Action'
    # Deferred, user-context, non-fatal. Never call a downloaded command. On a
    # normal uninstall the EXE releases only its own matching Run/Chrome paths.
    Insert CustomAction 'Action,Type,Source,Target' @('ReleaseConnections',1106,'F01','--remove-installed-connections')
    $install = [ordered]@{
        FindRelatedProducts=25; LaunchConditions=100; CostInitialize=800; FileCost=900; CostFinalize=1000;
        InstallValidate=1400; InstallInitialize=1500; RemoveExistingProducts=1510; ProcessComponents=1600;
        UnpublishFeatures=1800; ReleaseConnections=2500; RemoveRegistryValues=2600; RemoveShortcuts=3200;
        RemoveFiles=3500; RemoveFolders=3600; CreateFolders=3700; InstallFiles=4000; CreateShortcuts=4500;
        WriteRegistryValues=5000; RegisterUser=6000; RegisterProduct=6100; PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600
    }
    $admin=[ordered]@{CostInitialize=800; FileCost=900; CostFinalize=1000; InstallValidate=1400; InstallInitialize=1500; InstallAdminPackage=3900; InstallFiles=4000; InstallFinalize=6600}
    foreach($name in 'InstallExecuteSequence','AdminExecuteSequence','InstallUISequence','AdminUISequence') {
        Table $name 'Action CHAR(72) NOT NULL, Condition CHAR(255), Sequence SHORT' 'Action'
        if ($name.EndsWith('UISequence')) { $sequence=[ordered]@{ExecuteAction=1300} }
        elseif ($name.StartsWith('Admin')) {$sequence=$admin} else {$sequence=$install}
        foreach($action in $sequence.GetEnumerator()){
            $condition=if($action.Key -eq 'ReleaseConnections'){'Installed AND REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE'}else{$null}
            Insert $name 'Action,Condition,Sequence' @($action.Key,$condition,$action.Value)
        }
    }
    Invoke-Msi $db 'Commit'
} finally { Free-Msi $summary; Free-Msi $db; Free-Msi $installer }
Write-Output "Built current-user Windows Installer package: $msi"