# Deployment uses Wrangler OAuth. Never put the seed or bearer token on the command line.
[CmdletBinding()]
param(
  [string]$Wrangler='wrangler.cmd',
  [switch]$Rotate,
  [switch]$StageOnly,
  [switch]$Activate
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$dir=Join-Path $env:LOCALAPPDATA 'Laniakea\3.6'
[void][IO.Directory]::CreateDirectory($dir)
$final=Join-Path $dir 'cloud-v1.dpapi'
$pending=Join-Path $dir 'cloud-pending.dpapi'
$utf8=[Text.UTF8Encoding]::new($false)
function Get-CloudKeyFile([string]$path) {
  $bytes=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($path),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  return $utf8.GetString($bytes) | ConvertFrom-Json
}
function Write-CloudKeyFile($cfg,[string]$path) {
  $data=$utf8.GetBytes((ConvertTo-Json -InputObject $cfg -Compress))
  $wrap=[Security.Cryptography.ProtectedData]::Protect($data,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  $temp=$path+'.'+[Guid]::NewGuid().ToString('N')
  [IO.File]::WriteAllBytes($temp,$wrap)
  if(Test-Path -LiteralPath $path){[IO.File]::Replace($temp,$path,[System.Management.Automation.Language.NullString]::Value)}else{[IO.File]::Move($temp,$path)}
}
function Get-B64Url([byte[]]$bytes) {return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')}
function New-LaniakeaSecret {
  $bytes=[byte[]]::new(32)
  $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
  try{$rng.GetBytes($bytes);return Get-B64Url $bytes}finally{$rng.Dispose()}
}
function Get-CloudDigest([string]$str,[switch]$Base64) {
  $sha=[Security.Cryptography.SHA256]::Create()
  try{
    $hash=$sha.ComputeHash($utf8.GetBytes($str))
    if($Base64){return Get-B64Url $hash}
    return [BitConverter]::ToString($hash).Replace('-','').ToLowerInvariant()
  }finally{$sha.Dispose()}
}
if($Activate){
  if(!(Test-Path -LiteralPath $pending)){throw 'No pending configuration.'}
  $cfg=Get-CloudKeyFile $pending
}else{
  if(Test-Path -LiteralPath $pending){
    $cfg=Get-CloudKeyFile $pending
  }elseif(Test-Path -LiteralPath $final){
    $cfg=Get-CloudKeyFile $final
    if($Rotate){$cfg.seed=New-LaniakeaSecret;$cfg.writer=New-LaniakeaSecret}
  }else{
    $cfg=[pscustomobject]@{name='laniakea-'+[Guid]::NewGuid().ToString('N').Substring(0,12);seed=New-LaniakeaSecret;writer=New-LaniakeaSecret;origin=''}
  }
  if($cfg.name -notmatch '^laniakea-[a-f0-9]{12}$'){throw 'Unexpected app name.'}
  Write-CloudKeyFile $cfg $pending
  $read=Get-CloudDigest ('laniakea-v1:read:'+$cfg.seed) -Base64
  $readHash=Get-CloudDigest $read
  $writeHash=Get-CloudDigest $cfg.writer
  $cloud=Join-Path (Split-Path -Parent $PSScriptRoot) 'cloud'
  $env:WRANGLER_SEND_METRICS='false'
  Push-Location -LiteralPath $cloud
  try{
    $previous=$ErrorActionPreference
    $ErrorActionPreference='Continue'
    $deploy=(& $Wrangler deploy --config wrangler.jsonc --name $cfg.name --var "READ_HASH:$readHash" --var "WRITE_HASH:$writeHash" 2>&1 | Out-String)
    $status=$LASTEXITCODE
    $ErrorActionPreference=$previous
    if($status -ne 0){
      $deploy -split "\r?\n" | Where-Object {$_ -notmatch 'READ_HASH|WRITE_HASH'} | Select-Object -Last 25
      throw 'Wrangler deployment failed. Rerun with the same account to resume.'
    }
    $m=[regex]::Match($deploy,'https://'+[regex]::Escape($cfg.name)+'\.[a-zA-Z0-9-]+\.workers\.dev\b')
    if(!$m.Success){throw 'Workers.dev address not found. Check the Cloudflare dashboard and rerun.'}
    $origin=$m.Value.ToLowerInvariant()
    if($cfg.origin -and $origin -ne $cfg.origin){throw 'Different Cloudflare account or domain. Local credentials were not replaced.'}
    $cfg.origin=$origin
    Write-CloudKeyFile $cfg $pending
    Write-Output 'Worker deployed with HTTPS and hashed credentials.'
  }finally{Pop-Location}
  if($StageOnly){return}
}
if($cfg.origin -notmatch '^https://laniakea-[a-f0-9]{12}\.[a-z0-9-]+\.workers\.dev$'){throw 'Missing deployment URL.'}
if(Test-Path -LiteralPath $final){[IO.File]::Replace($pending,$final,[System.Management.Automation.Language.NullString]::Value)}else{[IO.File]::Move($pending,$final)}
Write-Output 'Cloud settings activated for this Windows user. Restart Laniakea.'
