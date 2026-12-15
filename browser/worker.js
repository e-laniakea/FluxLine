'use strict';
importScripts('read-page.js');

// Only these routes can be opened. The desktop cannot provide a URL or a script.
const pages=Object.freeze({
  gemini:'https://gemini.google.com/usage',
  notebook:'https://notebook.google.com/',
  credits:'https://one.google.com/ai/activity',
  storage:'https://one.google.com/storage',
  flow:'https://flow.google.com/',
  music:'https://www.flowmusic.app/settings',
  colab:'https://colab.research.google.com/notebooks/pro.ipynb',
  usage:'https://aistudio.google.com/usage?timeRange=last-28-days',
  limits:'https://aistudio.google.com/rate-limit?timeRange=last-28-days',
  billing:'https://aistudio.google.com/billing',
  studio:'https://aistudio.google.com/prompts/new_chat',
  build:'https://aistudio.google.com/apps'
});
const grantURL='https://platform.openai.com/settings/organization/billing/credit-grants';
function accepts(page,url){
  if(page==='grants')return url===grantURL;
  try{
    const here=new URL(url),goal=new URL(pages[page]);
    const route=x=>x.pathname.replace(/^\/u\/\d+\//,'/').replace(/\/$/,'');
    return here.origin===goal.origin&&!here.username&&!here.password&&route(here)===route(goal)&&
      (!goal.search||(here.searchParams.getAll('timeRange').length===1&&here.searchParams.get('timeRange')==='last-28-days'));
  }catch{return false;}
}
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
let link=null,active=null,ready=false;
// Never create a window or use an implicit tabs.create target. Even when the
// extension runs in the background, wait until the user has a normal window.
let windowWatch=null;
const eligible=w=>w?.type==='normal'&&!w.incognito&&Number.isInteger(w.id)&&w.id>=0;
async function ordinaryWindows(){
  if(chrome.extension?.inIncognitoContext)return [];
  try{return (await chrome.windows.getAll({windowTypes:['normal']})).filter(eligible);}
  catch{return [];}
}
async function syncWindows(){
  const watch=windowWatch;
  if(!watch)return;
  const seq=++watch.seq;
  const available=(await ordinaryWindows()).length>0;
  // Window changes and reconnections may overlap a pending enumeration.
  if(watch!==windowWatch||seq!==watch.seq||watch.port!==link||watch.available===available)return;
  const first=watch.available===undefined;
  watch.available=available;
  try{
    watch.port.postMessage(first?{v:1,capability:'silentTabs',windowAvailable:available}:
      {v:1,capability:available?'windowReady':'windowClosed'});
  }catch{disconnect(watch.port);}
}
function release(id,windowLost=false){
  if(active?.id===id&&!active.closing&&!active.touched){
    active.touched=true;
    active.windowLost=windowLost;
    active.stop();
  }
}
chrome.windows.onCreated.addListener(w=>{
  if(!eligible(w))return;
  if(!link)connect();else void syncWindows();
});
chrome.windows.onRemoved.addListener(id=>{
  if(active?.window===id)release(active.id,true);
  void syncWindows();
});
chrome.tabs.onActivated.addListener(a=>release(a.tabId));
chrome.tabs.onRemoved.addListener((id,info)=>release(id,info?.isWindowClosing===true));
chrome.tabs.onDetached.addListener(id=>release(id));
chrome.tabs.onMoved.addListener(id=>release(id));
chrome.tabs.onReplaced.addListener((added,removed)=>release(removed));

// Chrome does not expose cancellation for in-page work. Stop waiting for it
// immediately on disconnect or takeover, and ignore any late response.
const timedOut=Symbol('timeout');
async function readOrStop(work,operation,ms){
  let timer;
  try{
    return await Promise.race([operation,work.stopped,new Promise(resolve=>{
      timer=setTimeout(()=>resolve(timedOut),Math.max(0,ms));
    })]);
  }finally{clearTimeout(timer);}
}
async function getOwned(work){
  if(work.touched||active!==work)return null;
  let tab;
  try{tab=await chrome.tabs.get(work.id);}catch{
    // A failed lookup can precede the tab/window removal event.
    const open=await ordinaryWindows();
    if(!work.touched)release(work.id,!open.some(w=>w.id===work.window));
    return null;
  }
  if(tab.active||tab.incognito||tab.pinned||tab.windowId!==work.window||work.touched||active!==work){
    work.touched=true;return null;
  }
  return tab;
}
// This route uses a static isolated script, without granting scripting access
// to the rest of the Platform site. Chrome may omit Tab.url for this route.
async function readGrantTab(work,port,stopAt){
  let seen=false;
  while(link===port&&Date.now()<stopAt){
    const tab=await getOwned(work);
    if(!tab||link!==port)return {state:'closed'};
    if(tab.url&&tab.url!=='about:blank'&&!accepts('grants',tab.url)&&!tab.pendingUrl)
      return {state:'redirected'};
    let result;
    try{
      result=await readOrStop(work,chrome.tabs.sendMessage(work.id,{kind:'readGrants'},{frameId:0}),stopAt-Date.now());
    }catch{}
    if(link!==port||!await getOwned(work))return {state:'closed'};
    if(result===timedOut)return {state:'timeout'};
    if(result){
      seen=true;
      if(result.state==='ok'&&Array.isArray(result.rows)&&result.rows.length<=200){
        const rows=result.rows.map(({issued,expires,cents,total})=>({issued,expires,cents,total}));
        if(rows.some(r=>!Number.isSafeInteger(r.cents)||!Number.isSafeInteger(r.total)||
          !/^\d{4}-\d\d-\d\d$/.test(r.issued)||!(r.expires===''||/^\d{4}-\d\d-\d\d$/.test(r.expires))))
          return {state:'invalid'};
        return {state:'ok',rows};
      }
      if(['login','invalid','unavailable','noBilling'].includes(result.state))return {state:result.state};
    }
    await Promise.race([work.stopped,delay(700)]);
  }
  return {state:seen?'timeout':'unavailable'};
}
async function query(page,port,stopAt,salt){
  const work={touched:false,id:null};
  work.stopped=new Promise(resolve=>{work.stop=resolve;});
  active=work;
  try{
    const open=await Promise.race([work.stopped,ordinaryWindows()]);
    const target=open?.find(w=>w.focused)||open?.[0];
    if(!target||link!==port||work.touched)return {state:'noBrowser'};
    work.window=target.id;
    // Always wait for create to return the tab ID so cancellation can clean up.
    let created;
    try{
      created=await chrome.tabs.create({active:false,windowId:target.id,url:page==='grants'?grantURL:pages[page]});
    }catch{
      // The last window can disappear between selecting it and opening a tab.
      return {state:'noBrowser'};
    }
    work.id=created.id;
    if(created.active||created.incognito||!Number.isInteger(work.id)){work.touched=true;return {state:'closed'};}
    if(page==='grants')return await readGrantTab(work,port,stopAt);
    const started=Date.now(),deadline=Math.min(started+13500,stopAt);
    while(link===port&&Date.now()<deadline){
      const tab=await getOwned(work);
      if(!tab||link!==port)return {state:'closed'};
      if(!tab.pendingUrl&&(tab.status==='complete'||(accepts(page,tab.url)&&Date.now()-started>=3000))){
        if(!accepts(page,tab.url))return {state:'redirected'};
        // Only the main, isolated execution world of the tab just created.
        const result=await readOrStop(work,
          chrome.scripting.executeScript({target:{tabId:work.id},injectImmediately:true,func:readQuotaPage,args:[page,salt]}).catch(()=>[]),
          Math.min(21000,stopAt-Date.now()));
        if(link!==port||work.touched)return {state:'closed'};
        const after=await getOwned(work);
        if(!after||!accepts(page,after.url)||after.pendingUrl)return {state:'closed'};
        if(result===timedOut)return {state:'timeout'};
        const data=result[0]?.result;
        if(!data)return {state:'network'};
        const lines=Array.isArray(data.lines)?data.lines.filter(s=>typeof s==='string'&&s.length<=180&&!/[@]|:\/\//.test(s)).slice(0,1500):[];
        const accountName=typeof data.accountName==='string'&&data.accountName.length<=80&&!data.accountName.includes('@')?data.accountName:'';
        const owner=typeof data.owner==='string'&&/^[0-9a-f]{64}$/.test(data.owner)?data.owner:'';
        return {lines,accountName,owner,state:data.state||(lines.length?'ok':'unavailable')};
      }
      await Promise.race([work.stopped,delay(260)]);
    }
    return {state:'timeout'};
  } finally {
    try{
      const tab=Number.isInteger(work.id)?await getOwned(work):null;
      if(tab&&!work.touched&&((page==='grants'&&!tab.url&&!tab.pendingUrl)||
        (accepts(page,tab.pendingUrl||tab.url)&&(!tab.url||accepts(page,tab.url))))){
        work.closing=true;
        await chrome.tabs.remove(work.id);
      }
    }catch{}
    if(active===work)active=null;
    if(work.reconnect)connect();
    if(work.touched)return {state:work.windowLost?'noBrowser':'closed'};
  }
}
function indicate(status){
  chrome.action.setTitle({title:'Laniakea · '+status}).catch(()=>{});
  chrome.action.setBadgeText({text:''}).catch(()=>{});
}
async function receive(request,port){
  if(link!==port||!request||request.v!==1)return;
  // A user can open the popup or pause automatic work during a long page read.
  if(request.type==='settings'){acceptSettings(request);return;}
  if(typeof request.page!=='string'||(!Object.hasOwn(pages,request.page)&&request.page!=='grants')||
    typeof request.id!=='string'||!/^[a-f0-9]{32}$/.test(request.id)||active)return;
  indicate('正在后台查询额度');
  let data;
  try{
    // One request, one inactive tab. Only the dashboard can queue a retry.
    const stopAt=Date.now()+(request.page==='grants'?75000:34000);
    const salt=typeof request.salt==='string'&&/^[0-9a-f]{32}$/.test(request.salt)?request.salt:'';
    data=await query(request.page,port,stopAt,salt);
  }catch{data={state:'unavailable'};}
  if(link!==port)return;
  if(data.state==='noBrowser')void syncWindows();
  try{port.postMessage({v:1,id:request.id,page:request.page,...data});}
  catch{disconnect(port);return;}
  indicate(ready?'已连接本机看板':'正在检测看板');
}

const fallback='请启动或更新 Laniakea '+chrome.runtime.getManifest().version;
const pending=new Map();
const validMask=n=>Number.isInteger(n)&&n>=0&&n<=15;
const validInterval=n=>Number.isInteger(n)&&n>=5&&n<=1440;
const timestamp=n=>Number.isSafeInteger(n)&&n>0&&n<=8640000000000000?n:0;
let retry=0,retryTimer,diagnostic=fallback,currentSettings=null;
function unavailable(){
  return {connected:false,checking:!!link,error:link?'正在检测本机看板…':diagnostic};
}
function acceptSettings(msg){
  const call=pending.get(msg.id);
  if(!call||!validMask(msg.sources)||!['paused','configured','codex','agy','busy'].every(key=>typeof msg[key]==='boolean')||
      typeof msg.version!=='string'||!/^3\.6\.\d+$/.test(msg.version)||typeof msg.error!=='string')return;
  clearTimeout(call.timer);pending.delete(msg.id);
  if(!ready){
    // connectNative returns a Port even when the native host is missing.
    // Only our correlated settings handshake proves the tray is running.
    ready=true;retry=0;
    // Older desktops reject unrecognized frames. Send capabilities only
    // after a correlated settings reply confirms a compatible tray version.
    if(Number(msg.version.split('.')[2])>=3){
      windowWatch={port:link,seq:0};
      void syncWindows();
    }
    indicate(active?'正在后台查询额度':'已连接本机看板');
  }
  const {sources,paused,configured,codex,agy,busy,version}=msg;
  const data={connected:true,sources,paused,configured,codex,agy,busy,version};
  if(msg.independent===true)data.independent=true;
  if(msg.signingIn===true)data.signingIn=true;
  if(validInterval(msg.intervalMinutes)){
    data.intervalMinutes=msg.intervalMinutes;
    data.nextAt=timestamp(msg.nextAt);
    data.lastAt=timestamp(msg.lastAt);
    data.result=typeof msg.result==='string'?msg.result.slice(0,100):'';
  }
  currentSettings=data;
  const mismatch=call.intervalMinutes!==undefined&&call.intervalMinutes!==data.intervalMinutes;
  call.reply({...data,error:msg.error.slice(0,100)||(mismatch?'看板未确认刷新间隔，请检查版本后重试。':'')});
}
function control(type,args,reply){
  const port=link,id=crypto.randomUUID().replaceAll('-','');
  const timer=setTimeout(()=>{
    if(pending.has(id)&&link===port)disconnect(port,'看板响应超时。'+fallback);
  },10000);
  pending.set(id,{timer,reply,intervalMinutes:args.intervalMinutes});
  try{port.postMessage({v:1,type,id,...args});}catch{disconnect(port);}
}
function disconnect(port,error=fallback){
  if(link!==port)return;
  link=null;ready=false;diagnostic=error;currentSettings=null;windowWatch=null;
  active?.stop();
  for(const call of pending.values()){clearTimeout(call.timer);call.reply(unavailable());}
  pending.clear();
  try{port?.disconnect();}catch{}
  indicate('等待本机看板');
  // Short retries for startup order and cancellations. The minute alarm also
  // wakes a suspended service worker without repeatedly launching a missing host.
  const backoff=[1800,4000,9000,20000];
  if(retry<backoff.length)retryTimer=setTimeout(connect,backoff[retry++]);
}
function connect(){
  if(link)return;
  // Defer timer, alarm and user reconnects until the previous tab is settled.
  if(active){active.reconnect=true;return;}
  clearTimeout(retryTimer);
  let port;
  try{port=chrome.runtime.connectNative('app.laniakea.quota.v36');}
  catch{disconnect(null);return;}
  link=port;
  indicate('正在检测看板');
  port.onMessage.addListener(req=>{void receive(req,port);});
  port.onDisconnect.addListener(()=>{
    const reason=chrome.runtime.lastError?.message||'';
    const hint=/forbidden|not allowed/i.test(reason)?'本机未授权此扩展，请确认使用本版自带的 browser 文件夹。':
      /not found|not registered/i.test(reason)?'未找到本机组件。'+fallback:fallback;
    disconnect(port,hint);
  });
  try{port.postMessage({v:1,capability:'grants'});}catch{disconnect(port);return;}
  control('getSettings',{},()=>{});
}
// No page/content-script relay. Only the packaged popup can change preferences.
chrome.runtime.onMessage.addListener((msg,sender,reply)=>{
  if(sender.id!==chrome.runtime.id||sender.url!==chrome.runtime.getURL('popup.html')||sender.tab||
      !msg||!['getSettings','saveSettings','refresh','reconnect','openAccount'].includes(msg.type))return false;
  // Only a direct popup click may launch the fixed Google sign-in flow.
  // There is no URL, identity, launch command or choice of account in this frame.
  if(msg.type==='openAccount'&&(!Object.hasOwn(msg,'type')||Object.keys(msg).length!==1))return false;
  if(msg.type==='reconnect'&&!link)connect();
  // Don't let a popup deployment beat the initial window capability on the
  // native stream during the asynchronous enumeration.
  if(!ready||(windowWatch&&windowWatch.available===undefined)){reply(unavailable());return false;}
  if(pending.size>=4){reply({error:'请稍后重试'});return false;}
  if(msg.type==='openAccount'&&!(Number(currentSettings?.version?.split('.')[2])>=5)){
    reply({...currentSettings,error:'请将桌面看板更新至 3.6.5 或更高版本。'});return false;
  }
  const args={};
  if(msg.type==='saveSettings'){
    if(!validMask(msg.sources)||typeof msg.paused!=='boolean'){
      reply({...currentSettings,error:'请选择有效的额度来源'});return false;
    }
    // A 3.6.1 desktop accepts the old controls, but would silently ignore new
    // fields. Do not send a deploy until the handshake confirms support.
    if(msg.intervalMinutes!==undefined||msg.deploy!==undefined){
      if(!validInterval(currentSettings?.intervalMinutes)){
        reply({...currentSettings,error:'一键部署和自定义间隔需要更新看板至 3.6.2。'});return false;
      }
      if(!validInterval(msg.intervalMinutes)||(msg.deploy!==undefined&&typeof msg.deploy!=='boolean')){
        reply({...currentSettings,error:'请设置 5 至 1440 分钟的整数间隔。'});return false;
      }
      args.intervalMinutes=msg.intervalMinutes;
      if(msg.deploy===true)args.deploy=true;
    }
    args.sources=msg.sources;args.paused=msg.paused;
  }
  control(msg.type==='reconnect'?'getSettings':msg.type,args,reply);
  return true;
});
function setup(){
  chrome.alarms.create('laniakea-connect',{periodInMinutes:1});
  connect();
}
chrome.runtime.onInstalled.addListener(setup);
chrome.runtime.onStartup.addListener(setup);
chrome.alarms.onAlarm.addListener(a=>{
  if(a.name==='laniakea-connect'){
    if(!link)connect();else void syncWindows();
  }
});
connect();
