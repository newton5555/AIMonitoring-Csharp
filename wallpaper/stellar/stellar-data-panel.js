'use strict';
(function (root) {
  /** Manual data panel helpers + wiring. Preview-only; never writes back to Host. */

  const STORAGE_KEY = 'stellar.manual.v1';
  const AGENTS = Object.freeze(['codex', 'claude', 'antigravity', 'qoder']);
  const ACTIVITIES = Object.freeze(['working', 'waiting', 'idle', 'unknown']);

  function clampPct(v) {
    const n = Number(v);
    if (!Number.isFinite(n)) return null;
    return Math.max(0, Math.min(100, n));
  }

  function clampNonNeg(v, max) {
    const n = Number(v);
    if (!Number.isFinite(n) || n < 0) return null;
    return Math.min(max ?? Number.MAX_SAFE_INTEGER, n);
  }

  function hoursFromNow(hours, nowMs) {
    const h = Number(hours);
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
          activity: a.activity || 'working',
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

  function readStoredState() {
    try {
      const raw = localStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw);
      if (!parsed || typeof parsed !== 'object') return null;
      return parsed;
    } catch {
      return null;
    }
  }

  function writeStoredState(state) {
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
    } catch {}
  }

  function clearStoredState() {
    try { localStorage.removeItem(STORAGE_KEY); } catch {}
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
        const included = creditBucket(s.includedTotal, s.includedUsed);
        const overall = clampPct(s.overallUsedPercent) ?? included.usedPercent;
        agents[id] = {
          qoderEdition: 'global',
          creditQuotaStatus: 'fresh',
          creditQuotaObservedAt: new Date(now - 5000).toISOString(),
          creditQuota: {
            edition: 'global',
            plan: 'Manual · Preview',
            overallUsedPercent: overall,
            quotaExceeded: included.remaining <= 0,
            expiresAt: new Date(now + 45 * 86400000).toISOString(),
            included,
            addOn: creditBucket(0, 0)
          },
          todayCredits: clampNonNeg(s.todayCredits, 1e9),
          sevenDayCredits: clampNonNeg((s.todayCredits ?? 0) * 7, 1e9),
          yesterdayCredits: clampNonNeg(s.todayCredits, 1e9),
          monthToDateCredits: clampNonNeg((s.todayCredits ?? 0) * 20, 1e9),
          yearToDateCredits: clampNonNeg((s.todayCredits ?? 0) * 100, 1e9),
          todayNonBillableCredits: 0,
          sevenDayNonBillableCredits: 0,
          recentRateNorm: 0.25,
          activity: ACTIVITIES.includes(s.activity) ? s.activity : 'unknown'
        };
      } else {
        agents[id] = {
          weeklyRemainingPct: clampPct(s.weeklyRemainingPct),
          fiveHourRemainingPct: clampPct(s.fiveHourRemainingPct),
          todayTotalTokens: Math.round(clampNonNeg(s.todayTotalTokens, Number.MAX_SAFE_INTEGER) ?? 0),
          weeklyTotalTokens: Math.round((clampNonNeg(s.todayTotalTokens, Number.MAX_SAFE_INTEGER) ?? 0) * 6),
          yesterdayTokens: Math.round(clampNonNeg(s.todayTotalTokens, Number.MAX_SAFE_INTEGER) ?? 0),
          monthToDateTokens: Math.round((clampNonNeg(s.todayTotalTokens, Number.MAX_SAFE_INTEGER) ?? 0) * 20),
          yearToDateTokens: Math.round((clampNonNeg(s.todayTotalTokens, Number.MAX_SAFE_INTEGER) ?? 0) * 200),
          recentRateNorm: 0.4,
          activity: ACTIVITIES.includes(s.activity) ? s.activity : 'unknown',
          fiveHourResetsAt: hoursFromNow(s.fiveHourRemainingHours, now),
          weeklyResetsAt: hoursFromNow(s.weeklyRemainingHours, now),
          quotaAccountVerified: true,
          quotaPlan: 'Manual · Preview',
          quotaSource: 'current-cli',
          quotaObservedAt: new Date(now - 3000).toISOString()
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
    const slots = [];
    for (const id of AGENTS) {
      const enabled = rootEl.querySelector(`[data-slot="${id}"]`)?.checked === true;
      if (enabled) slots.push(id);
      const block = rootEl.querySelector(`[data-agent="${id}"]`);
      if (!block) continue;
      if (id === 'qoder') {
        agents[id] = {
          enabled,
          activity: block.querySelector('[data-field="activity"]')?.value || 'idle',
          todayCredits: Number(block.querySelector('[data-field="todayCredits"]')?.value),
          includedTotal: Number(block.querySelector('[data-field="includedTotal"]')?.value),
          includedUsed: Number(block.querySelector('[data-field="includedUsed"]')?.value),
          overallUsedPercent: Number(block.querySelector('[data-field="overallUsedPercent"]')?.value)
        };
      } else {
        agents[id] = {
          enabled,
          activity: block.querySelector('[data-field="activity"]')?.value || 'working',
          weeklyRemainingPct: Number(block.querySelector('[data-field="weeklyRemainingPct"]')?.value),
          fiveHourRemainingPct: Number(block.querySelector('[data-field="fiveHourRemainingPct"]')?.value),
          todayTotalTokens: Number(block.querySelector('[data-field="todayTotalTokens"]')?.value),
          fiveHourRemainingHours: Number(block.querySelector('[data-field="fiveHourRemainingHours"]')?.value),
          weeklyRemainingHours: Number(block.querySelector('[data-field="weeklyRemainingHours"]')?.value)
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
      if (slot) slot.checked = enabled.has(id);
      const block = rootEl.querySelector(`[data-agent="${id}"]`);
      const a = state.agents?.[id];
      if (!block || !a) continue;
      for (const [field, value] of Object.entries(a)) {
        if (field === 'enabled') continue;
        const el = block.querySelector(`[data-field="${field}"]`);
        if (el) el.value = value;
        const out = block.querySelector(`output[data-out="${field}"]`);
        if (out && value != null) out.textContent = value;
      }
      block.hidden = !(slot?.checked);
    }
  }

  function initDataPanel(bridge) {
    const panel = document.getElementById('dataPanel');
    const toggle = document.getElementById('dataPanelToggle');
    const closeBtn = document.getElementById('dataPanelClose');
    if (!panel || !toggle || !bridge) return;

    const demo = bridge.getDemoSnapshot?.() || window.STELLAR_DEMO_DATA?.buildInstanceDemoSnapshot?.(Date.now());
    let state = Object.assign(defaultManualState(demo), readStoredState() || {});

    function setOpen(open) {
      panel.classList.toggle('open', open);
      document.body.classList.toggle('data-panel-open', open);
      toggle.setAttribute('aria-expanded', String(open));
    }

    function syncSlotVisibility() {
      for (const id of AGENTS) {
        const slot = panel.querySelector(`[data-slot="${id}"]`);
        const block = panel.querySelector(`[data-agent="${id}"]`);
        if (block) block.hidden = !(slot?.checked);
      }
    }

    function applyCurrent(reason) {
      state = collectStateFromForm(panel) || state;
      writeStoredState(state);
      if (state.mode === 'manual') {
        bridge.setDataMode?.('manual');
        const snap = buildManualSnapshot(state, Date.now());
        bridge.applyManualSnapshot?.(snap, { reason: reason || 'edit' });
      } else {
        bridge.setDataMode?.('follow');
        bridge.resumeFollowData?.();
      }
      syncSlotVisibility();
    }

    fillForm(panel, state);
    syncSlotVisibility();

    toggle.addEventListener('click', () => setOpen(!panel.classList.contains('open')));
    closeBtn?.addEventListener('click', () => setOpen(false));

    panel.querySelectorAll('[name="dataMode"]').forEach(el => {
      el.addEventListener('change', () => applyCurrent('mode'));
    });
    panel.querySelectorAll('[data-slot]').forEach(el => {
      el.addEventListener('change', () => { syncSlotVisibility(); applyCurrent('slots'); });
    });
    panel.querySelectorAll('[data-field]').forEach(el => {
      el.addEventListener('input', () => {
        if (panel.querySelector('[name="dataMode"]:checked')?.value !== 'manual') {
          const manual = panel.querySelector('[name="dataMode"][value="manual"]');
          if (manual) manual.checked = true;
        }
        applyCurrent('field');
      });
      el.addEventListener('change', () => applyCurrent('field'));
    });

    document.getElementById('dataRestoreDemo')?.addEventListener('click', () => {
      const fresh = defaultManualState(bridge.getDemoSnapshot?.() || demo);
      fresh.mode = 'manual';
      state = fresh;
      fillForm(panel, state);
      writeStoredState(state);
      bridge.setDataMode?.('manual');
      bridge.applyManualSnapshot?.(buildManualSnapshot(state, Date.now()), { reason: 'restore-demo' });
      syncSlotVisibility();
    });

    document.getElementById('dataFollowLive')?.addEventListener('click', () => {
      const follow = panel.querySelector('[name="dataMode"][value="follow"]');
      if (follow) follow.checked = true;
      applyCurrent('follow');
    });

    // Restore manual preview after renderer/demo boot.
    if (state.mode === 'manual') {
      queueMicrotask(() => applyCurrent('boot'));
    }

    return {
      getState: () => state,
      applyCurrent,
      setOpen
    };
  }

  const api = {
    STORAGE_KEY, AGENTS, ACTIVITIES,
    clampPct, clampNonNeg, hoursFromNow, creditBucket,
    defaultManualState, readStoredState, writeStoredState, clearStoredState,
    buildManualSnapshot, collectStateFromForm, fillForm, initDataPanel
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_DATA_PANEL = api;
})(typeof window === 'undefined' ? globalThis : window);
