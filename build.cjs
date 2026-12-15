'use strict';
const fs=require('node:fs'), path=require('node:path'), cp=require('node:child_process');
process.chdir(__dirname);
const csc=[process.env.CSC,...[process.env.ProgramFiles,process.env['ProgramFiles(x86)']].flatMap(base=>
 ['2022','2019','18'].flatMap(year=>['Community','Professional','Enterprise','BuildTools'].map(kind=>
 path.join(base,'Microsoft Visual Studio',year,kind,'MSBuild','Current','Bin','Roslyn','csc.exe'))))].find(f=>f&&fs.existsSync(f));
if(!csc)throw Error('Install Visual Studio Build Tools or specify CSC');
const refs=['System','System.Security','System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Web.Extensions','System.Xaml',
  ...['WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes'].map(name=>
    path.join(process.env.WINDIR,'Microsoft.NET','Framework64','v4.0.30319','WPF',name))];
const test=process.argv.includes('--test');
const setup=process.argv.includes('--setup');
fs.mkdirSync('dist',{recursive:true});
const channel=(process.env.LANIAKEA_REPOSITORY||'').trim();
if(channel&&(!/^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?\/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}$/.test(channel)||channel.includes('..')||/\.git$/i.test(channel)))
  throw Error('LANIAKEA_REPOSITORY must be a GitHub owner/repository, not a URL');
if(channel&&!test)fs.writeFileSync('dist/release.repo',channel,'utf8');
const dest=setup?'dist/Laniakea-Setup.exe':test?'dist/Check.exe':'dist/Laniakea-Portable.exe';
const files=dir=>fs.readdirSync(dir).filter(f=>f.endsWith('.cs')).sort().map(f=>path.join(dir,f));
function run(exe,args){const r=cp.spawnSync(exe,args,{stdio:'inherit',windowsHide:true});if(r.error)throw r.error;if(r.status!==0)process.exit(r.status??1);}
const version=require('./package.json').version;
const standalone=path.resolve('release','Laniakea-'+version+'-win-x64.exe');
function verifyStandalone(){
  if(!/^3\.6\.\d+$/.test(version)||require('./browser/manifest.json').version!==version)throw Error('Version mismatch');
  if(!fs.lstatSync(standalone).isFile()||!fs.readFileSync(standalone).equals(fs.readFileSync(dest)))throw Error('Portable EXE differs from build');
  run(standalone,['--self-check']);
  console.log('OK  self-contained portable EXE: '+standalone);
}
if(process.argv.includes('--verify-standalone')){
  verifyStandalone();
  process.exit(0);
}
if(setup){
  if(test)throw Error('Build installer and tests separately');
  const digest=f=>require('node:crypto').createHash('sha256').update(fs.readFileSync(f)).digest('hex').toUpperCase();
  const version=require('./package.json').version+'.0';
  if(!/^3\.6\.\d+\.0$/.test(version))throw Error('Installer version mismatch');
  const msi='dist/installer/Laniakea.msi';
  fs.writeFileSync('dist/installer/Payload.cs',`using System.Reflection;
[assembly:AssemblyVersion("${version}")]
[assembly:AssemblyFileVersion("${version}")]
namespace Laniakea { internal static class Payload {
    internal const string MsiHash="${digest(msi)}";
    internal const string AppHash="${digest('dist/Laniakea-Portable.exe')}";
} }`);
  run(csc,['/nologo','/utf8output','/codepage:65001','/langversion:7.3','/optimize+','/deterministic','/platform:x64',
    '/target:winexe','/win32manifest:app.manifest','/win32icon:assets/icon.ico','/out:'+dest,
    '/resource:'+msi+',Laniakea.msi','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
    'tools/Setup.cs','dist/installer/Payload.cs']);
  run(path.resolve(dest),['--self-check']);
  console.log(dest+' '+fs.statSync(dest).size+' bytes; embedded MSI SHA-256 verified');
  process.exit(0);
}
function compile(output,runner){
  const addon=['manifest.json','worker.js','read-page.js','grant-page.js','popup.html','popup.css','popup.js','star20.png','star64.png','star128.png'];
  run(csc,['/nologo','/utf8output','/codepage:65001','/langversion:7.3','/optimize+','/deterministic','/platform:x64',
    '/win32manifest:app.manifest','/win32icon:assets/icon.ico','/resource:assets/icon.ico,icon.ico',
    ...addon.map(name=>'/resource:browser/'+name+',browser.'+name),
    ...(channel&&!test?['/resource:dist/release.repo,release.repo']:[]),
    ...(runner?['/target:exe','/main:Laniakea.Tests']:['/target:winexe','/main:Laniakea.Program']),
    '/out:'+output,...refs.map(f=>'/reference:'+f+'.dll'),...files('.'),...files('core'),...(runner?files('tests'):[])]);
}
compile(dest,test);
const length=fs.statSync(dest).size;console.log(dest+' '+length+' bytes');
if(length>=50000000)throw Error('50 MB limit');
if(process.argv.includes('--standalone')){
  if(test)throw Error('Test runner cannot be distributed');
  fs.mkdirSync('release',{recursive:true});
  if(!fs.existsSync(standalone))fs.copyFileSync(dest,standalone,fs.constants.COPYFILE_EXCL);
  verifyStandalone();
}
if(test){
  // Test Chrome's redirected stdio with the production WinExe entry point.
  // The assembly name Check keeps both sides on a test-only named pipe.
  fs.mkdirSync('dist/host-check',{recursive:true});
  compile('dist/host-check/Check.exe',false);
  run(process.execPath,['tests/read-page.test.cjs']);
  run(process.execPath,['tests/worker.test.cjs']);
  run(process.execPath,['tests/popup.test.cjs']);
  run(process.execPath,['tests/grant-page.test.cjs']);
  run(path.resolve(dest),process.argv.slice(2));
}
