'use strict';

// Run with node tests/readers/read-page.test.cjs. Each test gets a new simulated tab.
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const {Script} = require('node:vm');
const src = readFileSync(join(__dirname, '../../src/readers/read-page.js'), 'utf8');
const reader = new Script(src + '\nreadQuotaPage(pageId,salt)', {filename:'read-page.js'});
const urls = {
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
};
function element(innerText) {
  return {
    innerText, children:[], isConnected:true, getClientRects:()=>[{}],
    checkVisibility:()=>true, closest:()=>null, querySelector:()=>null, getAttribute:()=>null
  };
}
async function simulate(pageId, groups=[], opts={}) {
  const clicks=[], forbidden=[], listeners=new Map(), events=[];
  const location = new URL(opts.url || urls[pageId]);
  const window = {};
  window.top = opts.frame ? {} : window;
  let time = 0;
  // A group models a short label split over multiple visible sibling spans.
  const nodes = groups.flatMap(group => {
    const parts=Array.isArray(group)?group:[group];
    const parentElement=element(parts.join(' '));
    return parts.map(nodeValue=>({
      nodeValue, length:nodeValue.length,
      parentElement:{...element(nodeValue),parentElement}
    }));
  });
  let controls=[];
  const body = {
    querySelectorAll(selector) {
      if (selector==='tr,mat-row,[role=row]') return (opts.rows||[]).map(row=>({
        ...element(''),querySelectorAll:()=>row.map(element)
      }));
      if (selector.startsWith('[role=progressbar]')) return (opts.metrics||[]).map(label=>({
        ...element(''),getAttribute:key=>key==='aria-label'?label:null
      }));
      if (selector.startsWith('button[aria-label]')) return (opts.profiles||[]).map(label=>({
        ...element(''),getAttribute:key=>key==='aria-label'?label:null
      }));
      if (selector==='table,mat-table,[role=table],button,[role=button]'){
        const table=(labels)=>({matches:()=>true,querySelectorAll:()=>labels.map(element)});
        return opts.twoTables?[table(['Model','Category','RPM','TPM','RPD']),controls[0],table(['Model','Concurrent batch requests']),controls[1]]:[];
      }
      const expected=clicks.length?'[role=menuitem]':'button,[role=button]';
      if (selector!==expected) return [];
      return controls=((opts.menus||[])[clicks.length]||[]).map(text=>({
        ...element(text), getAttribute:key=>key==='aria-label'?opts.menuLabel:null, click(){
          if(opts.accountLink){
            let canceled=false;
            this.onClick?.({preventDefault(){canceled=true;}});
            if(!canceled)return deny('account link navigation');
          }
          clicks.push(text);
        },
        ...(opts.accountLink||opts.mouse?{
          addEventListener(k,fn){if(k==='click')this.onClick=fn;},
          getBoundingClientRect(){return {left:0,top:0,width:20,height:15}},
          dispatchEvent(evt){events.push(evt.type);},
          getAttribute(k){return k==='role'?'button':k==='aria-label'?text:null;},
          closest(selector){return selector==='a[href]'&&opts.accountLink?this:null;}
        }:{}),
        disabled:opts.disabled, checkVisibility:()=>!opts.invisible,
        ...(!opts.accountLink&&!opts.mouse?{closest:()=>opts.link?{}:null}:{})
      }));
    }
  };
  function deny(name) {
    forbidden.push(name);
    throw Error('Unexpected access: '+name);
  }
  const document = {
    body, visibilityState:opts.foreground?'visible':'hidden',
    get cookie(){return deny('cookie');},
    addEventListener:(k,fn)=>listeners.set(k,fn),
    removeEventListener:(k,fn)=>{if(listeners.get(k)===fn)listeners.delete(k);},
    createTreeWalker(){
      let next=0;
      return {nextNode(){return this.currentNode=nodes[next++];}};
    }
  };
  const answer=await reader.runInNewContext({
    pageId, document, window, location, URL, NodeFilter:{SHOW_TEXT:4},
    salt:opts.salt, crypto:require('node:crypto').webcrypto, TextEncoder,
    PointerEvent:class{constructor(type){this.type=type;}},
    MouseEvent:class{constructor(type){this.type=type;}},
    Date:{now:()=>time}, fetch:()=>deny('fetch'),
    setTimeout(fn,ms){
      time+=ms;
      if (opts.onWait) opts.onWait({location,listeners});
      fn();
    }
  }, {timeout:1000});
  assert.deepEqual(forbidden,[]);
  if(opts.mouse)assert.ok(events.includes('mouseover')&&events.includes('mouseup'));
  assert.equal(listeners.size,0,'visibility listener leaked');
  assert.doesNotMatch(JSON.stringify(answer),/@|private-test|example\.invalid/);
  assert.deepEqual(clicks,opts.clicks||[],pageId+' menu actions');
  return structuredClone(answer);
}

