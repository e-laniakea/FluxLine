'use strict';
const byId=id=>document.getElementById(id);
const fields=byId('choices'),checks=[...fields.querySelectorAll('input')],automatic=byId('auto');
const statusLabel=byId('status'),primary=byId('primary'),retry=byId('retry'),account=byId('account');
const minutes=byId('minutes'),preset=byId('preset');
byId('version').textContent='v'+chrome.runtime.getManifest().version;
let current=null,edited=false,working=false,timer,revision=0,awaitingSave=null;
let message='',kind='';
const sources=()=>checks.reduce((mask,field)=>field.checked?mask|Number(field.value):mask,0);
const valid=n=>Number.isInteger(n)&&n>=5&&n<=1440;
const supportsTiming=()=>valid(current?.intervalMinutes);
const atLeast=patch=>/^3\.6\.\d+$/.test(current?.version)&&Number(current.version.split('.')[2])>=patch;
function formatTime(ms){
  if(!Number.isSafeInteger(ms)||ms<=0||ms>8640000000000000)return '—';
  const d=new Date(ms),two=n=>String(n).padStart(2,'0');
  return two(d.getMonth()+1)+'/'+two(d.getDate())+' '+two(d.getHours())+':'+two(d.getMinutes());
}
const webMask=()=>atLeast(7)?10:2;
function draft(){
  const mask=sources(),value={sources:mask,paused:!!(mask&webMask())&&!automatic.checked};
  if(supportsTiming())value.intervalMinutes=(mask&webMask())?Number(minutes.value):current.intervalMinutes;
  return value;
}
function matches(a,b){
  return a.sources===b.sources&&a.paused===b.paused&&a.intervalMinutes===b.intervalMinutes;
}
function action(state){
  if(!current)return 'wait';
  if(!current.configured&&supportsTiming()&&(state.sources&webMask())&&!state.paused)return 'start';
  if(!current.configured||!matches(current,state))return 'save';
  if(state.paused)return 'resume';
  return 'refresh';
}
function paint(){
  const state=draft(),mask=state.sources,google=!!(mask&webMask());
  const timed=google&&supportsTiming(),invalid=timed&&!valid(state.intervalMinutes);
  const mode=action(state),saving=mode==='save',busy=!!current?.busy;
  const none=mode==='refresh'&&!(mask&(atLeast(7)?15:7));
  fields.disabled=working||!current;
  automatic.disabled=fields.disabled||!google;
  retry.disabled=working;
  account.hidden=!atLeast(5);
  account.disabled=fields.disabled||edited||current?.signingIn===true;
  account.textContent=current?.signingIn?'等待完成登录':'登录与换号';
  account.title=edited?'请先保存更改':'打开专用 Chrome 窗口，登录或切换 Google 账号';
  byId('timing').hidden=preset.hidden=!timed;
  byId('custom').hidden=!timed||preset.value!=='custom';
  byId('enable').hidden=google||!supportsTiming();
  byId('legacy').hidden=!current||!google||(supportsTiming()&&atLeast(3));
  preset.disabled=minutes.disabled=fields.disabled||!timed;
  if(timed){
    // Only the desktop schedules collection. Show the last acknowledged times.
    byId('last').textContent=formatTime(current.lastAt);
    byId('next').textContent=current.paused?'已暂停':formatTime(current.nextAt);
    const result=byId('result');
    result.textContent=current.result||'';
    result.hidden=!result.textContent;
    result.className=/错误|超时|失败|暂停|中断|未完成|未找到|需登录|重新登录|无法/.test(result.textContent)?'error':'';
  }
  primary.disabled=fields.disabled||invalid||none||(busy&&!saving);
  primary.textContent=working?'请稍候…':busy&&!saving?'刷新中…':
    mode==='start'?'开启自动采集':saving?'保存设置':mode==='resume'?'恢复自动刷新':'立即刷新';
  let tip='';
  if(current){
    if(current.configured&&(current.sources&~mask))tip='保存后会清除取消勾选的来源读数。';
    else if(!current.configured&&mask){
      const names=['Codex','Google 网页','Antigravity','API 赠金'].filter((_,i)=>mask&(1<<i));
      tip='将启用 '+names.join('、')+'。可在「更多选项」调整。';
    }else if(!mask)tip='请在「更多选项」选择要采集的来源。';
    else if(none)tip='更新看板后可自动查询赠金。';
    else if(edited)tip='保存后按新设置刷新。';
  }
  const hint=byId('hint');
  hint.textContent=invalid?'请输入 5 至 1440 之间的整数分钟数。':message||tip;
  hint.hidden=!hint.textContent;
  hint.className=invalid?'error':kind;
}
function render(data,type){
  const previous=current;
  current=data.connected?data:null;
  const checking=!current&&data.checking;
  statusLabel.textContent=current?'已连接':checking?'检测中':'等待看板';
  statusLabel.className=current?'online':checking?'':'offline';
  statusLabel.title=current?'本机看板 v'+current.version:'';
  byId('controls').hidden=!current;
  byId('notice').hidden=!!current||!!checking;
  byId('reason').textContent=data.error||'请先打开桌面看板。';
  for(const id of ['codex','agy']){
    byId(id).textContent=!current?'':current[id]?'已检测':'未找到';
    byId(id).className=current?.[id]?'detected found':'detected';
  }
  if(!current){
    message=awaitingSave?'正在核对保存结果…':'';kind='';
    return;
  }
  if(awaitingSave){
    // Reconnection can prove saved preferences, but not an immediate refresh.
    if(!data.error&&current.configured&&matches(awaitingSave,current)){
      edited=false;message='设置已保存';kind='good';
      if(awaitingSave.deploy){
        if(type==='saveSettings')message='已开启自动刷新。';
        else{message='设置已保存，未确认即时刷新。';kind='error';}
      }
    }else{
      edited=true;message=data.error||'未确认设置变更，请再保存一次。';kind='error';
    }
    awaitingSave=null;
  }else if(data.error){message=data.error;kind='error';}
  else if(type==='refresh'){message='已请求刷新。';kind='good';}
  else if(type==='openAccount'){message='请在专用窗口登录 Google，完成后关闭该窗口。';kind='good';}
  else if(kind==='good'||(previous?.busy&&!current.busy)||previous?.paused!==current.paused){message=kind='';}
  if(!edited){
    // Never add optional sources to a saved selection. The first-run suggestion
    // requires confirmation, including when a local Codex client was detected.
    const mask=current.configured?current.sources:((current.codex?1:0)|(supportsTiming()?2:0));
    for(const field of checks)field.checked=!!(mask&Number(field.value));
    automatic.checked=!!(mask&webMask())&&!current.paused;
    const saved=String(current.intervalMinutes??360);
    if(previous?.intervalMinutes!==current.intervalMinutes||minutes.value!==saved||!preset.value||type==='saveSettings'){
      minutes.value=saved;
      preset.value=['15','30','60','180','360','720','1440'].includes(saved)?saved:'custom';
    }
  }
}
async function exchange(type,settings){
  clearTimeout(timer);
  const token=++revision;
  if(type==='saveSettings')awaitingSave=settings;
  if(type!=='getSettings'){working=true;message='';kind='';paint();}
  let data;
  try{data=await chrome.runtime.sendMessage({type,...settings});}catch{}
  if(token!==revision)return;
  working=false;
  render(data||{connected:false},type);
  paint();
  // This timer only updates the visible popup's status, never the quota data.
  timer=setTimeout(()=>exchange('getSettings'),data?.checking?450:!current||current.busy?1600:4000);
}
function change(event){
  message=kind='';
  if(checks.includes(event.target)&&(Number(event.target.value)&webMask())){
    const newSource=event.target.checked&&!(sources()&webMask()&~Number(event.target.value));
    if(newSource||!(sources()&webMask()))automatic.checked=newSource&&!current?.paused;
  }
  edited=!current?.configured||!matches(current,draft());
  paint();
}
fields.addEventListener('change',change);
automatic.addEventListener('change',change);
minutes.addEventListener('input',change);
preset.addEventListener('change',event=>{
  if(preset.value==='custom'){
    byId('custom').hidden=false;
    minutes.focus();minutes.select();
    return;
  }
  minutes.value=preset.value;
  change(event);
});
retry.addEventListener('click',()=>!retry.disabled&&exchange('reconnect'));
account.addEventListener('click',()=>!account.hidden&&!account.disabled&&exchange('openAccount'));
primary.addEventListener('click',()=>{
  if(!current||primary.disabled)return;
  const state=draft(),mode=action(state);
  if(mode==='refresh')return exchange('refresh');
  if(mode==='start'||mode==='resume'){
    state.paused=false;
    if(supportsTiming())state.deploy=true;
  }
  return exchange('saveSettings',state);
});
exchange('reconnect');
