'use strict';
(function (root) {
  /** Manual data panel helpers + wiring. Preview-only; never writes back to Host. */

  const AGENTS = Object.freeze(['codex', 'claude', 'antigravity', 'qoder']);
  const ACTIVITIES = Object.freeze(['working', 'waiting', 'idle', 'unknown']);

  function clampPct(v) {
    const n = v == null || v === '' ? NaN : Number(v);
    if (!Number.isFinite(n)) return null;
    return Math.max(0, Math.min(100, n));
  }

  function clampNonNeg(v, max) {
    const n = v == null || v === '' ? NaN : Number(v);
    if (!Number.isFinite(n) || n < 0) return null;
    return Math.min(max ?? Number.MAX_SAFE_INTEGER, n);
  }

  function roundClean(v, decimals) {
    if (v == null || !Number.isFinite(Number(v))) return null;
    const f = Math.pow(10, decimals);
    return Math.round(Number(v) * f) / f;
  }

  function formatCompactTokens(value) {
    if (value == null || value === '') return '';
    const n = Number(value);
    if (!Number.isFinite(n) || n < 0) return '';
    const trim = (v, digits) => Number(v.toFixed(digits)).toString();
    if (n >= 1e12) return trim(n / 1e12, 2) + 'T';
    if (n >= 1e9) return trim(n / 1e9, 2) + 'B';
    if (n >= 1e6) return trim(n / 1e6, 2) + 'M';
    if (n >= 1e3) return trim(n / 1e3, 1) + 'K';
    return String(Math.round(n));
  }

  function parseCompactTokens(raw) {
    if (raw == null) return null;
    const s = String(raw).trim().replace(/,/g, '');
    if (!s) return null;
    const m = /^(\d+(?:\.\d+)?)\s*([kmbt])?$/i.exec(s);
    if (!m) return null;
    const num = Number(m[1]);
    if (!Number.isFinite(num) || num < 0) return null;
    const mult = { k: 1e3, m: 1e6, b: 1e9, t: 1e12 }[(m[2] || '').toLowerCase()] || 1;
    return Math.round(num * mult);
  }

  function formatFieldValue(field, value) {
    if (value == null || value === '') return null;
    const n = Number(value);
    if (!Number.isFinite(n)) return null;
    if (field === 'fiveHourRemainingHours') return roundClean(n, 1);
    if (field === 'weeklyRemainingHours') return n < 1 && n > 0 ? roundClean(n, 1) : Math.round(n);
    if (field === 'todayCredits') return roundClean(n, 1);
    if (field === 'weeklyRemainingPct' || field === 'fiveHourRemainingPct' || field === 'overallUsedPercent' ||
        field === 'todayTotalTokens' || field === 'includedTotal' || field === 'includedUsed') {
      return Math.round(n);
    }
    return n;
  }

  function hoursFromNow(hours, nowMs) {
    const h = hours == null || hours === '' ? NaN : Number(hours);
    if (!Number.isFinite(h) || h < 0) return null;
    return new Date((Number.isFinite(nowMs) ? nowMs : Date.now()) + h * 3600000).toISOString();
  }

  function creditBucket(total, used) {
    const t = clampNonNeg(total, 1e9) ?? 0;
    const u = Math.min(t, clampNonNeg(used, 1e9) ?? 0);
    const remaining = Math.max(0, t - u);
    const usedPercent = t > 0 ? Math.round((u / t) * 1000) / 10 : 0;
    return { unit: 'credits', total: t, used: u, remaining, usedPercent, available: true };
  }

  function defaultManualState(demoSnap) {
    const agents = {};
    const src = demoSnap?.agents || {};
    const slots = Array.isArray(demoSnap?.agentSlots)
      ? demoSnap.agentSlots
      : ['codex', 'none', 'none', 'none'];
    const enabled = new Set(slots.filter(id => id && id !== 'none'));
    for (const id of AGENTS) {
      const a = src[id] || {};
      if (id === 'qoder') {
        const included = a.creditQuota?.included || { total: 2000, used: 560 };
        agents[id] = {
          enabled: enabled.has(id),
          activity: a.activity || 'idle',
          todayCredits: a.todayCredits ?? 42.5,
          includedTotal: included.total ?? 2000,
          includedUsed: included.used ?? 560,
          overallUsedPercent: a.creditQuota?.overallUsedPercent ?? 28
        };
      } else {
        agents[id] = {
          enabled: enabled.has(id),
          activity: a.activity || 'unknown',
          weeklyRemainingPct: a.weeklyRemainingPct ?? 70,
          fiveHourRemainingPct: a.fiveHourRemainingPct ?? 50,
          todayTotalTokens: a.todayTotalTokens ?? 1000000,
          fiveHourRemainingHours: 2.2,
          weeklyRemainingHours: 80
        };
      }
    }
    return {
      mode: 'follow',
      agentSlots: slots,
      agents
    };
  }

  function stateFromSnapshot(snapshot) {
    const agentSlots = [...(snapshot?.agentSlots || [])];
    const agents = {};
    for (const id of AGENTS) {
      const a = snapshot?.agents?.[id] || {};
      agents[id] = { enabled: agentSlots.includes(id), activity: a.activity || 'unknown' };
      if (id === 'qoder') Object.assign(agents[id], {
        qoderEdition: a.qoderEdition ?? 'global',
        todayCredits: a.todayCredits ?? null, includedTotal: a.creditQuota?.included?.total ?? null,
        includedUsed: a.creditQuota?.included?.used ?? null, overallUsedPercent: a.creditQuota?.overallUsedPercent ?? null
      });
      else Object.assign(agents[id], {
        todayTokenScope: a.todayTokenScope,
        todayTotalTokens: a.todayTotalTokens ?? null, weeklyRemainingPct: a.weeklyRemainingPct ?? null,
        fiveHourRemainingPct: a.fiveHourRemainingPct ?? null,
        fiveHourRemainingHours: formatFieldValue('fiveHourRemainingHours', a.fiveHourRemainingHours),
        weeklyRemainingHours: formatFieldValue('weeklyRemainingHours', a.weeklyRemainingHours),
        fiveHourResetsAt: a.fiveHourResetsAt ?? null, weeklyResetsAt: a.weeklyResetsAt ?? null
      });
    }
    return { mode: 'follow', agentSlots, agents };
  }

  /**
   * Build a STELLAR_BRIDGE snapshot from panel values.
   * Qoder never gets 5h/weekly reset orbits.
   */
  function buildManualSnapshot(state, nowMs) {
    const now = Number.isFinite(nowMs) ? nowMs : Date.now();
    const agentsIn = state?.agents || {};
    const slots = Array.isArray(state?.agentSlots)
      ? state.agentSlots.slice(0, 4)
      : ['codex', 'claude', 'antigravity', 'qoder'];
    const agents = {};
    for (const id of AGENTS) {
      const s = agentsIn[id] || {};
      if (id === 'qoder') {
        const hasBucket = clampNonNeg(s.includedTotal, 1e9) !== null && clampNonNeg(s.includedUsed, 1e9) !== null;
        const included = hasBucket ? creditBucket(s.includedTotal, s.includedUsed) : null;
        const overall = clampPct(s.overallUsedPercent);
        const edition = s.qoderEdition === 'cn' ? 'cn' : 'global';
        agents[id] = {
          qoderEdition: edition,
          creditQuotaStatus: included || overall != null ? 'fresh' : null,
          creditQuota: included || overall != null ? { edition, plan: 'Manual · Preview',
            overallUsedPercent: overall, included, quotaExceeded: included?.total > 0 ? included.remaining <= 0 : null } : null,
          todayCredits: clampNonNeg(s.todayCredits, 1e9),
          activity: ACTIVITIES.includes(s.activity) ? s.activity : 'unknown'
        };
      } else {
        agents[id] = {
          weeklyRemainingPct: clampPct(s.weeklyRemainingPct),
          fiveHourRemainingPct: clampPct(s.fiveHourRemainingPct),
          todayTotalTokens: clampNonNeg(s.todayTotalTokens) == null ? null : Math.round(clampNonNeg(s.todayTotalTokens)),
          activity: ACTIVITIES.includes(s.activity) ? s.activity : 'unknown',
          fiveHourResetsAt: s.fiveHourResetsAt ?? hoursFromNow(s.fiveHourRemainingHours, now),
          weeklyResetsAt: s.weeklyResetsAt ?? hoursFromNow(s.weeklyRemainingHours, now)
        };
      }
    }
    return {
      generatedAt: new Date(now).toISOString(),
      agentSlots: slots,
      agents
    };
  }

  function collectStateFromForm(rootEl) {
    if (!rootEl) return null;
    const mode = rootEl.querySelector('[name="dataMode"]:checked')?.value === 'manual' ? 'manual' : 'follow';
    const agents = {};
    const read = (block, field) => {
      const input = block.querySelector(`[data-field="${field}"]`);
      if (!input || input.dataset.unknown === 'true' || input.value.trim() === '') return null;
      return field === 'todayTotalTokens' ? parseCompactTokens(input.value) : Number(input.value);
    };
    for (const id of AGENTS) {
      const enabled = rootEl.querySelector(`[data-slot="${id}"]`)?.checked === true;
      const block = rootEl.querySelector(`[data-agent="${id}"]`);
      if (!block) continue;
      if (id === 'qoder') {
        agents[id] = {
          enabled,
          activity: block.querySelector('[data-field="activity"]')?.value || 'unknown',
          todayCredits: read(block, 'todayCredits'),
          includedTotal: read(block, 'includedTotal'),
          includedUsed: read(block, 'includedUsed'),
          overallUsedPercent: read(block, 'overallUsedPercent')
        };
      } else {
        agents[id] = {
          enabled,
          activity: block.querySelector('[data-field="activity"]')?.value || 'unknown',
          weeklyRemainingPct: read(block, 'weeklyRemainingPct'),
          fiveHourRemainingPct: read(block, 'fiveHourRemainingPct'),
          todayTotalTokens: read(block, 'todayTotalTokens'),
          fiveHourRemainingHours: read(block, 'fiveHourRemainingHours'),
          weeklyRemainingHours: read(block, 'weeklyRemainingHours')
        };
      }
    }
    // Keep four slot slots: enabled agents first, then none.
    const agentSlots = AGENTS.map(id => (agents[id]?.enabled ? id : 'none'));
    // Prefer compact order without leading none gaps if possible
    const compact = agentSlots.filter(id => id !== 'none');
    while (compact.length < 4) compact.push('none');
    return { mode, agentSlots: compact, agents };
  }

  function fillForm(rootEl, state) {
    if (!rootEl || !state) return;
    const mode = state.mode === 'manual' ? 'manual' : 'follow';
    const radio = rootEl.querySelector(`[name="dataMode"][value="${mode}"]`);
    if (radio) radio.checked = true;
    const enabled = new Set((state.agentSlots || []).filter(id => id && id !== 'none'));
    for (const id of AGENTS) {
      const slot = rootEl.querySelector(`[data-slot="${id}"]`);
      if (slot) { slot.checked = enabled.has(id); slot.disabled = mode === 'follow'; }
      const block = rootEl.querySelector(`[data-agent="${id}"]`);
      const a = state.agents?.[id];
      if (!block || !a) continue;
      const source = block.querySelector('[data-today-label]');
      if (source) source.textContent = mode === 'follow' && a.todayTokenScope === 'account' ? '账号今日 Token' : '今日 Token';
      for (const [field, value] of Object.entries(a)) {
        if (field === 'enabled') continue;
        const el = block.querySelector(`[data-field="${field}"]`);
        const shown = field === 'todayTotalTokens'
          ? (value == null ? '' : formatCompactTokens(value))
          : ((el && (el.type === 'range' || el.type === 'number')) ? formatFieldValue(field, value) : value);
        if (el) {
          el.disabled = mode === 'follow';
          if (el.type === 'range') {
            el.dataset.unknown = String(shown == null);
            el.value = shown ?? el.min ?? '0';
          } else {
            el.value = shown ?? '';
            if (el.type === 'number' || el.type === 'text') el.placeholder = '未知';
          }
        }
        const out = block.querySelector(`output[data-out="${field}"]`);
        if (out) out.textContent = shown == null ? '未知' : (shown + '%');
      }
      block.hidden = !(slot?.checked);
    }
  }

  function initDataPanel(bridge) {
    const panel = document.getElementById('dataPanel');
    const toggle = document.getElementById('dataPanelToggle');
    const closeBtn = document.getElementById('dataPanelClose');
    if (!panel || !toggle || !bridge) return;

    let state = stateFromSnapshot(bridge.getFollowSnapshot());
    function setOpen(open) {
      if (open) {
        if (!window.matchMedia('(min-width: 1024px)').matches) bridge.dismissAgentDetails();
        if (state.mode === 'follow') syncFollow(bridge.getFollowSnapshot());
      }
      panel.classList.toggle('open', open);
      document.body.classList.toggle('data-panel-open', open);
      toggle.setAttribute('aria-expanded', String(open));
      if (open) closeBtn?.focus();
      else if (panel.contains(document.activeElement)) toggle.focus();
    }
    function syncFollow(snapshot) {
      if (state.mode !== 'follow') return;
      state = stateFromSnapshot(snapshot);
      fillForm(panel, state);
    }
    function applyManual() {
      bridge.applyManualSnapshot(buildManualSnapshot(state, Date.now()));
    }
    function beginManual(next) {
      state = { ...next, mode: 'manual' };
      bridge.setDataMode('manual');
      fillForm(panel, state);
      applyManual();
    }
    function resumeFollow() {
      if (state.mode === 'follow') return;
      state.mode = 'follow';
      bridge.resumeFollowData();
      syncFollow(bridge.getFollowSnapshot());
    }
    fillForm(panel, state);
    toggle.addEventListener('click', () => setOpen(!panel.classList.contains('open')));
    closeBtn?.addEventListener('click', () => setOpen(false));
    panel.addEventListener('keydown', event => {
      if (event.key !== 'Escape') return;
      event.stopPropagation();
      setOpen(false);
    });
    panel.querySelectorAll('[name="dataMode"]').forEach(el => el.addEventListener('change', () => {
      if (el.value === 'manual') beginManual(stateFromSnapshot(bridge.getFollowSnapshot()));
      else resumeFollow();
    }));
    function edit(e) {
      if (state.mode !== 'manual') return;
      if (e.target.dataset.field) e.target.dataset.unknown = 'false';
      const next = collectStateFromForm(panel);
      next.agents.qoder.qoderEdition = state.agents.qoder.qoderEdition;
      for (const id of ['codex', 'claude', 'antigravity']) {
        for (const [hours, end] of [['fiveHourRemainingHours','fiveHourResetsAt'],['weeklyRemainingHours','weeklyResetsAt']]) {
          if (state.agents[id][hours] === next.agents[id][hours]) next.agents[id][end] = state.agents[id][end];
          else next.agents[id][end] = hoursFromNow(next.agents[id][hours], Date.now());
        }
      }
      // Keep the original order of selected stars; append newly enabled slots.
      const kept = state.agentSlots.filter(id => id !== 'none' && next.agentSlots.includes(id));
      next.agentSlots = [...kept, ...next.agentSlots.filter(id => id !== 'none' && !kept.includes(id))];
      while (next.agentSlots.length < 4) next.agentSlots.push('none');
      state = next;
      for (const block of panel.querySelectorAll('[data-agent]')) block.hidden = !state.agentSlots.includes(block.dataset.agent);
      const out = e.target.parentElement?.querySelector('output');
      if (out) out.textContent = e.target.value + '%';
      applyManual();
    }
    panel.querySelectorAll('[data-slot]').forEach(el => el.addEventListener('change', edit));
    panel.querySelectorAll('[data-field]').forEach(el => {
      el.addEventListener(el.type === 'range' || el.type === 'number' || el.type === 'text' ? 'input' : 'change', edit);
      if (el.dataset.field === 'todayTotalTokens') el.addEventListener('blur', () => {
        const parsed = parseCompactTokens(el.value);
        if (parsed != null) el.value = formatCompactTokens(parsed);
      });
      // Unknown slider at min can be set deliberately with Home without moving it.
      if (el.type === 'range') el.addEventListener('keydown', e => {
        if (e.key === 'Home' && el.value === el.min && el.dataset.unknown === 'true') edit(e);
      });
    });
    document.getElementById('dataRestoreDemo')?.addEventListener('click', () => {
      beginManual(defaultManualState(bridge.getDemoSnapshot()));
    });
    document.getElementById('dataFollowLive')?.addEventListener('click', resumeFollow);
    return { syncFollow, setOpen };
  }

  // The focused star owns this view. Telemetry may refresh every few seconds,
  // but only a changed source/calendar or an explicit action replaces the series.
  function initRecentUsage(read, checkContext) {
    const section = document.getElementById('recentUsage');
    const panel = section.parentElement;
    const find = selector => section.querySelector(selector);
    const toggle = find('#recentToggle'), body = find('#recentBody');
    const status = find('[role=status]'), retry = find('[data-retry]');
    const series = find('[data-series]'), bars = find('.recent-bars');
    const prev = find('[data-step="-1"]'), next = find('[data-step="1"]');
    const {adaptRecentDays,recentAmount} = root.STELLAR_TELEMETRY;
    let identity, context, pending, expiry, cooldown, retryAt = 0;
    let rows = [], selected = 14;

    function reset() {
      pending?.abort();
      pending = null;
      clearTimeout(expiry);
      clearTimeout(cooldown);
      body.removeAttribute('aria-busy');
      series.hidden = retry.hidden = true;
      rows = [];
      bars.replaceChildren();
      for (const el of series.querySelectorAll('span,strong,b')) el.textContent = '';
      status.textContent = '';
    }
    function collapse(restoreFocus = false) {
      if (body.hidden) return false;
      reset();
      body.hidden = true;
      toggle.setAttribute('aria-expanded','false');
      panel.classList.remove('recent-open');
      panel.scrollTop = 0;
      if (restoreFocus) toggle.focus();
      return true;
    }
    function sync(provider, current) {
      const key = JSON.stringify([provider,current?.edition,current?.localDate,current?.timeZoneId]);
      if (key === identity) return;
      identity = key;
      collapse();
      context = current;
      section.hidden = !provider;
      if (provider) panel.scrollTop = 0;
    }
    function reveal() {
      // Scroll the detail area only, never pan the wallpaper or move keyboard focus.
      if (panel.scrollHeight > panel.clientHeight) panel.scrollTop = panel.scrollHeight;
    }
    function message(text, canRetry = false) {
      status.textContent = text;
      retry.hidden = !canRetry;
      retry.disabled = retryAt > Date.now();
      if (retry.disabled) cooldown = setTimeout(() => { retry.disabled = false; },retryAt-Date.now());
      reveal();
    }
    function showDay(index, commit = false) {
      if (!rows[index]) return;
      if (commit) selected = index;
      const day = rows[index];
      find('output span').textContent = day.label;
      find('output b').textContent = day.amount;
      Array.from(bars.children).forEach((button,i) => {
        button.tabIndex = i === selected ? 0 : -1;
        button.setAttribute('aria-pressed',String(i === selected));
        button.classList.toggle('reading',i === index);
      });
      prev.disabled = selected === 0;
      next.disabled = selected === 14;
    }
    function render(days) {
      const credits = context.provider === 'qoder';
      const unit = credits ? '计费积分' : 'Token';
      const edition = context.edition === 'cn' ? '国内版' : '国际版';
      const values = days.map(day => credits ? day.totalCredits : day.totalTokens);
      const known = values.filter(v => v !== null);
      const peak = Math.max(0,...known);
      const source = credits ? '本机 · ' + edition : '本机';
      find('[data-source]').textContent = credits ? source + ' · 已记录' : '本机已记录用量';
      find('[data-known]').textContent = '已知 ' + known.length + ' / 15 天';
      find('strong').textContent = recentAmount(values);
      find('.recent-total span').textContent = unit;
      rows = days.map(({date},i) => {
        const label = date + (i === 14 ? ' · 截至目前' : '');
        const v = values[i];
        const amount = v === null ? '未知' : recentAmount([v]) + ' ' + unit;
        const button = document.createElement('button');
        button.type = 'button';
        button.className = v === null ? 'unknown' : v === 0 ? 'zero' : 'positive';
        button.setAttribute('aria-label',source + ' ' + label + ' ' + amount);
        if (v > 0) button.style.setProperty('--height',(100*v/peak)+'%');
        button.addEventListener('pointermove', e => {
          if (e.pointerType === 'mouse' && !button.classList.contains('reading')) showDay(i);
        });
        button.addEventListener('click', () => showDay(i,true));
        button.addEventListener('focus', () => showDay(i,true));
        bars.append(button);
        return {label,amount};
      });
      const axis = section.querySelectorAll('.recent-axis span');
      axis[0].textContent = days[0].date.slice(5).replace('-','/');
      axis[1].textContent = days[7].date.slice(5).replace('-','/');
      axis[2].textContent = '今天';
      showDay(14,true);
      status.textContent = '';
      series.hidden = false;
      reveal();
      expiry = setTimeout(() => {
        reset();
        message('用量快照已超过 5 分钟，请重新读取',true);
      },300000);
    }
    async function load() {
      checkContext();
      if (body.hidden || pending) return;
      reset();
      if (!context) return message('等待本机用量与日期更新，请稍后重新展开');
      if (Date.now() < retryAt) return message('本机后台繁忙，请稍后重试',true);
      const request = pending = new AbortController();
      const timer = setTimeout(() => {
        if (pending !== request) return;
        reset();
        message('读取超时',true);
      },5000);
      body.setAttribute('aria-busy','true');
      message('正在读取本机用量…');
      try {
        const data = await read(context.provider, request.signal);
        checkContext();
        if (pending !== request) return;
        const days = adaptRecentDays(data,context);
        if (!days.length) return message('用量格式、日期或版别不匹配，请稍后重试',true);
        render(days);
      } catch (error) {
        checkContext();
        if (pending !== request) return;
        if (error.status === 429) retryAt = Date.now()+3000;
        const errors = {
          401:'请先重新授权连接本机后台', 403:'壁纸请求未通过本机校验',
          404:'此来源未启用或后台未支持历史用量', 429:'本机后台繁忙，请稍后重试',
          503:'本机用量暂不可用，请稍后重试'
        };
        message(errors[error.status] ?? (error instanceof SyntaxError ? '用量格式异常' : '读取本机用量失败'),true);
      } finally {
        clearTimeout(timer);
        if (pending === request) {
          pending = null;
          body.removeAttribute('aria-busy');
        }
      }
    }
    toggle.addEventListener('click', () => {
      if (collapse()) return;
      body.hidden = false;
      toggle.setAttribute('aria-expanded','true');
      panel.classList.add('recent-open');
      load();
    });
    retry.addEventListener('click', () => { toggle.focus(); load(); });
    bars.addEventListener('pointerleave', () => showDay(selected));
    bars.addEventListener('keydown', e => {
      const target = {ArrowLeft:selected-1, ArrowRight:selected+1, Home:0, End:14}[e.key];
      if (!Number.isInteger(target)) return;
      e.preventDefault();
      bars.children[target]?.focus();
    });
    prev.addEventListener('click', () => showDay(selected-1,true));
    next.addEventListener('click', () => showDay(selected+1,true));
    return {sync,collapse};
  }

  const api = {
    AGENTS, ACTIVITIES,
    clampPct, clampNonNeg, hoursFromNow, creditBucket,
    defaultManualState, stateFromSnapshot,
    buildManualSnapshot, collectStateFromForm, fillForm, initDataPanel, initRecentUsage
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_DATA_PANEL = api;
})(typeof window === 'undefined' ? globalThis : window);
