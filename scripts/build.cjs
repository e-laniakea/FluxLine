'use strict';
const fs=require('node:fs'), path=require('node:path'), cp=require('node:child_process');
process.chdir(path.resolve(__dirname,'..'));
const csc=[process.env.CSC,...[process.env.ProgramFiles,process.env['ProgramFiles(x86)']].flatMap(base=>
 ['2022','2019','18'].flatMap(year=>['Community','Professional','Enterprise','BuildTools'].map(kind=>
 path.join(base,'Microsoft Visual Studio',year,kind,'MSBuild','Current','Bin','Roslyn','csc.exe'))))].find(f=>f&&fs.existsSync(f));
if(!csc)throw Error('Install Visual Studio Build Tools or specify CSC');
const refs=['System','System.Security','System.Core','System.Drawing','System.Windows.Forms','System.Xml','System.Web.Extensions','System.Xaml',
  ...['WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes'].map(name=>
    path.join(process.env.WINDIR,'Microsoft.NET','Framework64','v4.0.30319','WPF',name))];
const test=process.argv.includes('--test');
fs.mkdirSync('dist',{recursive:true});
const dest=test?'dist/Check.exe':'dist/FluxLine-Portable.exe';
const files=dir=>fs.readdirSync(dir).filter(f=>f.endsWith('.cs')).sort().map(f=>path.join(dir,f));
function run(exe,args){const r=cp.spawnSync(exe,args,{stdio:'inherit',windowsHide:true});if(r.error)throw r.error;if(r.status!==0)process.exit(r.status??1);}
const version=require('../package.json').version;
const standalone=path.resolve('release','FluxLine-'+version+'-win-x64.exe');
function verifyStandalone(){
  if(!/^\d+\.\d+\.\d+$/.test(version))throw Error('Version mismatch');
  if(!fs.lstatSync(standalone).isFile()||!fs.readFileSync(standalone).equals(fs.readFileSync(dest)))throw Error('Portable EXE differs from build');
  run(standalone,['--self-check']);
  console.log('OK  self-contained portable EXE: '+standalone);
}
if(process.argv.includes('--verify-standalone')){
  verifyStandalone();
  process.exit(0);
}
function compile(output,runner){
  const readers=['read-page.js','grant-page.js'];
  run(csc,['/nologo','/utf8output','/codepage:65001','/langversion:7.3','/optimize+','/deterministic','/platform:x64',
    '/win32manifest:src/app.manifest','/win32icon:src/assets/icon.ico','/resource:src/assets/icon.ico,icon.ico',
    ...readers.map(name=>'/resource:src/readers/'+name+',readers.'+name),
    ...(runner?['/target:exe','/main:FluxLine.Tests']:['/target:winexe','/main:FluxLine.Program']),
    '/out:'+output,...refs.map(f=>'/reference:'+f+'.dll'),...files('src/app'),...files('src/core'),...(runner?files('tests/desktop'):[])]);
}
compile(dest,test);
const length=fs.statSync(dest).size;console.log(dest+' '+length+' bytes');
if(length>=50000000)throw Error('50 MB limit');
if(process.argv.includes('--standalone')){
  if(test)throw Error('Test runner cannot be distributed');
  fs.mkdirSync('release',{recursive:true});
  if(!fs.existsSync(standalone)||!fs.readFileSync(standalone).equals(fs.readFileSync(dest)))
    fs.copyFileSync(dest,standalone);
  verifyStandalone();
}
if(test){
  run(process.execPath,['tests/readers/read-page.test.cjs']);
  run(process.execPath,['tests/readers/grant-page.test.cjs']);
  run(path.resolve(dest),process.argv.slice(2));
}
