'use strict';
const assert=require('node:assert/strict'),vm=require('node:vm'),fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const read=file=>fs.readFileSync(path.join(__dirname,'..',file),'utf8');
const manifest=JSON.parse(read('browser/manifest.json'));
const id=crypto.createHash('sha256').update(Buffer.from(manifest.key,'base64')).digest('hex').slice(0,32)
  .replace(/./g,x=>String.fromCharCode(97+parseInt(x,16)));
assert.ok(read('ChromeSetup.cs').includes('chrome-extension://'+id+'/'));
assert.deepEqual(manifest.permissions,['nativeMessaging','scripting','alarms','background']);
assert.equal(manifest.action.default_popup,'popup.html');
assert.ok(manifest.name.includes(manifest.version));
assert.ok(read('browser/popup.html').includes('popup.css'));
function event(){return {addListener(fn){this.fire=fn;}};}
const replied=[],deleted=[],created=[],retries=[],badges=[],titles=[],controls=[];
const capabilities=[];
const normal={id:501,type:'normal',incognito:false,focused:true};
let room=[normal],forbidden=0,pendingWindows;
let testMode='',tab,port,pendingRead,pendingClose;
function deferred(){
  const task={};
  task.promise=new Promise(resolve=>{task.resolve=resolve;});
  return task;
}
const turn=()=>new Promise(resolve=>setImmediate(resolve));
const tabs={
  onActivated:event(),onDetached:event(),onMoved:event(),onRemoved:event(),onReplaced:event(),onUpdated:event(),
  async create(spec){
    assert.equal(spec.active,false);assert.equal(spec.windowId,501);
    if(testMode==='lostWindow')throw Error('No window with id: 501');
    if(spec.url.includes('platform.openai.com')){
      assert.deepEqual(manifest.content_scripts[0].matches,[spec.url]);
      assert.equal(manifest.host_permissions.some(h=>h.includes('openai.com')),false);
    }else assert.ok(manifest.host_permissions.includes(new URL(spec.url).origin+'/*'));
    created.push(spec.url);
    tab={...spec,id:created.length,status:'complete'};
    if(testMode==='redirect')tab.url='https://unrelated.invalid/';
    return {...tab};
  },
  async sendMessage(id,msg,opts){
    assert.equal(id,tab.id);assert.equal(msg.kind,'readGrants');assert.equal(opts.frameId,0);
    if(pendingRead)return pendingRead.promise;
    if(testMode==='taken')tabs.onActivated.fire({tabId:id});
    return {state:'ok',text:'ignored',rows:[{issued:'2026-01-01',expires:'',cents:100,total:250,id:'ignored'}]};
  },
  async get(id){
    assert.equal(id,tab.id);
    if(testMode==='lostAfterCreate'){room=[];throw Error('Window was closed');}
    return {...tab};
  },
  async remove(id){
    assert.equal(id,tab.id);deleted.push(id);
    if(pendingClose)await pendingClose.promise;
    tabs.onRemoved.fire(id);
  }
};
const windows={
  onCreated:event(),onRemoved:event(),
  async getAll(filter){
    assert.deepEqual({...filter,windowTypes:[...filter.windowTypes]},{windowTypes:['normal']});
    if(pendingWindows)return pendingWindows.promise;
    return structuredClone(room);
  },
  create(){forbidden++;throw Error('No window creation');},
  update(){forbidden++;throw Error('No window activation');},
  remove(){forbidden++;throw Error('No window close');}
};
const chrome={runtime:{id,getManifest:()=>manifest,getURL:file=>'chrome-extension://'+id+'/'+file,onMessage:event(),connectNative:name=>{
    assert.equal(name,'app.laniakea.quota.v36');
    port={onMessage:event(),onDisconnect:event(),disconnect(){},postMessage:msg=>
      (msg.type?controls:msg.capability?capabilities:replied).push({...msg})};
    return port;
  },onInstalled:event(),onStartup:event()},
  tabs,windows,action:{setTitle:async s=>titles.push(s.title),setBadgeText:async b=>badges.push(b.text)},
  alarms:{create(){},onAlarm:event()},scripting:{executeScript:async spec=>{
    assert.equal(spec.target.tabId,tab.id);
    assert.equal(spec.args[1],'be'.repeat(16));
    assert.equal(testMode==='redirect',false);
    if(pendingRead)return pendingRead.promise;
    if(testMode==='networkOnce'){testMode='';throw Error('Chrome error document');}
    if(testMode==='network')throw Error('unavailable');
    if(testMode==='login')return [{result:{state:'login',lines:[]}}];
    if(testMode==='touch')tabs.onActivated.fire({tabId:tab.id});
    if(testMode==='move')tabs.onMoved.fire(tab.id);
    return [{result:{lines:['Current usage 13% used','private@example.invalid'],accountName:'User Name',owner:'ab'.repeat(32)}}];
  }}};
