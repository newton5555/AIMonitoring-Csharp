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
        todayTotalTokens: a.todayTotalTokens ?? null, weeklyRemainingPct: a.weeklyRemainingPct ?? null,
        fiveHourRemainingPct: a.fiveHourRemainingPct ?? null, fiveHourRemainingHours: a.fiveHourRemainingHours ?? null,
        weeklyRemainingHours: a.weeklyRemainingHours ?? null,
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
      return !input || input.dataset.unknown === 'true' || input.value === '' ? null : Number(input.value);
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
      for (const [field, value] of Object.entries(a)) {
        if (field === 'enabled') continue;
        const el = block.querySelector(`[data-field="${field}"]`);
        if (el) {
          el.disabled = mode === 'follow';
          if (el.type === 'range') {
            el.dataset.unknown = String(value == null);
            el.value = value ?? el.min ?? '0';
          } else {
            el.value = value ?? '';
            if (el.type === 'number') el.placeholder = '未知';
          }
        }
        const out = block.querySelector(`output[data-out="${field}"]`);
        if (out) out.textContent = value ?? '未知';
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
    let qoderMonthlyPreview = false;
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
      bridge.applyManualSnapshot(buildManualSnapshot(state, Date.now()), { qoderMonthlyPreview });
    }
    function beginManual(next) {
      state = { ...next, mode: 'manual' };
      bridge.setDataMode('manual');
      fillForm(panel, state);
      applyManual();
    }
    function resumeFollow() {
      qoderMonthlyPreview = false;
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
      if (out) out.textContent = e.target.value;
      applyManual();
    }
    panel.querySelectorAll('[data-slot]').forEach(el => el.addEventListener('change', edit));
    panel.querySelectorAll('[data-field]').forEach(el => {
      el.addEventListener(el.type === 'range' || el.type === 'number' ? 'input' : 'change', edit);
      // Unknown slider at min can be set deliberately with Home without moving it.
      if (el.type === 'range') el.addEventListener('keydown', e => {
        if (e.key === 'Home' && el.value === el.min && el.dataset.unknown === 'true') edit(e);
      });
    });
    document.getElementById('dataRestoreDemo')?.addEventListener('click', () => {
      qoderMonthlyPreview = true;
      beginManual(defaultManualState(bridge.getDemoSnapshot()));
    });
    document.getElementById('dataFollowLive')?.addEventListener('click', resumeFollow);
    return { syncFollow, setOpen };
  }

  const api = {
    AGENTS, ACTIVITIES,
    clampPct, clampNonNeg, hoursFromNow, creditBucket,
    defaultManualState, stateFromSnapshot,
    buildManualSnapshot, collectStateFromForm, fillForm, initDataPanel
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_DATA_PANEL = api;
})(typeof window === 'undefined' ? globalThis : window);