async function main(){
  const valid=[
    ['gemini',['Current usage23% usedResets at 8:16 PM','Weekly limitResets Dec 15 at 1:16 PM3% used',
      ['Images remaining today','4'],'Video generations left today: 1','private-test@example.invalid'],
      ['Current usage 23% used','Weekly limit 3% used','Images remaining today 4','Video generations left today: 1']],
    ['gemini',[['当前用量','已使用 20.5％'],['每週上限','剩餘 85%']],['当前用量 已使用 20.5%','每週上限 剩餘 85%']],
    ['notebook',[['Current Gemini Notebook AI usage','0% used','Resets at 12:26 AM'],['Weekly limit','0% used']],
      ['Current Gemini Notebook AI usage 0% used','Weekly limit 0% used']],
    ['storage',['0.38 GB of 20 TB used','已使用 20 TB 中的 2 GB','已使用 512 MB（共 1 TB）']],
    ['flow',['10,050 Google Flow credits',['Google Flow 點數餘額','1,050']],['10,050 Google Flow credits','Google Flow 點數餘額 1,050']],
    ['colab',['Available: 1110.94 compute units','可用運算單元：1,000.50']],
    ['credits',[['AI credits','0'],['AI 點數','1,200']],['AI credits 0','AI 點數 1,200']],
    ['music',['30530 credits','Gifted 500 credits','30000 credits granted'],['30530 credits']],
    ['usage',[['Total requests','4']],['Total requests 4']],
    ['billing',['payments ¥1.23Keligible GCP credits chevron_right'],['¥1.23K eligible GCP credits']],
    ['billing',['¥1.23K eligible GCP credits','Paid 1 · $250 Billing Account Tier Cap'],['¥1.23K eligible GCP credits']],
    ['billing',[['Gemini API credits remaining','$0.25'],'Redeem $50 in API credits'],['Gemini API credits remaining $0.25']],
    ['studio',[['Daily quota','20 of 500 requests used']],['Daily quota 20 of 500 requests used']],
    ['build',['Daily usage: 85% remaining']]
  ];
  for(const [id,input,expected=input] of valid) assert.deepEqual(await simulate(id,input),{lines:expected},id);
  assert.deepEqual((await simulate('gemini',[],{metrics:['Weekly limit 20% used','Current usage 18% used','private-test@example.invalid']})).lines,['Weekly limit 20% used','Current usage 18% used']);
  assert.deepEqual((await simulate('music',['Credits','30530','available','Gifted 500 credits','Gifted 30 credits','30000 credits granted'])).lines,['30530 credits']);
  assert.deepEqual((await simulate('flow',['10,050 \u200eGoogle Flow credits'])).lines,['10,050 Google Flow credits']);
  assert.deepEqual((await simulate('usage',['Total requests 4'],{onWait:({location})=>{location.pathname='/u/1/usage';}})).lines,['Total requests 4']);
  const loose=await simulate('gemini',['Current usage','info','0% used','Resets at 1:16 AM','Weekly limit','4% used']);
  assert.deepEqual(loose.lines,['Current usage 0% used','Weekly limit 4% used']);
  assert.deepEqual((await simulate('credits',['AI credits','0'])).lines,['AI credits 0']);
  assert.deepEqual((await simulate('gemini',['Current usage','Upgrade now','20% used'])).lines,[]);
  const row=['Gemini 4','Text-out models','0 / 0','1 / 2.5K','0 / Unlimited'];
  assert.deepEqual(await simulate('limits',[],{rows:[
    [...row,'View in charts'],row.slice(0,4),[...row,'0 / 1'],['test@example.invalid',...row.slice(1)]
  ]}),{lines:row});
  assert.equal((await simulate('billing',['No billing account','Google Cloud credits remaining: $50'])).state,'noBilling');
  assert.equal((await simulate('gemini',['Sign in'])).state,'login');
  assert.equal((await simulate('music',['Get 30 credits','500 credits granted'])).state,'unavailable');

  const lines=['AI credits 123'];
  const profile='Google Account: First Last (private-test@example.invalid), Google Account';
  assert.deepEqual(await simulate('credits',lines,{profiles:[profile]}),{lines,accountName:'First Last'});
  const salt='1a'.repeat(16),bob=profile.replace('private-test','bob');
  const keyed=await simulate('credits',lines,{salt,profiles:[profile]});
  assert.match(keyed.owner,/^[0-9a-f]{64}$/);
  assert.notEqual((await simulate('credits',lines,{salt,profiles:[bob]})).owner,keyed.owner);
  assert.notEqual((await simulate('credits',lines,{salt:'20'.repeat(16),profiles:[profile]})).owner,keyed.owner);
  assert.equal((await simulate('credits',lines,{salt,profiles:[profile,bob]})).owner,undefined);
  const profiles=[profile];
  assert.equal((await simulate('credits',lines,{salt,profiles,onWait:()=>{profiles[0]=bob;}})).state,'mismatch');
  for(const profiles of [['Google Account: test@example.invalid'],[profile,'Google Account: Other Name'],['Google Account: Bearer token']]){
    assert.deepEqual(await simulate('credits',lines,{profiles}),{lines});
  }
  for (const [id,menus,clicks] of [
    ['colab',[['Runtime','Execute code'],['View resources','Change runtime']],['Runtime','View resources']],
    ['notebook',[['Settings','Gallery'],['Usage','Login']],['Settings','Usage']],
    ['music',[['Settings menu','Log out']],[]],
    ['flow',[[profile,'Sign in']],[profile]],
    ['limits',[['See more','View billing']],['See more']],
    ['limits',[['See more keyboard_arrow_down','View billing']],['See more keyboard_arrow_down']],
    ['limits',[['See more','See more']],[]],
    ['limits',[['See more posts','Upgrade']],[]],
    ['gemini',[['Sign in']],[]]
  ]) await simulate(id,[],{menus,clicks});
  await simulate('flow',[],{menus:[[profile,'Sign out']],accountLink:true,clicks:[profile]});
  await simulate('flow',[],{menus:[['Manage Google Account']],accountLink:true,clicks:[]});
  const details={menus:[['']],menuLabel:'Account details'};
  await simulate('flow',[],{...details,clicks:['']});
  await simulate('flow',[],{...details,menuLabel:'账号详情',clicks:['']});
  await simulate('flow',[],{...details,menuLabel:'Edit account details'});
  await simulate('flow',[],{...details,menus:[['','']]});
  await simulate('flow',[],{menus:[['Account details']],accountLink:true});
  await simulate('flow',[],{menus:[['Account details']]});
  for(const guard of ['disabled','link','invisible','foreground'])await simulate('flow',[],{...details,[guard]:true});
  await simulate('notebook',[],details);
  await simulate('colab',[],{menus:[['Runtime'],['View resources','Run all']],mouse:true,clicks:['Runtime','View resources']});
  await simulate('limits',[],{menus:[['See more','Show more']],twoTables:true,clicks:['See more']});
  for (const guard of ['disabled','link','invisible']) await simulate('limits',[],{menus:[['See more']],[guard]:true});
  for (const opts of [
    {url:'http://aistudio.google.com/usage?timeRange=last-28-days'},
    {url:'https://aistudio.google.com.example.invalid/usage?timeRange=last-28-days'},
    {url:'https://aistudio.google.com/usage'},
    {url:urls.usage+'&timeRange=today'}, {url:urls.usage.replace('/usage','/other')},
    {foreground:true}, {frame:true},
    {onWait:({location})=>{location.pathname='/other';}},
    {onWait:({location})=>{location.searchParams.append('timeRange','today');}},
    {onWait:({listeners})=>listeners.get('visibilitychange')()}
  ]) assert.deepEqual(await simulate('usage',['Total requests 4'],opts),{lines:[],state:'changed'});
  console.log('OK  12 quota pages, split text, menus, URL/visibility guards and privacy (simulated DOM)');
}
main().catch(error=>{console.error(error);process.exitCode=1;});