const api=vm.createContext({chrome,crypto,URL,importScripts(){},readQuotaPage(){},clearTimeout,setTimeout(fn,ms){
  if([1800,4000,9000,20000].includes(ms)){retries.push(fn);return;}
  const t=setTimeout(fn,ms);t.unref();return t;
}});
vm.runInContext(read('browser/worker.js'),api);
const popup={id,url:chrome.runtime.getURL('popup.html')};
const control=msg=>new Promise(resolve=>chrome.runtime.onMessage.fire(msg,popup,resolve));
const settings={v:1,type:'settings',sources:11,paused:false,configured:true,codex:true,agy:false,busy:false,version:manifest.version,error:'',
  intervalMinutes:360,nextAt:1800000000000,lastAt:1799978400000,result:'已查 7/7'};
function ack(values={}){
  const last=controls.at(-1);
  assert.match(last.id,/^[a-f0-9]{32}$/);
  port.onMessage.fire({...settings,id:last.id,...values});
}
async function handshake(version=manifest.version){
  const silent=Number(version.split('.')[2])>=3;
  assert.equal(controls.at(-1).type,'getSettings');
  assert.ok(!titles.at(-1).includes('已连接'));
  const n=controls.length,initial=capabilities.length;
  assert.deepEqual(capabilities.at(-1),{v:1,capability:'grants'});
  ack({id:'INVALID'});
  assert.equal((await control({type:'refresh'})).connected,false,'ignore controls before handshake');
  assert.equal((await control({type:'openAccount'})).connected,false,'account panel needs a verified desktop');
  assert.equal(controls.length,n);
  assert.equal(capabilities.length,initial);
  ack({version});
  if(silent){
    const early=control({type:'refresh'});
    assert.equal(controls.length,n,'no controls before silentTabs is sent');
    assert.equal((await early).checking,true);
  }
  await turn();assert.ok(titles.at(-1).includes('已连接'));
  const expected=silent?[{v:1,capability:'silentTabs',windowAvailable:room.includes(normal)}]:[];
  assert.deepEqual(capabilities.slice(initial),expected);
}
async function testControls(){
  await handshake('3.6.5');
  const n=controls.length;
  for(const sender of [{id:'other',url:popup.url},{id,url:'https://example.invalid/'},{...popup,tab:{id:1}}]){
    assert.equal(chrome.runtime.onMessage.fire({type:'refresh'},sender,()=>assert.fail()),false);
    assert.equal(chrome.runtime.onMessage.fire({type:'openAccount'},sender,()=>assert.fail()),false);
  }
  for(const fields of [{url:'https://example.invalid/'},{sources:7},{page:'grants'},{independent:true},{id:'injected'}]){
    assert.equal(chrome.runtime.onMessage.fire({type:'openAccount',...fields},popup,()=>assert.fail()),false);
  }
  for(const sources of [16,-1,1.5,null,'2']){
    assert.ok((await control({type:'saveSettings',sources,paused:false})).error);
  }
  assert.equal(controls.length,n);
  const opened=control({type:'openAccount'});
  const panel=controls.at(-1);
  assert.deepEqual(panel,{v:1,id:panel.id,type:'openAccount'});
  ack({version:'3.6.5',profile:'ignored'});
  const panelSettings=await opened;
  assert.equal(panelSettings.error,'');
  assert.equal(panelSettings.profile,undefined);
  assert.equal(controls.length,n+1);
  assert.equal(created.length,0);
  assert.equal(forbidden,0);
  const reply=control({type:'saveSettings',sources:7,paused:true,other:'ignored'});
  const sent=controls.at(-1);
  assert.deepEqual(Object.keys(sent).sort(),['id','paused','sources','type','v']);
  assert.equal(sent.type,'saveSettings');assert.equal(sent.sources,7);assert.equal(sent.paused,true);
  ack({sources:7,paused:true,secret:'ignored'});
  const response=await reply;
  assert.equal(response.sources,7);assert.equal(response.paused,true);assert.ok(!response.secret);
  const refresh=control({type:'refresh',page:'grants'});
  assert.deepEqual(Object.keys(controls.at(-1)).sort(),['id','type','v']);
  ack({busy:true});
  assert.equal((await refresh).busy,true);
  const deploy={type:'saveSettings',sources:3,paused:false,intervalMinutes:17,deploy:true};
  const count=controls.length;
  for(const intervalMinutes of [4,1441,60.5,null,'30',NaN,Infinity]){
    assert.ok((await control({...deploy,intervalMinutes})).error);
  }
  assert.ok((await control({...deploy,deploy:'true'})).error);
  assert.equal(controls.length,count);
  // Account mode is a desktop-only choice. Popup data cannot turn it on.
  const applied=control({...deploy,independent:true,page:'grants',url:'https://invalid.test/'});
  const {v,id:requestId,...args}=controls.at(-1);
  assert.deepEqual(args,deploy);
  ack({...settings,sources:3,intervalMinutes:17,busy:true,independent:true,private:'ignored'});
  const data=await applied;
  assert.equal(data.intervalMinutes,17);
  assert.equal(data.error,'');
  assert.equal(data.result,settings.result);
  assert.equal(data.nextAt,settings.nextAt);
  assert.equal(data.lastAt,settings.lastAt);
  assert.equal(data.private,undefined);
  assert.equal(data.independent,true);
  for(const independent of [undefined,false,'true',1]){
    const fresh=control({type:'getSettings'});
    ack({independent});
    assert.ok(!(await fresh).independent,'only explicit desktop consent enables independent mode');
  }
  for(const intervalMinutes of [5,1440]){
    const set=control({...deploy,intervalMinutes,deploy:false});
    assert.ok(!('deploy' in controls.at(-1)));
    ack({intervalMinutes});
    assert.equal((await set).intervalMinutes,intervalMinutes);
  }
  const mismatch=control(deploy);
  ack({version:'3.6.1',intervalMinutes:undefined});
  assert.ok((await mismatch).error,'cannot accept an unconfirmed interval');
  const oldCount=controls.length;
  assert.ok((await control(deploy)).error,'old desktop cannot deploy');
  assert.match((await control({type:'openAccount'})).error,/3\.6\.5/);
  assert.equal(controls.length,oldCount);
  const old=control({type:'refresh'});
  ack({version:'3.6.1',intervalMinutes:undefined});
  assert.equal((await old).error,'','3.6.1 ordinary refresh remains available');
  assert.equal(created.length,0,'settings and refresh controls cannot directly open pages');
}
const send=async page=>{port.onMessage.fire({v:1,id:'ab'.repeat(16),page,salt:'be'.repeat(16)});await turn();};
async function disconnectDuringRead(page){
  const prior=port,before=replied.length;
  pendingRead=deferred();pendingClose=deferred();
  await send(page);
  assert.equal(replied.length,before);
  const snapshot=control({type:'getSettings'});
  ack({busy:true});assert.equal((await snapshot).busy,true,'handshake/control separate from page response');
  const interrupted=control({type:'saveSettings',sources:2,paused:true});
  const id=tab.id;
  prior.onDisconnect.fire();
  assert.equal((await interrupted).connected,false,'interrupted save must not report success');
  await turn();
  assert.equal(deleted.at(-1),id,'cancel must release the owned tab without waiting for a page response');
  assert.equal(retries.length,1);
  retries.shift()();
  await control({type:'reconnect'});
  chrome.alarms.onAlarm.fire({name:'laniakea-connect'});
  assert.equal(port,prior,'cannot accept a new connection during cleanup');
  pendingClose.resolve();pendingClose=null;
  await turn();
  assert.notEqual(port,prior);
  assert.equal(replied.length,before);
  assert.equal(capabilities.at(-1).capability,'grants');
  await handshake();
  const late=pendingRead;pendingRead=null;
  await send('storage');
  assert.equal(replied.at(-1).page,'storage','first request on new port must complete');
  assert.equal(replied.at(-1).state,'ok');
  late.resolve(page==='grants'?{state:'ok',rows:[]}:[{result:{state:'ok',lines:['late']}}]);
  await turn();
  assert.equal(replied.length,before+1,'a stale response must never be delivered');
}
async function testBackground(){
  const opened=created.length;
  const count=capabilities.length;
  testMode='lostWindow';
  await send('gemini');
  assert.equal(replied.at(-1).state,'noBrowser','losing the window before creation permits rescheduling');
  testMode='';
  room=[{id:77,type:'normal',incognito:true},{id:44,type:'popup'},{type:'normal',id:-1}];
  windows.onRemoved.fire(normal.id);
  await turn();
  assert.deepEqual(capabilities.slice(count),[{v:1,capability:'windowClosed'}]);
  await send('gemini');
  assert.equal(replied.at(-1).state,'noBrowser');
  room.forEach(w=>windows.onCreated.fire(w));
  room=[];
  chrome.alarms.onAlarm.fire({name:'laniakea-connect'});
  await send('grants');
  assert.equal(replied.at(-1).state,'noBrowser');
  assert.equal(created.length,opened);
  assert.equal(capabilities.length,count+1,'no duplicate windowClosed frames');
  room=[normal];windows.onCreated.fire(normal);await turn();
  assert.deepEqual(capabilities.at(-1),{v:1,capability:'windowReady'});
  // A stale enumeration cannot change an already-reopened window state.
  pendingWindows=deferred();windows.onRemoved.fire(45);
  const old=pendingWindows;pendingWindows=null;windows.onCreated.fire(normal);await turn();
  old.resolve([]);await turn();
  assert.equal(capabilities.length,count+2);
  room=[{type:'normal',id:58,incognito:true},{type:'normal',id:59,focused:false},normal];
  for(const key of ['gemini','notebook','credits','storage','flow','music','colab']){
    await send(key);
    assert.equal(replied.at(-1).state,'ok');
    assert.equal(deleted.at(-1),tab.id);
  }
  for(const reason of ['tab','window','windowTab']){
    room=[normal];windows.onCreated.fire(normal);await turn();
    pendingRead=deferred();
    await send('notebook');
    const queryId=tab.id;
    if(reason!=='tab')room=[];
    if(reason==='window')windows.onRemoved.fire(normal.id);
    else tabs.onRemoved.fire(queryId,{windowId:normal.id,isWindowClosing:reason==='windowTab'});
    await turn();
    assert.equal(replied.at(-1).state,reason==='tab'?'closed':'noBrowser');
    assert.ok(!deleted.includes(queryId));
    pendingRead.resolve([]);pendingRead=null;
    if(reason!=='tab')assert.equal(capabilities.at(-1).capability,'windowClosed');
  }
  room=[normal];testMode='lostAfterCreate';
  await send('flow');
  assert.equal(replied.at(-1).state,'noBrowser');
  testMode='';
  port.onDisconnect.fire();retries.shift()();
  await handshake('3.6.2');
  room=[normal];windows.onCreated.fire(normal);
  await turn();
  assert.equal(capabilities.at(-1).capability,'grants','legacy desktops must not receive new frames');
  await send('gemini');
  assert.equal(replied.at(-1).state,'ok');
  room=[];port.onDisconnect.fire();retries.shift()();
  await handshake('3.6.4');
  const prior=controls.length;
  assert.match((await control({type:'openAccount'})).error,/3\.6\.5/);
  assert.equal(controls.length,prior,'never send a new control to an older tray');
  port.onDisconnect.fire();retries.shift()();
  await handshake('3.6.3');
  assert.equal(capabilities.at(-1).windowAvailable,false);
  port.onDisconnect.fire();retries.shift()();
  await handshake();
  assert.equal(capabilities.at(-1).windowAvailable,false);
  assert.equal(forbidden,0);
}
(async()=>{
  await testControls();
  const list=vm.runInContext('Object.entries(pages)',api);
  assert.equal(list.length,12);
  for(const [key,url] of list){
    assert.ok(read('core/BrowserMeter.cs').includes('"'+url+'"'));
    await send(key);
    assert.equal(replied.at(-1).page,key);
    assert.equal(replied.at(-1).lines.length,1);
    assert.equal(replied.at(-1).owner,'ab'.repeat(32));
    assert.equal('salt' in replied.at(-1),false);
  }
  assert.equal(deleted.length,12);
  await send('https://unrelated.invalid/');assert.equal(created.length,12);
  testMode='touch';await send('gemini');assert.equal(replied.at(-1).state,'closed');
  testMode='redirect';await send('flow');assert.equal(replied.at(-1).state,'redirected');
  assert.equal(deleted.length,12);
  assert.equal(created.length,14);
  testMode='move';await send('flow');assert.equal(replied.at(-1).state,'closed');
  testMode='networkOnce';await send('flow');assert.equal(created.length,16);assert.equal(deleted.length,13);
  assert.equal(replied.at(-1).state,'network');
  await send('flow');assert.equal(replied.at(-1).lines.length,1);
  testMode='network';await send('usage');assert.equal(created.length,18);assert.equal(deleted.length,15);
  assert.equal(replied.at(-1).state,'network');
  testMode='login';await send('gemini');assert.equal(created.length,19);assert.equal(deleted.length,16);
  assert.equal(replied.at(-1).state,'login');
  assert.equal(capabilities[0].capability,'grants');
  testMode='';await send('grants');
  assert.equal(replied.at(-1).rows[0].cents,100);assert.equal(deleted.length,17);
  assert.ok(!JSON.stringify(replied.at(-1)).includes('ignored'));
  testMode='taken';await send('grants');assert.equal(replied.at(-1).state,'closed');assert.equal(deleted.length,17);
  testMode='';
  for(const page of ['gemini','grants']){
    await disconnectDuringRead(page);
    pendingRead=deferred();
    await send(page);
    const id=tab.id;
    tabs.onMoved.fire(id);
    await turn();
    assert.equal(replied.at(-1).state,'closed','a takeover must interrupt a stalled read');
    assert.ok(!deleted.includes(id),'leave a user-owned tab open');
    pendingRead.resolve();pendingRead=null;
  }
  await testBackground();
  for(let i=0;i<4;i++){
    chrome.runtime.lastError={message:'Specified native messaging host not found.'};
    port.onDisconnect.fire();delete chrome.runtime.lastError;
    assert.ok((await control({type:'getSettings'})).error.includes(manifest.version));
    assert.equal(retries.length,1);retries.shift()();
  }
  port.onDisconnect.fire();assert.equal(retries.length,0,'bounded retries before the alarm');
  await control({type:'reconnect'});await handshake();
  assert.ok(badges.length&&badges.every(b=>b===''),'no warning or progress badges');
  console.log('OK  popup account panel guard, deployment, interval, legacy handshake, reconnect, 12 tabs, silent window tracking, no created windows, takeover, cancel, no badge');
})().catch(e=>{console.error(e);process.exitCode=1;});
