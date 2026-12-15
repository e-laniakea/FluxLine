'use strict';

// Static content script, isolated world. Only the extension's worker can request a reading.
(() => {
  const page = 'https://platform.openai.com/settings/organization/billing/credit-grants';
  const headers = [
    /^(?:received|issued|date received|(?:收到|接收|获取|领取|获得|发放|到账|入账|接獲|獲得|發放|到帳)(?:日期|时间|時間)?)$/i,
    /^(?:state|status|状态|狀態)$/i,
    /^(?:balance|remaining balance|余额|餘額|剩余金额|剩餘金額)$/i,
    /^(?:expires|expiration|expiry|expires on|expiration date|expiry date|(?:到期|过期|失效|截止|過期)(?:日|日期|时间|時間)?|有效期至?)$/i
  ];
  const ended = /^(?:expired|revoked|cancelled|canceled|voided|已过期|已過期|已失效|已撤销|已撤銷|已取消)$/i;
  const available = /^(?:available|active|partially used|可用|有效|生效中|可使用|部分已用|已部分使用)$/i;
  // Inactive rows count as spent only when the printed balance is zero.
  // A positive amount is ambiguous and must fail closed below.
  const spent = /^(?:inactive|未激活|未啟用|未启用|exhausted|depleted|consumed|used(?: up)?|fully (?:used|consumed)|已用完|已用尽|已耗尽|已用罄|已用盡|已耗盡|已全部使用)$/i;
  const empty = /^(?:no (?:credit )?grants(?: (?:yet|available|found|to display))?|you (?:have no|don't have any) credit grants|(?:暂无|没有|暫無|沒有)(?:任何|可用的?)?(?:赠金|贈金|赠送额度|信用额度)(?:记录|紀錄)?)[.!。]?$/i;
  const months = 'Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec'.toLowerCase().split(' ');
  function text(cell) {
    return cell.innerText.normalize('NFKC').replace(/\s+/g, ' ').trim();
  }
  function day(value) {
    let y, m, d;
    const en = /^([a-z]{3})\.? (\d{1,2}),? (\d{4})$/i.exec(value);
    if (en) {
      y = +en[3]; m = months.indexOf(en[1].toLowerCase()) + 1; d = +en[2];
    } else {
      const iso = /^(\d{4})([-/])(\d{1,2})\2(\d{1,2})$/.exec(value);
      const zh = /^(\d{4})\s*年\s*(\d{1,2})\s*月\s*(\d{1,2})\s*日?$/.exec(value);
      if (iso) { y = +iso[1]; m = +iso[3]; d = +iso[4]; }
      else if (zh) { y = +zh[1]; m = +zh[2]; d = +zh[3]; }
      else return null;
    }
    if (y < 2000 || m < 1 || m > 12 || d < 1 || d > new Date(y, m, 0).getDate()) return null;
    return [y, String(m).padStart(2, '0'), String(d).padStart(2, '0')].join('-');
  }
  function cents(value) {
    const match = /^(?:(?:USD\s*)?(?:US)?\$|USD)\s*(\d{1,3}(?:,\d{3})+|\d+)(?:\.(\d{1,2}))?$/i.exec(value);
    if (!match) return null;
    const n = Number(match[1].replace(/,/g, '')) * 100 + Number((match[2] || '').padEnd(2, '0'));
    return Number.isSafeInteger(n) && n <= 1e12 ? n : null;
  }
  function pair(value) {
    const amounts = value.split(/\s*\/\s*/);
    if (amounts.length !== 2) return null;
    const [part, total] = amounts.map(cents);
    return part !== null && total > 0 && part <= total ? [part, total] : null;
  }
  function summary() {
    // Only explicitly labelled numeric fields or a small adjacent amount.
    // The header reports *used* / granted, opposite to the table's balance.
    for (const node of document.querySelectorAll('[data-testid="credit-grants-summary"], h1, h2, h3')) {
      const label = /^(?:credit grants|赠金|贈金)(?:\s+(.*))?$/i.exec(text(node));
      const inline = label && pair(label[1] || '');
      if (inline) return inline;
      const field = label ? node.nextElementSibling : node.matches('[data-testid="credit-grants-summary"]') && node;
      if (!field || field.childElementCount > 3 || field.querySelector('form, table, section, main, input')) continue;
      const amount = pair(text(field));
      if (amount) return amount;
    }
    return null;
  }
  function read() {
    if (document.querySelector('form[action*="/login"], a[href="/login"], a[href="/auth/login"], a[href^="https://auth.openai.com/authorize"]'))
      return {state:'login'};
    const invalid = {state:'invalid'}, loading = {state:'loading'};
    let table, indexes;
    for (const candidate of document.querySelectorAll('table')) {
      const head = candidate.rows[0];
      if (!head || head.cells.length !== 4 || !Array.from(head.cells).every(c => c.tagName === 'TH')) continue;
      const labels = Array.from(head.cells, text);
      const idx = headers.map(re => labels.findIndex(label => re.test(label)));
      if (idx.includes(-1)) continue;
      if (table) return invalid;
      table = candidate;
      indexes = idx;
    }
    if (!table) {
      for (const node of document.querySelectorAll('h1, h2, [role="alert"]')) {
        const label = text(node);
        if (/^(?:log in|sign in|登录|登入)$/i.test(label)) return {state:'login'};
        if (/^(?:access denied|permission denied|you do not have permission to view billing|无权查看账单|没有访问权限)[.!。]?$/i.test(label))
          return {state:'noBilling'};
      }
      return loading;
    }
    if (table.matches('[aria-busy="true"]') || table.querySelector('[aria-busy="true"]') ||
        table.rows.length < 2) return loading;
    if (table.rows.length > 201) return invalid;
    const rows = [];
    const now = new Date();
    const today = day([now.getFullYear(), now.getMonth()+1, now.getDate()].join('-'));
    let inactive = false;
    for (let i=1; i<table.rows.length; ++i) {
      const cells = table.rows[i].cells;
      if (cells.length === 1 && table.rows.length === 2) {
        if (empty.test(text(cells[0]))) break;
        return loading;
      }
      if (cells.length !== 4) return invalid;
      const status = text(cells[indexes[1]]);
      if (!status) return loading;
      if (ended.test(status)) { inactive = true; continue; }
      if (!available.test(status) && !spent.test(status)) return invalid;
      const issuedText = text(cells[indexes[0]]), balance = text(cells[indexes[2]]), expiry = text(cells[indexes[3]]);
      if (!issuedText || !balance) return loading;
      const issued = day(issuedText);
      const expires = /^(?:[-–—]|never|none|no expir(?:y|ation)|永久(?:有效)?|无|無|永不过期|永不過期)?$/i.test(expiry) ? '' : day(expiry);
      const amounts = pair(balance);
      if (!issued || issued > today || expires === null || (expires && expires < issued) ||
          !amounts || (spent.test(status) && amounts[0] !== 0)) return invalid;
      if (expires && expires < today) {
        if (!spent.test(status)) return invalid;
        inactive = true;
        continue;
      }
      rows.push({issued, expires, cents:amounts[0], total:amounts[1]});
    }
    const usage = summary();
    if (usage) {
      const total = rows.reduce((sum, r) => sum + r.total, 0);
      const used = rows.reduce((sum, r) => sum + r.total - r.cents, 0);
      if ((!inactive && usage[1] !== total) || (usage[1] === total && usage[0] !== used)) return invalid;
    }
    return {state:'ok',rows};
  }
  chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (message?.kind !== 'readGrants' || sender?.id !== chrome.runtime.id || sender.tab ||
        (sender.url && !sender.url.startsWith('chrome-extension://' + chrome.runtime.id + '/')) ||
        window.top !== window || location.href !== page || document.visibilityState !== 'hidden') return;
    let result;
    try { result = read(); } catch { result = {state:'invalid'}; }
    reply(result);
  });
})();
