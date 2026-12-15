'use strict';

// Run with node tests/grant-page.test.cjs. All values and pages are synthetic.
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const {Script} = require('node:vm');
const script = new Script(readFileSync(join(__dirname,'../browser/grant-page.js'),'utf8'));
const url = 'https://platform.openai.com/settings/organization/billing/credit-grants';
const id = 'a'.repeat(32);
const sender = {id, url:'chrome-extension://' + id + '/worker.js'};
const headers = ['Received', 'State', 'Balance', 'Expires'];
const active = ['Feb 29, 2024', 'Available', '$6.35 / $10.00', 'Dec 25, 2098'];
const expected = {issued:'2024-02-29',expires:'2098-12-25',cents:635,total:1000};
function element(tagName,innerText) {
  return {tagName,innerText,childElementCount:0,querySelector:()=>null,matches:()=>false};
}
function table(rows,head=headers) {
  return {
    matches:()=>false,querySelector:()=>null,
    rows:[head,...rows].map((data,i)=>({cells:data.map(s=>element(i?'TD':'TH',s))}))
  };
}
function query(o={}) {
  let listen, result;
  const window = {};
  window.top = o.frame ? {} : window;
  const chrome = {runtime:{id,onMessage:{addListener:f=>listen=f}}};
  const document = {
    visibilityState:o.visible?'visible':'hidden',
    get body() {throw Error('outside the billing table');},
    querySelector:s=>o.login && s.includes('/login') ? {} : null,
    querySelectorAll:s=>{
      if (s==='table') return o.tables ?? [table(o.rows??[active],o.head)];
      if (s.includes('credit-grants-summary') && o.summary)
        return [Object.assign(element('H1','Credit Grants'),{nextElementSibling:element('DIV',o.summary)})];
      return o.heading ? [element('H1',o.heading)] : [];
    }
  };
  script.runInNewContext({chrome,window,location:{href:o.url??url},document});
  listen({kind:o.kind??'readGrants'},o.sender??sender,data=>result=JSON.parse(JSON.stringify(data)));
  return result;
}

for(const scope of [
  {sender:{id:'wrong'}}, {sender:{...sender,tab:{id:1}}}, {sender:{id,url:'https://example.org/'}},
  {url:url+'?a=1'}, {url:url+'#fragment'}, {url:url+'/'}, {url:url.replace('platform','api')},
  {visible:true}, {frame:true}, {kind:'anythingElse'}
]) assert.equal(query(scope),undefined);
assert.deepEqual(query(),{state:'ok',rows:[expected]});
assert.deepEqual(query({rows:[['Jan 17, 2023','Inactive','$0.00 / $27.00','-']],summary:'USD $27.00 / $27.00'}),
  {state:'ok',rows:[{issued:'2023-01-17',expires:'',cents:0,total:2700}]});
assert.deepEqual(query({rows:[['Jan 17, 2023','Inactive','$1.00 / $27.00','-']]}),{state:'invalid'});
assert.deepEqual(query({summary:'USD $3.65 / $10.00'}),{state:'ok',rows:[expected]});
assert.deepEqual(query({summary:'USD $6.35 / $10.00'}),{state:'invalid'});
assert.deepEqual(query({summary:'USD $3.65 / $11.00'}),{state:'invalid'});
assert.deepEqual(query({heading:'Credit Grants USD $1.50 / $10.00'}),{state:'invalid'});
assert.deepEqual(query({rows:[
  active,
  ['2023-06-01','Exhausted','$0 / $3.2','Never'],
  ['2021-01-01','Consumed','$0 / $2.00','2021-12-31'],
  ['2022-04-01','Expired','$1 / $2.50','2023-04-01']
]}),{state:'ok',rows:[expected,{issued:'2023-06-01',expires:'',cents:0,total:320}]});
assert.deepEqual(query({
  head:['状态','余额','发放日期','到期日'],
  rows:[['可用','US$ 1,300.01 ／ US$ 1,500.00','2024年3月2日','—'],['已耗尽','$0/$3','2024/4/21','2098/04/22']]
}),{state:'ok',rows:[
  {issued:'2024-03-02',expires:'',cents:130001,total:150000},
  {issued:'2024-04-21',expires:'2098-04-22',cents:0,total:300}
]});
for (const empty of ['No credit grants found.', '暂无赠金记录'])
  assert.deepEqual(query({rows:[[empty]]}),{state:'ok',rows:[]});
for (const incomplete of [{tables:[]}, {rows:[]}, {rows:[['Loading...']]}, {rows:[active,['','','','']]},
  {head:['Received','State','Usage','Expires']}, {tables:[{...table([active]),matches:()=>true}]}])
  assert.deepEqual(query(incomplete),{state:'loading'});
for (const [column,bad] of [
  [0,'Feb 29, 2023'],[0,'Mar 1, 2099'],[1,'Not Available'],[1,'Depleted'],[2,'$2.002 / $4'],
  [2,'$0 / $0'],[2,'$8 / $7'],[2,'$-1 / $2'],[2,'€4 / €5'],[2,'$2 / $30,00.00'],
  [2,'$2 / $10000000001'],[2,'$5 / $8 extra'],[3,'2024-04-31'],[3,'2019-02-04']
]) {
  const other = [...active];
  other[column] = bad;
  assert.deepEqual(query({rows:[active,other]}),{state:'invalid'});
}
assert.deepEqual(query({tables:[table([active]),table([active])]}),{state:'invalid'});
assert.deepEqual(query({rows:Array(201).fill(active)}),{state:'invalid'});
assert.deepEqual(query({login:true}),{state:'login'});
assert.deepEqual(query({tables:[],heading:'Sign in'}),{state:'login'});
assert.deepEqual(query({tables:[],heading:'Access denied'}),{state:'noBilling'});
console.log('Grant reader tests passed');
