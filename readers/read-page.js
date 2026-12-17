// Chrome serializes this one function for an isolated, extension-owned tab.
// Return only complete, recognized quota labels. The native parser still
// validates numbers, resolves conflicts and decides which readings to keep.
async function readQuotaPage(pageId, salt) {
  'use strict';
  const urls = {
    gemini: 'https://gemini.google.com/usage',
    notebook: 'https://notebook.google.com/',
    credits: 'https://one.google.com/ai/activity',
    storage: 'https://one.google.com/storage',
    flow: 'https://flow.google.com/',
    music: 'https://www.flowmusic.app/settings',
    colab: 'https://colab.research.google.com/notebooks/pro.ipynb',
    usage: 'https://aistudio.google.com/usage',
    limits: 'https://aistudio.google.com/rate-limit',
    billing: 'https://aistudio.google.com/billing',
    studio: 'https://aistudio.google.com/prompts/new_chat',
    build: 'https://aistudio.google.com/apps'
  };
  const failed = state => ({lines: [], state});
  if (!Object.hasOwn(urls, pageId) || window.top !== window) return failed('changed');
  const start = new URL(location.href);
  const target = new URL(urls[pageId]);
  const route = url => url.pathname.replace(/^\/u\/\d+\//, '/').replace(/\/$/, '');
  const allowed = url => {
    const ranges = url.searchParams.getAll('timeRange');
    return url.origin===target.origin && !url.username && !url.password &&
      route(url)===route(target) && (!['limits','usage'].includes(pageId) ||
        (ranges.length===1 && ranges[0]==='last-28-days'));
  };
  if(!allowed(start))return failed('changed');

  let interrupted = false;
  const safe = () => {
    if(interrupted||document.visibilityState!=='hidden')return false;
    if(location.href===start.href)return true;
    return allowed(new URL(location.href));
  };
  const stop = () => { interrupted = true; };
  if (!safe()) return failed('changed');
  const normalize = s => (s || '').replace(/[\u200b\u200e\u200f\u2066-\u2069]/g, '').replace(/％/g, '%').replace(/\s+/g, ' ').trim();
  const privateAreas = 'form,input,textarea,select,option,code,pre,iframe,[contenteditable],[role=textbox]';
  const ignore = privateAreas+',script,style,template,noscript,[aria-hidden=true],[inert],[hidden]';
  function visible(el) {
    return el && !el.closest(ignore) && el.getClientRects().length > 0 &&
      el.checkVisibility({visibilityProperty:true});
  }
  // Some Colab menu widgets are in open shadow roots. Never enter a frame.
  function roots() {
    const found = [document.body];
    for (const root of found) {
      for (const el of root.querySelectorAll('*')) {
        if (found.length >= 96) return found;
        if(el.shadowRoot&&!el.closest(ignore) &&
          (visible(el)||getComputedStyle(el).display==='contents'))found.push(el.shadowRoot);
      }
    }
    return found;
  }
  const account = /^Google(?: Account| [账帐帳賬][号號户戶])(?:$|[\s:：])/i;
  // Flow's compact header exposes a separate button without a Google
  // account label. This name is never an identity signal or a link target.
  const flowDetails = /^(?:Account details|[账帐帳賬][号號户戶](?:详情|詳情|详细信息|詳細資料))$/i;
  function profile(scopes) {
    const names = new Set(), emails = new Set();
    let ambiguous=false;
    for (const root of scopes) {
      for (const el of root.querySelectorAll('button[aria-label],a[aria-label],[role=button][aria-label],[role=link][aria-label]')) {
        const label=normalize(el.getAttribute('aria-label')).replace(/([)）])\s+(?:Ultra|Pro|Plus)$/i,'$1');
        if (!account.test(label) || label.length > 512 || !visible(el)) continue;
        // Only a single unambiguous Google account control is eligible. Never
        // expose its address to the service worker, native host or page log.
        const addresses=label.match(/[^\s@()（）<>,，]+@[^\s@()（）<>,，]+/gu)||[];
        if(addresses.length===1&&addresses[0].length<=254)emails.add(addresses[0]);
        else ambiguous=true;
        const match = label.match(/^Google(?: Account| [账帐帳賬][号號户戶])(?:\s*[:：]|\s)\s*([^@()（）<>]{1,80}?)(?:\s*[(（][^()（）\s@]+@[^()（）\s@]+[)）](?:\s*[,，][\p{L}\p{M} ]{1,60})?|\s+\S+@\S+)?$/iu);
        const name = match && match[1].trim();
        if (!name || !/^\p{L}[\p{L}\p{M}\d '’·・.\-‐‑]{0,47}$/u.test(name) ||
            /[\p{L}\d]{24}|\d{6}|[a-z\d]{2,}\.[a-z]{2,}|\b(?:password|token|bearer|secret|api key|authorization)\b|密码|密碼|令牌|密钥/iu.test(name)) continue;
        names.add(name);
      }
    }
    return {name:names.size===1&&emails.size<=1?[...names][0]:'',
      email:!ambiguous&&emails.size===1&&names.size<=1?[...emails][0]:''};
  }
  async function digest(email){
    if(!email||typeof salt!=='string'||!/^[a-f0-9]{32}$/.test(salt))return '';
    const bytes=new TextEncoder().encode(salt+'\ngoogle\n'+email);
    const hashed=await crypto.subtle.digest('SHA-256',bytes);
    return Array.from(new Uint8Array(hashed),n=>n.toString(16).padStart(2,'0')).join('');
  }
  const steps = ({
    notebook: [/^(Settings|设置|設定)$/i, /^(Show usage dialog|Usage|显示用量对话框|顯示用量對話方塊|使用情况|用量|使用量|使用情況)$/i],
    colab: [/^(Runtime|运行时|代码执行程序|執行階段)$/i, /^(View resources|查看资源|查看資源|檢視資源)$/i],
    flow: [account],
    limits: [/^(See more|Show more|显示更多|查看更多|顯示更多|查看全部)$/i]
  })[pageId] || [];
  function openMenu(scopes, step) {
    const selector = step ? '[role=menuitem]' : 'button,[role=button]';
    const matches = [];
    for (const root of scopes) {
      for (const el of root.querySelectorAll(selector)) {
        if (el.disabled || !visible(el) || el.closest('form,[aria-disabled=true]')) continue;
        const link=el.closest('a[href]');
        // Flow's account switcher can be a link styled as a popup button.
        // Reject arbitrary links and suppress the button's navigation below.
        if(link && !(pageId==='flow' && el===link && el.getAttribute('role')==='button' &&
          account.test(normalize(el.getAttribute('aria-label')))))continue;
        const labels=[el.getAttribute('aria-label'),el.title,el.innerText,el.getAttribute('data-tooltip'),el.getAttribute('mattooltip')];
        if(pageId==='flow'){
          if(!link && [labels[0],el.title].some(x=>flowDetails.test(normalize(x)))){
            matches.push(el);
            continue;
          }
          const photo=el.querySelector('img[alt],[aria-label]');
          if(photo)labels.push(photo.alt,photo.getAttribute('aria-label'));
        }
        if(pageId==='limits'){
          labels.push(normalize(el.innerText).replace(/(?:keyboard_arrow_down|expand_more|arrow_drop_down|unfold_more|more_horiz|arrow_downward|chevron_right)/gi,''));
          if(el.querySelectorAll)for(const span of el.querySelectorAll('span.mdc-button__label,span.mat-button-wrapper'))labels.push(span.innerText);
        }
        if(labels.some(x=>steps[step].test(normalize(x))))matches.push(el);
      }
    }
    if (pageId==='limits' && matches.length>1) {
      // The rate table and the batch table have identical "See more" buttons.
      // Associate only the first such control following an RPM/TPM/RPD table.
      const owned=[];
      for(const root of scopes){
        let rateTable=false;
        for(const node of root.querySelectorAll('table,mat-table,[role=table],button,[role=button]')){
          if(matches.includes(node)){
            if(rateTable)owned.push(node);
            rateTable=false;
          }else if(node.matches?.('table,mat-table,[role=table]')){
            const labels=Array.from(node.querySelectorAll('th,mat-header-cell,[role=columnheader]'),
              el=>normalize(el.innerText).toUpperCase());
            rateTable=['RPM','TPM','RPD'].every(label=>labels.some(s=>s===label||s.startsWith(label+' ')));
          }
        }
      }
      if(owned.length!==1)return false;
      matches.splice(0,matches.length,owned[0]);
    }
    if (matches.length !== 1 || !safe() || !matches[0].isConnected) return false;
    const item=matches[0];
    if(item.getAttribute('aria-expanded')!=='true'){
      if(pageId==='flow'&&item.dispatchEvent){
        item.addEventListener('click',e=>e.preventDefault(),{capture:true,once:true});
        const init={bubbles:true,cancelable:true,button:0,pointerType:'mouse',isPrimary:true,composed:true,view:window};
        item.dispatchEvent(new PointerEvent('pointerdown',{...init,buttons:1}));
        if(!safe())return false;
        item.dispatchEvent(new PointerEvent('pointerup',init));
      }
      if(pageId==='colab'&&item.dispatchEvent){
        const r=item.getBoundingClientRect();
        const init={bubbles:true,cancelable:true,composed:true,button:0,view:window,
          clientX:r.left+r.width/2,clientY:r.top+r.height/2};
        // Colab's Closure menus require hover before pressing the menu item.
        for(const name of ['mouseover','mousemove','mousedown','mouseup']){
          if(!safe()||!item.isConnected||!visible(item))return true;
          item.dispatchEvent(new MouseEvent(name,{...init,buttons:name==='mousedown'?1:0}));
        }
      }
      if(safe()&&item.getAttribute('aria-expanded')!=='true'&&item.isConnected&&visible(item))item.click();
    }
    return true;
  }

  function limitRows(scopes) {
    const out = [];
    const name = /^(?=.*[A-Za-z\u3400-\u9fff])[A-Za-z\u3400-\u9fff0-9 .+()（）-]{1,100}$/;
    const rate = /^(?:[-—–]|[\d,.]+\s*[KMBT]?\s*[/／]\s*(?:[\d,.]+\s*[KMBT]?|unlimited|无限制|無限制|无限|無限|不限|无上限|無上限|不限制|∞))$/i;
    const group = /\s*(?:view all models in this group|查看(?:此|该|這個)?(?:群組|组|組|分组)(?:中)?(?:的)?所有模型)$/i;
    for (const root of scopes) {
      for (const row of root.querySelectorAll('tr,mat-row,[role=row]')) {
        if (row.closest(ignore)) continue;
        const cells = Array.from(row.querySelectorAll('td,mat-cell,[role=cell],[role=gridcell],[role=rowheader]'))
          .filter(visible).map(el => normalize(el.innerText).replace(group,'')).filter(Boolean);
        for (let i=2; i+2<cells.length; i++) {
          if (!name.test(cells[i-2]) || !name.test(cells[i-1]) || rate.test(cells[i+3])) continue;
          const rates = cells.slice(i,i+3);
          if (rates.every(s => s.length <= 64 && rate.test(s))) {
            out.push(cells[i-2],cells[i-1],...rates);
            break;
          }
        }
        if (out.length >= 900) return out;
      }
    }
    return out;
  }
  // Only allow complete display strings with a numeric quantity and a specific
  // metric. No surrounding page text, transaction list, prompts or selectors.
  const num = '[0-9][0-9,.]{0,24}';
  const points = '(?:credits?|点数|點數|点|點|积分|積分)';
  const avail = '(?:available|remaining|left|余额|餘額|剩余|剩餘|可用)';
  const units = '(?:compute units?|计算单元|運算單元|計算單元)';
  const grant = '(?:Google Cloud|(?:Gemini )?API) *(?:credits?|赠金|贈金|抵免額|抵扣金)';
  const bytes = num+' *[KMGT]B';
  const rules = {
    credits: '(?:'+avail+' *)?AI *'+points+' *(?:'+avail+'|balance)? *[:：]? *'+num+'(?: *'+points+')?',
    storage: '(?:已使用了?|已用|使用了|共|总共|總共)? *'+bytes+' *(?:of|/|，|,|（|\\(|中|中的|之中|之中的) *(?:共|总共|總共|上限为|上限為|已使用|已用)? *'+bytes+'[)）]? *(?:used|已用|已使用)?',
    flow: num+' *(?:Google )?Flow *'+points+'(?: *'+avail+')?|(?:Google )?Flow *'+points+'(?: *'+avail+')? *[:：]? *'+num,
    music: num+' *'+points,
    colab: avail+' *[:：]? *'+num+' *'+units+'|'+num+' *'+units+' *'+avail+'|'+avail+' *'+units+' *[:：]? *'+num,
    billing: '(?:'+avail+' *'+grant+'|'+grant+' *'+avail+') *[:：]? *(?:(?:US\\$|\\$|USD) *'+num+'|'+num+' *(?:USD|美元))',
    usage: '(?:total requests|总请求数|總請求數|请求总数|請求總數|總要求數|要求總數|要求次數總計|请求总次数|請求總次數) *[:：]? *[0-9,]{1,15}',
    gemini: '(?:image generations?|images?|图片生成|图像生成|圖片生成|圖像生成|video generations?|videos?|视频生成|影片生成) *(?:(?:remaining|left) today|today (?:remaining|left)|今日剩余|今日剩餘) *[:：]? *'+num+' *(?:张|張|次)?'
  };
  const complete = rules[pageId] && new RegExp('^(?:'+rules[pageId]+')$','i');
  const heading = /^(?:current (?:gemini notebook ai |notebooklm )?usage|(?:5|five)[ -]hour (?:usage|limit)|(?:当前|目前|當前|现时|現時)(?:的 *)?(?:(?:gemini notebook ai|notebooklm) *)?(?:使用量|用量|使用情况|使用情況|使用率|使用額度|使用额度)|5 *(?:小时|小時)(?:用量|上限|限额|限額|使用量)|weekly (?:usage|limit)|(?:每周|每週|本周|本週|一週|一周)(?:的)?(?:使用量|用量|使用|额度|額度)?(?:上限|限额|限額|限制|配额|配額|用量|使用量)?) *[:：]? */i;
  const daily = /^(?:daily (?:request )?(?:usage|quota|limit)|requests today|今日(?:用量|请求数|請求數)|每日(?:配额|配額|限额|限額|用量)) *[:：]? */i;
  const share = /^(?:[0-9.]{1,9} *% *(?:used|remaining|left|已用|已使用|剩余|剩餘)|(?:已使用|已用|已耗用|已用掉|使用了|remaining|剩余|剩餘|還剩|还剩) *[:：]? *[0-9.]{1,9} *%)$/i;
  const fraction = /^(?:remaining|剩余|剩餘|used|已用|已使用)? *[\d,.]+ *(?:\/|of) *[\d,.]+ *(?:requests?|次)? *(?:used|已用|已使用|remaining|left|剩余|剩餘)?$/i;
  const reset = '(?:resets?|重置|重設|將於|将于|將在|将在)';
  const resetBefore = new RegExp('^'+reset+'[^%]{0,55}?(?=(?<![0-9.:%])[0-9.]{1,9} *%)','i');
  const resetAfter = new RegExp(' *'+reset+'[^%]{0,70}$','i');
  const period = pageId==='gemini'||pageId==='notebook' ? heading : pageId==='studio'||pageId==='build' ? daily : null;
  const musicBalance=new RegExp('^(?:'+points+' +)?('+num+') +'+avail+'$','i');
  function metric(s) {
    if (s.length>180 || /@|:\/\//.test(s)) return '';
    if (complete && complete.test(s)) return s;
    if (pageId==='billing') {
      // Angular can join the adjacent spans without a space and append a
      // Material icon name. Keep only the labelled eligible credit amount.
      const eligible=/^(?:(?:payments|account_balance_wallet|monetization_on|redeem|toll|paid|credit_card|savings) *)?((?:[¥￥$]|US\$|USD) *[0-9][0-9,.]{0,22} *[KMB]?) *(?:eligible GCP credits|可用的? GCP (?:赠金|贈金|抵用金)) *(?:chevron_right|expand_more|arrow_drop_down|info|keyboard_arrow_down|arrow_forward)?$/i.exec(s);
      if(eligible)return eligible[1].trim()+' eligible GCP credits';
    }
    if(pageId==='music'){
      const balance=s.match(musicBalance);
      if(balance)return balance[1]+' credits';
    }
    const h = period && s.match(period);
    if (!h) return '';
    const amount=s.slice(h[0].length).replace(resetBefore,'').replace(resetAfter,'').trim();
    return share.test(amount) || (period===daily && fraction.test(amount)) ? h[0].trim()+' '+amount : '';
  }

  function readings(scopes) {
    const result = new Set();
    let login=false;
    if (pageId==='limits') {
      const lines=limitRows(scopes);
      if (lines.length) return {lines};
    }
    for (const root of scopes) {
      for(const el of root.querySelectorAll('[role=progressbar][aria-label],[aria-valuetext],button[aria-label],a[aria-label],[role=status][aria-label]')){
        if(!visible(el))continue;
        for(const key of ['aria-label','aria-valuetext']){
          const line=metric(normalize(el.getAttribute(key)));
          if(line)result.add(line);
        }
      }
      if(pageId==='billing'){
        for(const button of root.querySelectorAll('button,[role=button]')){
          if(!visible(button)||button.closest(ignore))continue;
          const label=metric(normalize(button.innerText));
          if(label)result.add(label);
        }
      }
      const recent=[];
      function observe(s){
        if(s.length>180){recent.length=0;return;}
        if(/^(?:info|help|info_outline|help_outline|information about usage limits|more_vert|expand_more|arrow_drop_down|chevron_right)$/i.test(s))return;
        if(period&&period.test(s))recent.length=0;
        recent.push(s);
        if(recent.length>5)recent.shift();
        for(let n=recent.length-2;n>=0;n--){
          const line=metric(recent.slice(n).join(' '));
          if(line){result.add(line);break;}
        }
      }
      const walker=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);
      while (walker.nextNode()) {
        const node=walker.currentNode;
        const el=node.parentElement;
        if (!el || node.length>384 || el.closest(ignore)) continue;
        const s=normalize(node.nodeValue);
        if(!s)continue;
        if(/@|:\/\//.test(s)){recent.length=0;continue;}
        if(pageId!=='limits'&&visible(el))observe(s);
        if (/^(?:Sign in|Log in|Sign in to continue|登录|登入|請先登入|请先登录)$/i.test(s) && visible(el)) login=true;
        if (pageId==='billing' && /^(?:No billing account|没有结算账号|未关联结算账号|沒有帳單帳戶)[.。]?$/i.test(s) && visible(el)) return failed('noBilling');
        if (pageId==='limits' || !/[\d%]|usage|limit|requests|credits|balance|compute|remaining|quota|current|weekly|使用|用量|额度|額度|余|餘|请求|請求|要求|上限|点数|點數|单元|單元|赠金|贈金/i.test(s) || !visible(el)) continue;
        // Only inspect small local containers to join adjacent label/value spans.
        let line=metric(s), parent=el;
        for (let level=0; !line && level<4 && parent && parent!==document.body; level++,parent=parent.parentElement) {
          if (parent.children.length>10 || parent.querySelector(privateAreas)) break;
          const text=normalize(parent.innerText);
          if (text.length>180) break;
          line=metric(text);
        }
        if (line) result.add(line);
        if (result.size>=32) break;
      }
    }
    return result.size ? {lines:[...result]} : failed(login?'login':'unavailable');
  }
  document.addEventListener('visibilitychange',stop,{once:true});
  try {
    const began=Date.now();
    let step=0, accountName='', email='', firstEmail='', previous='', lastClick=0, answer=failed('timeout');
    const waitMs=pageId==='billing'?19000:['studio','build'].includes(pageId)?13500:17500;
    while (Date.now()-began < waitMs && safe()) {
      if (document.body) {
        const scopes=roots();
        const current=profile(scopes);
        if(firstEmail&&current.email&&firstEmail!==current.email)return failed('mismatch');
        if(current.email)firstEmail=current.email;
        email=current.email;
        accountName=current.name;
        answer=readings(scopes);
        if (answer.state==='noBilling') break;
        const ready=pageId==='colab'?Date.now()-began>=2200:pageId!=='flow'||Date.now()-began>=1500;
        if (step<steps.length && ready && openMenu(scopes,step)) {
          lastClick=Date.now();
          step++;
          previous='';
        } else {
          const elapsed=Date.now()-began;
          const signature=JSON.stringify(answer);
          const settled=pageId==='limits' ? (elapsed>=5000 && Date.now()-lastClick>=2500) : elapsed>=1500;
          const enough=period===heading ? answer.lines.filter(x=>heading.test(x)).length>=2 : answer.lines.length>0;
          if (signature===previous && ((settled && enough) || (answer.state==='login' && elapsed>=2500))) break;
          previous=signature;
        }
      }
      await new Promise(resolve=>setTimeout(resolve,350));
    }
    if (!safe()) return failed('changed');
    if(answer.state!=='login'&&answer.state!=='noBilling'){
      const owner=await digest(email);
      if(!safe())return failed('changed');
      if(owner)answer.owner=owner;
      if (answer.lines.length && accountName) answer.accountName=accountName;
    }
    return answer;
  } catch {
    return failed('changed');
  } finally {
    document.removeEventListener('visibilitychange',stop);
  }
}
