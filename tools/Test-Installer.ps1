# Offline check of a local build. Never run msiexec or install the package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SetupPath,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][System.Collections.IDictionary]$Expected
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Release-Files.ps1')
if (!(Test-Path -LiteralPath $Work -PathType Container) -or (Get-ChildItem -LiteralPath $Work -Force)) {
    throw 'Provide an empty directory for installer checks.'
}
$msi = Join-Path $Work 'Laniakea.msi'
$cab = Join-Path $Work 'Data.cab'
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($SetupPath))
$stream = $assembly.GetManifestResourceStream('Laniakea.msi')
if (!$stream) { throw 'Setup has no embedded MSI.' }
try {
    $output = [IO.File]::Open($msi,[IO.FileMode]::CreateNew)
    try { $stream.CopyTo($output) } finally { $output.Dispose() }
} finally { $stream.Dispose() }
$payload = $assembly.GetType('Laniakea.Payload',$true)
foreach ($field in 'MsiHash','AppHash') {
    $file = if ($field -eq 'MsiHash') { $msi } else { $Expected['Laniakea-Portable.exe'] }
    if ((Get-LaniakeaHash $file) -cne $payload.GetField($field,'Static,NonPublic').GetRawConstantValue()) {
        throw "Setup digest mismatch: $field"
    }
}

function Invoke-Msi($object,[string]$name,[object[]]$values=@(),[string]$kind='InvokeMethod') {
    for ($i=0; $i -lt $values.Length; $i++) { $values[$i]=$values[$i].PSObject.BaseObject }
    $object.GetType().InvokeMember($name,$kind,$null,$object,$values)
}
function Free-Msi($object) {
    if ($null -ne $object) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($object) }
}
# Read only fixed table and field names. StringData also formats integers.
function Read-Rows([string]$table,[string[]]$columns) {
    $view = $null
    try {
        $query = 'SELECT `'+($columns -join '`,`')+'` FROM `'+$table+'`'
        $view = Invoke-Msi $db OpenView @($query)
        [void](Invoke-Msi $view Execute)
        while ($null -ne ($record=Invoke-Msi $view Fetch)) {
            try {
                $fields = for ($i=1; $i -le $columns.Length; $i++) {
                    [string](Invoke-Msi $record StringData @($i) GetProperty)
                }
                $fields -join ':'
            } finally { Free-Msi $record }
        }
        [void](Invoke-Msi $view Close)
    } finally { Free-Msi $view }
}
function Assert-Rows([string]$table,[string[]]$columns,[string[]]$required,[switch]$Exact) {
    $rows = @(Read-Rows $table $columns)
    if ($Exact -and $rows.Count -ne $required.Length) { throw "Wrong MSI row count: $table" }
    foreach ($row in $required) {
        if ($rows -cnotcontains $row) { throw "Missing MSI row in ${table}: $row" }
    }
}
$installer=$db=$summary=$view=$record=$null
$keys = @{}
try {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = Invoke-Msi $installer OpenDatabase @($msi,0)
    $summary = Invoke-Msi $db SummaryInformation @(0) GetProperty
    if ((Invoke-Msi $summary Property @(7) GetProperty) -ne 'x64;1033' -or
        (Invoke-Msi $summary Property @(15) GetProperty) -ne 10) { throw 'Wrong MSI architecture or installation mode.' }
    $upgrade = '{840F7719-E330-4975-B740-8BCDE4B93F36}'
    Assert-Rows Property Property,Value @('ProductName:Laniakea 3.6',"ProductVersion:$Version","UpgradeCode:$upgrade")
    Assert-Rows Directory Directory,Directory_Parent,DefaultDir @(
        'ProgramsDir:LocalAppDataFolder:Programs','AppDir:ProgramsDir:LANIAK36|Laniakea-3.6','BrowserDir:AppDir:browser')
    Assert-Rows Component Component,Directory_,Attributes,KeyPath @(
        'Dashboard:AppDir:260:RegDashboard','Extension:BrowserDir:260:RegExtension') -Exact
    Assert-Rows Registry Registry,Root,Key,Name,Value,Component_ @(
        'RegDashboard:1:Software\Laniakea\Installer36:Dashboard:[AppDir]:Dashboard',
        'RegExtension:1:Software\Laniakea\Installer36:Extension:[BrowserDir]:Extension') -Exact
    Assert-Rows Shortcut Directory_,Component_,Target,WkDir 'ProgramMenuFolder:Dashboard:[#F01]:AppDir' -Exact
    Assert-Rows Upgrade UpgradeCode,VersionMin,VersionMax,Attributes,ActionProperty @(
        "${upgrade}::${Version}:512:PREVIOUS36","${upgrade}:${Version}::2:NEWER36") -Exact
    Assert-Rows LaunchCondition Condition @('Installed OR NOT NEWER36','Installed OR (VersionNT64 AND NOT ALLUSERS)')
    Assert-Rows CustomAction Action,Type,Source,Target 'ReleaseConnections:1106:F01:--remove-installed-connections' -Exact
    Assert-Rows InstallExecuteSequence Action,Condition,Sequence @(
        'FindRelatedProducts::25','LaunchConditions::100','InstallInitialize::1500','RemoveExistingProducts::1510',
        'ReleaseConnections:Installed AND REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE:2500',
        'RemoveRegistryValues::2600','RemoveShortcuts::3200','RemoveFiles::3500','InstallFiles::4000','InstallFinalize::6600')
    Assert-Rows Media DiskId,LastSequence,Cabinet "1:$($Expected.Count):#Data.cab" -Exact
    foreach ($row in Read-Rows File File,Component_,FileName,FileSize,Version,Attributes,Sequence) {
        $id,$component,$name,$length,$revision,$flags,$seq = $row -split ':'
        $path = ($name -split '\|')[-1]
        if ($component -ceq 'Extension') { $path = 'browser/'+$path }
        elseif ($component -cne 'Dashboard') { throw "Unknown component: $component" }
        elseif ($path -ceq 'FirstRun.txt') { $path = '先读我.txt' }
        $primary = $id -ceq 'F01'
        if ($id -cne ('F{0:00}' -f [int]$seq) -or [int]$seq -lt 1 -or [int]$seq -gt $Expected.Count -or
            $flags -ne 512 -or $primary -ne ($path -ceq 'Laniakea-Portable.exe') -or
            ($primary -and $revision -ne "$Version.0") -or $Expected.Keys -cnotcontains $path -or
            $keys.ContainsValue($path) -or (Get-Item -LiteralPath $Expected[$path]).Length -ne $length) {
            throw "Unexpected MSI file: $row"
        }
        $keys.Add($id,$path)
    }
    if ($keys.Count -ne $Expected.Count) { throw 'MSI file count mismatch.' }

    # ReadStream format 1 maps each byte to one Unicode character (0..255).
    $view = Invoke-Msi $db OpenView @('SELECT `Data` FROM `_Streams` WHERE `Name`=''Data.cab''')
    [void](Invoke-Msi $view Execute)
    $record = Invoke-Msi $view Fetch
    $length = Invoke-Msi $record DataSize @(1) GetProperty
    $content = Invoke-Msi $record ReadStream @(1,$length,1)
    $bytes = [Text.Encoding]::GetEncoding(28591).GetBytes($content)
    if ($bytes.Length -ne $length -or [BitConverter]::ToUInt16($bytes,28) -ne $keys.Count) { throw 'Invalid embedded cabinet.' }
    [IO.File]::WriteAllBytes($cab,$bytes)
    [void](Invoke-Msi $view Close)
} finally { Free-Msi $record; Free-Msi $view; Free-Msi $summary; Free-Msi $db; Free-Msi $installer }

# Request only the validated F01, F02, ... keys. Do not trust arbitrary archive paths.
foreach ($id in $keys.Keys) {
    $log = & "$env:SystemRoot\System32\expand.exe" "-F:$id" $cab $Work 2>&1
    $file = Join-Path $Work $id
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Cannot extract ${id}: $log" }
    if ((Get-LaniakeaHash $file) -ne (Get-LaniakeaHash $Expected[$keys[$id]])) {
        throw "MSI payload differs from portable ZIP: $($keys[$id])"
    }
}
Write-Output "OK  embedded MSI, upgrade and uninstall tables, $($keys.Count) cabinet file hashes"
