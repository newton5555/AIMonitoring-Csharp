(() => {
  'use strict';

  const settings = window.STELLAR_SETTINGS || {};
  const slotKeys = Array.from({length: window.STELLAR_TELEMETRY.activeSlotCount}, (_, i) => 'slot'+(i+1));
  const creditFmt = window.STELLAR_TELEMETRY.formatCredits;
  const finite = (value, fallback, min, max) => typeof value === 'number' && Number.isFinite(value) ? Math.max(min, Math.min(max, value)) : fallback;
  const oneOf = (v, values, fallback) => values.includes(v) ? v : fallback;
  const canvas = document.getElementById('gl');
  const gl = canvas.getContext('webgl2', {
    antialias: true, alpha: false, depth: false, stencil: false,
    powerPreference: 'high-performance', preserveDrawingBuffer: false
  });
  if (!gl) {
    document.getElementById('fallbackNotice').style.display = 'flex';
    return;
  }

  // =========================================================================
  // 1–6 Star Staggered Constellation Presets (Astronomical Balance + Negative Space)
  // =========================================================================
  const CONSTELLATION_LAYOUTS = window.STELLAR_TELEMETRY.constellationLayouts;
  
  const BRAND_SVGS = {
    codex: `<g stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" fill="none">
      <circle cx="32" cy="32" r="7.5" fill="currentColor" fill-opacity="0.16"/>
      <path d="M32 10 L43 16.5 L43 29.5 M51 21 L51 34 L39.5 40.5 M51 43 L39.5 49.5 L28 43 M32 54 L21 47.5 L21 34.5 M13 43 L13 30 L24.5 23.5 M13 21 L24.5 14.5 L36 21"/>
    </g>`,
    claude: `<g stroke="currentColor" stroke-width="2.8" stroke-linecap="round" fill="none">
      <line x1="32" y1="10" x2="32" y2="54"/><line x1="10" y1="32" x2="54" y2="32"/>
      <line x1="16.4" y1="16.4" x2="47.6" y2="47.6"/><line x1="47.6" y1="16.4" x2="16.4" y2="47.6"/>
      <circle cx="32" cy="32" r="4.5" fill="currentColor" stroke="none"/>
    </g>`,
  };

  BRAND_SVGS.antigravity = `<defs>
    <clipPath id="agyStarClip"><path d="M32 5 C34.8 21.2 42.8 29.2 59 32 C42.8 34.8 34.8 42.8 32 59 C29.2 42.8 21.2 34.8 5 32 C21.2 29.2 29.2 21.2 32 5 Z"/></clipPath>
    <radialGradient id="agyRed" cx="50%" cy="8%" r="58%"><stop offset="0%" stop-color="#EA4335"/><stop offset="65%" stop-color="#EA4335" stop-opacity="0.72"/><stop offset="100%" stop-color="#EA4335" stop-opacity="0"/></radialGradient>
    <radialGradient id="agyYel" cx="8%" cy="50%" r="58%"><stop offset="0%" stop-color="#FBBC04"/><stop offset="62%" stop-color="#FBBC04" stop-opacity="0.78"/><stop offset="100%" stop-color="#FBBC04" stop-opacity="0"/></radialGradient>
    <radialGradient id="agyGrn" cx="50%" cy="92%" r="58%"><stop offset="0%" stop-color="#34A853"/><stop offset="62%" stop-color="#34A853" stop-opacity="0.78"/><stop offset="100%" stop-color="#34A853" stop-opacity="0"/></radialGradient>
    <radialGradient id="agyBlu" cx="90%" cy="50%" r="66%"><stop offset="0%" stop-color="#4285F4"/><stop offset="65%" stop-color="#4285F4" stop-opacity="0.88"/><stop offset="100%" stop-color="#4285F4" stop-opacity="0"/></radialGradient>
  </defs>
  <g clip-path="url(#agyStarClip)">
    <rect x="0" y="0" width="64" height="64" fill="#4285F4"/>
    <rect x="0" y="0" width="64" height="64" fill="url(#agyRed)"/>
    <rect x="0" y="0" width="64" height="64" fill="url(#agyYel)"/>
    <rect x="0" y="0" width="64" height="64" fill="url(#agyGrn)"/>
    <rect x="0" y="0" width="64" height="64" fill="url(#agyBlu)"/>
  </g>`;
  function createAgentStar(cfg) {
    return {
      id: cfg.id, name: cfg.name, shortName: cfg.shortName || cfg.name,
      dotHex: cfg.dotHex, palette: cfg.palette,
      launchCmdHint: cfg.launchCmdHint,
      weeklyRemainingPct: cfg.weekly,
      fiveHourRemainingPct: cfg.fiveH,
      todayTotalTokens: cfg.tokens,
      recentRateNorm: cfg.rate,
      fiveHourRemainingMin: cfg.fiveHRem,
      weeklyRemainingHours: cfg.weeklyRem,
      activity: cfg.activity,
      posX: 0, posY: 0, curPosX: 0, curPosY: 0,
      localRotX: 0, localRotY: 0, targetLocalRotX: 0, targetLocalRotY: 0,
      curScaleBoost: 1.0, curDim: 1.0,
      curWeekly: (cfg.weekly ?? 62) / 100,
      curFiveH: (cfg.fiveH ?? 45) / 100,
      curTokens: Math.min(1, (cfg.tokens ?? 200000) / 765000),
      curRate: cfg.rate ?? 0.25,
      curFlowSpeed: 1.0,
      curUnknown: 0.0,
      curFiveHProg: 1.0 - (cfg.fiveHRem ?? 150) / 300,
      curWeeklyProg: 1.0 - (cfg.weeklyRem ?? 84) / 168,
      curFiveHOrbKnown: 1.0,
      curWeeklyOrbKnown: 1.0,
      igniteTimer: -1, rebirthTimer: -1, dailyDissipateTimer: -1,
      _telemetrySeen: false, _eventGuard: null, curVeil: 1.0, curActivityDim: 1.0,
      phaseOffset: cfg.phaseOffset
    };
  }

  // Phase 1 active pair: Codex + Claude Code; slots 3–6 demonstrate future 6-agent constellation scaling
  const AGENTS = [
    createAgentStar({
      id: 'codex', name: 'Codex', dotHex: '#52e5ff', launchCmdHint: 'codex',
      palette: { core: [0.86, 0.98, 1.00], mid: [0.14, 0.74, 1.00], outer: [0.04, 0.24, 0.72] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 0.0
    }),
    createAgentStar({
      id: 'claude', name: 'Claude Code', shortName: 'Claude', dotHex: '#ffb85c', launchCmdHint: 'claude',
      palette: { core: [1.00, 0.95, 0.82], mid: [1.00, 0.60, 0.18], outer: [0.68, 0.20, 0.05] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 2.3
    }),
    createAgentStar({
      id: 'antigravity', name: 'Antigravity', shortName: 'Antigravity', dotHex: '#a7a4ff', launchCmdHint: 'agy',
      palette: { core: [0.89, 0.92, 1.00], mid: [0.42, 0.48, 1.00], outer: [0.27, 0.08, 0.72] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 4.6
    }),
    createAgentStar({
      id: 'qoder', name: 'Qoder', dotHex: '#2adb5c', launchCmdHint: 'qoder',
      palette: { core: [0.88,1.0,0.90], mid: [0.16,0.86,0.36], outer: [0.02,0.34,0.18] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 6.9
    }),
  ];
  const agentById = id => AGENTS.find(a => a.id === id);
  for (const a of AGENTS) {
    Object.assign(a, { weeklyRemainingPct:null, fiveHourRemainingPct:null, quotaAccountVerified:null, todayTotalTokens:null, weeklyTotalTokens:null, todayCredits:null, sevenDayCredits:null, yesterdayCredits:null, monthToDateCredits:null, yearToDateCredits:null, todayNonBillableCredits:null, sevenDayNonBillableCredits:null, curWeekTokens:0,
      yesterdayTokens:null, monthToDateTokens:null, yearToDateTokens:null, recentRateNorm:null, fiveHourRemainingMin:null, weeklyRemainingHours:null, activity:'unknown',
      curWeekly:0.16, curFiveH:0.10, curTokens:0, curRate:0, curUnknown:1,
      curFiveHOrbKnown:0, curWeeklyOrbKnown:0, fiveHourResetsAt:null, weeklyResetsAt:null });
  }

  // file:// and local Host HTML previews default sharper than WE's balanced "high".
  const sharpHtmlPreview = location.protocol === 'file:' ||
    (location.protocol === 'http:' && location.hostname === '127.0.0.1' &&
      new URLSearchParams(location.hash.slice(1)).get('we') !== '1');
  const config = {
    agentSlots: window.STELLAR_TELEMETRY.normalizeAgentSlots(settings.agentSlots, settings.visibleCount),
    starScale: finite(settings.starScale, 1.05, 0.55, 1.30),
    offsetY: finite(settings.offsetY, 0, -0.2, 0.2),
    particleDensity: finite(settings.particleDensity, 0.8, 0.25, 1),
    animSpeed: finite(settings.animSpeed, 1, 0.3, 2),
    autoRotateRate: finite(settings.autoRotateRate, 0.024, 0.0, 0.08),
    volumeFlow: finite(settings.volumeFlow, 1.0, 0.25, 2),
    ribbonFlow: finite(settings.ribbonFlow, 1.0, 0.25, 2),
    particleFlow: finite(settings.particleFlow, 1.12, 0.25, 2),
    mouseMode: oneOf(settings.mouseMode, ['attract','repel','off'], 'attract'),
    quality: oneOf(settings.quality, ['low','high','ultra'], sharpHtmlPreview ? 'ultra' : 'high'),
    fpsLimit: finite(settings.fps, sharpHtmlPreview ? 60 : 45, 1, 60),
    showIcons: settings.showIcons === true,
    showSummary: false,
    showDetails: true,
    lastTelemetryAt: 0,
    lastGeneratedAt: -Infinity,
    paused: false,
    focusedId: null, hoverPart: 0, curHoverPart: 0, curHoverAmt: 0.0, stageAngle: 0.0, targetStageAngle: 0.0,
    // Launch integration intentionally deferred. No command execution in this version.
    rotX: 0.20, rotY: 0.0, targetRotX: 0.20, targetRotY: 0.0,
    mouseNDC: [0, 0], mouseActive: 0, mouseTargetActive: 0,
    isDragging: false, dragStartX: 0, dragStartY: 0, dragMoved: false
  };

  function getVisibleAgents() {
    return config.agentSlots.map(agentById).filter(Boolean);
  }

  // =========================================================================
  // Backend Bridge & Launch Contract (window.STELLAR_BRIDGE)
  // =========================================================================
  // Full normalized snapshots replace, never merge, telemetry. No fake quota recovery.
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  let dataPanel, latestFollowFrame, followSlots;
  let hoveredAgentId = null;
  function publishFollowData() {
    if (document.body.dataset.manual !== 'true')
      dataPanel?.syncFollow(window.STELLAR_BRIDGE.getFollowSnapshot());
  }

  function fireMotionEvent(a, kind, key) {
    if (reducedMotion.matches || document.body.dataset.live !== 'true') return;
    const events = window.STELLAR_EVENTS;
    if (!events || !key) return;
    const marked = events.markEvent(a._eventGuard, key, Date.now());
    a._eventGuard = marked.guard;
    if (!marked.fired) return;
    if (kind === 'ignite' && a.igniteTimer < 0) a.igniteTimer = 0;
    if (kind === 'rebirth' && a.rebirthTimer < 0) a.rebirthTimer = 0;
  }

  function applyBackendSnapshot(payload) {
    if (!payload || !payload.agents || Array.isArray(payload.agents)) return false;
    const generated = Date.parse(payload.generatedAt);
    if (!Number.isFinite(generated) || generated <= config.lastGeneratedAt || generated > Date.now() + 30000) return false;
    config.lastGeneratedAt = generated;
    config.lastTelemetryAt = Date.now();
    for (const a of AGENTS) {
      const src = payload.agents[a.id] || {};
      const number = (v, max) => typeof v === 'number' && Number.isFinite(v) && v >= 0 && v <= max ? v : null;
      const stamp = v => typeof v === 'string' && Number.isFinite(Date.parse(v)) ? v : null;
      const prev = {
        telemetrySeen: a._telemetrySeen === true,
        fiveHourRemainingPct: a.fiveHourRemainingPct,
        weeklyRemainingPct: a.weeklyRemainingPct,
        fiveHourResetsAt: a.fiveHourResetsAt,
        weeklyResetsAt: a.weeklyResetsAt,
        activity: a.activity,
        creditRemainingPercent: a.creditQuota?.remainingPercent ?? null
      };
      a.quotaFailure = typeof src.quotaFailure === 'string' ? src.quotaFailure : null;
      a.quotaPlan = typeof src.quotaPlan === 'string' ? src.quotaPlan.slice(0,100) : null;
      a.quotaSource = ['headless','current-cli','statusline','island-cache','desktop-global','desktop-cn'].includes(src.quotaSource) ? src.quotaSource : null;
      a.quotaObservedAt = stamp(src.quotaObservedAt);
      a.historicalWeeklyRemainingPct = number(src.historicalWeeklyRemainingPct,100);
      a.historicalFiveHourRemainingPct = number(src.historicalFiveHourRemainingPct,100);
      a.historicalWeeklyObservedAt = stamp(src.historicalWeeklyObservedAt ?? src.historicalQuotaObservedAt);
      a.historicalFiveHourObservedAt = stamp(src.historicalFiveHourObservedAt ?? src.historicalQuotaObservedAt);
      a.historicalQuotaObservedAt = stamp(src.historicalQuotaObservedAt);
      a.quotaAccountVerified = typeof src.quotaAccountVerified === 'boolean' ? src.quotaAccountVerified : null;
      a.weeklyRemainingPct = a.id === 'qoder' ? null : number(src.weeklyRemainingPct, 100);
      if (a.id === 'qoder') {
        const edition = src.qoderEdition === 'cn' ? 'cn' : 'global';
        if (a.qoderEdition !== edition && config.focusedId === 'qoder') renderConsumptionHistory(null, '正在读取当前版本日统计');
        a.qoderEdition = edition;
      }
      a.creditQuota = a.id === 'qoder' && src.creditQuotaStatus === 'fresh' ? window.STELLAR_TELEMETRY.normalizeCreditAccountQuota(src.creditQuota, a.qoderEdition) : null;
      a.historicalCreditQuota = a.id === 'qoder' ? window.STELLAR_TELEMETRY.normalizeCreditAccountQuota(src.historicalCreditQuota, a.qoderEdition) : null;
      a.historicalCreditSource = a.id === 'qoder' ? oneOf(src.historicalCreditSource,['current-cli','desktop-global','desktop-cn'],null) : null;
      a.creditQuotaStatus = a.id === 'qoder' ? oneOf(src.creditQuotaStatus,['fresh','stale','failed','ambiguous','unknown'],'unknown') : null;
      a.creditQuotaObservedAt = a.id === 'qoder' ? stamp(src.creditQuotaObservedAt) : null;
      a.todayCredits = a.id === 'qoder' ? number(src.todayCredits, Number.MAX_SAFE_INTEGER) : null;
      a.sevenDayCredits = a.id === 'qoder' ? number(src.sevenDayCredits, Number.MAX_SAFE_INTEGER) : null;
      a.yesterdayCredits = a.id === 'qoder' ? number(src.yesterdayCredits, Number.MAX_SAFE_INTEGER) : null;
      a.monthToDateCredits = a.id === 'qoder' ? number(src.monthToDateCredits, Number.MAX_SAFE_INTEGER) : null;
      a.yearToDateCredits = a.id === 'qoder' ? number(src.yearToDateCredits, Number.MAX_SAFE_INTEGER) : null;
      a.todayNonBillableCredits = a.id === 'qoder' ? number(src.todayNonBillableCredits, Number.MAX_SAFE_INTEGER) : null;
      a.sevenDayNonBillableCredits = a.id === 'qoder' ? number(src.sevenDayNonBillableCredits, Number.MAX_SAFE_INTEGER) : null;
      a.fiveHourRemainingPct = a.id === 'qoder' ? null : number(src.fiveHourRemainingPct, 100);
      const newDay = typeof src.localDate === 'string' ? src.localDate : null;
      if (a.localDate && newDay && newDay > a.localDate && a.todayTotalTokens !== null && a.todayTotalTokens > 0)
        a.dailyDissipateTimer = 0;
      a.localDate = newDay;
      a.todayTotalTokens = a.id !== 'qoder' && Number.isSafeInteger(src.todayTotalTokens) ? number(src.todayTotalTokens, Number.MAX_SAFE_INTEGER) : null;
      a.todayTokenScope = src.todayTokenScope === 'account' ? 'account' : 'local';
      a.accountRecentSevenTokens = Number.isSafeInteger(src.accountRecentSevenTokens) && src.accountRecentSevenTokens >= 0 ? src.accountRecentSevenTokens : null;
      a.accountLastReportedDate = typeof src.accountLastReportedDate === 'string' ? src.accountLastReportedDate : null;
      a.weeklyTotalTokens = a.id !== 'qoder' && Number.isSafeInteger(src.weeklyTotalTokens) ? number(src.weeklyTotalTokens, Number.MAX_SAFE_INTEGER) : null;
      a.yesterdayTokens = Number.isSafeInteger(src.yesterdayTokens) ? number(src.yesterdayTokens, Number.MAX_SAFE_INTEGER) : null;
      a.monthToDateTokens = Number.isSafeInteger(src.monthToDateTokens) ? number(src.monthToDateTokens, Number.MAX_SAFE_INTEGER) : null;
      a.yearToDateTokens = Number.isSafeInteger(src.yearToDateTokens) ? number(src.yearToDateTokens, Number.MAX_SAFE_INTEGER) : null;
      a.recentRateNorm = number(src.recentRateNorm, 1);
      a.fiveHourResetsAt = a.id === 'qoder' ? null : stamp(src.fiveHourResetsAt);
      a.weeklyResetsAt = a.id === 'qoder' ? null : stamp(src.weeklyResetsAt);
      a.activity = oneOf(src.activity, ['idle','working','waiting','unknown'], 'unknown');
      a.fiveHourRemainingMin = a.fiveHourResetsAt ? Math.max(0,(Date.parse(a.fiveHourResetsAt)-Date.now())/60000) : null;
      a.weeklyRemainingHours = a.weeklyResetsAt ? Math.max(0,(Date.parse(a.weeklyResetsAt)-Date.now())/3600000) : null;
      const next = {
        fiveHourRemainingPct: a.fiveHourRemainingPct,
        weeklyRemainingPct: a.weeklyRemainingPct,
        fiveHourResetsAt: a.fiveHourResetsAt,
        weeklyResetsAt: a.weeklyResetsAt,
        activity: a.activity,
        creditRemainingPercent: a.creditQuota?.remainingPercent ?? null
      };
      const ev = window.STELLAR_EVENTS?.detectStarEvents(prev, next) || {igniteKey:null, rebirthKey:null};
      fireMotionEvent(a, 'ignite', ev.igniteKey);
      fireMotionEvent(a, 'rebirth', ev.rebirthKey);
      a._telemetrySeen = true;
    }
    renderSummaryRows(); updateAgentDetail(); publishFollowData();
    return true;
  }

  // Native properties own the persistent wallpaper settings. Browser preview preferences are separate.
  const entryParams = new URLSearchParams(location.hash.slice(1));
  let managedWallpaper = location.protocol === 'file:' || entryParams.get('we') === '1';
  document.body.dataset.wallpaperEngine = String(managedWallpaper);
  document.body.dataset.autoConnect = String(location.protocol !== 'file:');
  const nativeKeys = ['connectlocalhost','showhoststatus','starscale','offsety','particledensity','animspeed',
    'mousemode','quality','showicons','showsummary','showdetails',...slotKeys,'visiblecount'];
  const nativeProps = {};

  function rememberNative(props) {
    for (const key of nativeKeys) {
      const value = props[key]?.value;
      if (typeof value === 'boolean' || typeof value === 'number' && Number.isFinite(value) ||
          typeof value === 'string' && value.length <= 32) nativeProps[key] = {value};
    }
  }

  function enterManagedWallpaper() {
    if (managedWallpaper) return;
    managedWallpaper = true;
    document.body.dataset.wallpaperEngine = 'true';
    setDrawer(false);
    applyVisual(visualDefaults);
  }

  function beginNativeUpdate(props) {
    enterManagedWallpaper();
    rememberNative(props);
  }

  window.STELLAR_BRIDGE = {
    setConnectionBadge(mode, message) {
      const badge = document.getElementById('connectionBadge');
      document.body.dataset.live = String(!mode && document.body.dataset.manual !== 'true');
      const panelStatus = document.getElementById('dataPanelStatus');
      const syncStatus = (text) => { if (panelStatus) panelStatus.textContent = text; };
      if (!badge) return;
      if (document.body.dataset.manual === 'true' && mode !== 'manual') {
        // Manual preview owns the badge until the user leaves manual mode.
        badge.hidden = false;
        badge.textContent = '手动设置 · 预览数据（非本机实时）';
        syncStatus(badge.textContent);
        return;
      }
      if (mode === 'manual') {
        document.body.dataset.manual = 'true';
        delete document.body.dataset.demo;
        delete document.body.dataset.offline;
        badge.hidden = false;
        badge.textContent = message || '手动设置 · 预览数据（非本机实时）';
        syncStatus(badge.textContent);
      } else if (mode === 'demo') {
        document.body.dataset.demo = 'true';
        delete document.body.dataset.offline;
        delete document.body.dataset.manual;
        badge.hidden = false;
        badge.textContent = message || '离线演示 · 示例数据';
        syncStatus(badge.textContent);
      } else if (mode === 'offline') {
        document.body.dataset.offline = 'true';
        delete document.body.dataset.manual;
        badge.hidden = false;
        badge.textContent = message || '未连接本机 Host · 额度未知';
        syncStatus(badge.textContent);
      } else {
        delete document.body.dataset.demo;
        delete document.body.dataset.offline;
        delete document.body.dataset.manual;
        badge.hidden = true;
        badge.textContent = message || '已连接本机 Host';
        syncStatus(badge.textContent);
      }
    },
    shouldUseInstanceDemo() {
      return window.STELLAR_DEMO_DATA?.shouldUseInstanceDemo(location, document.body.dataset) === true;
    },
    startOfflineDemo(opts = {}) {
      const force = opts.force === true;
      if (!window.STELLAR_BRIDGE.shouldUseInstanceDemo()) return;
      if (document.body.dataset.manual === 'true' && opts.fromManual !== true) return;
      if (document.body.dataset.demo === 'true' && !force) return;
      const nowMs = Date.now();
      const snap = window.STELLAR_DEMO_DATA.buildInstanceDemoSnapshot(nowMs, phase =>
        window.STELLAR_EVENTS.demoResetTimes(nowMs, phase));
      // Show Qoder in the free slot for a complete instance preview.
      if (force) {
        config.lastGeneratedAt = -Infinity;
        config.lastTelemetryAt = 0;
        for (const a of AGENTS) { a._telemetrySeen = false; a._eventGuard = null; }
      }
      window.STELLAR_BRIDGE.setConnectionBadge('demo', '离线演示 · 示例数据（非本机实时）');
      applyBackendSnapshot({ generatedAt: snap.generatedAt, agents: snap.agents });
    },
    isManagedWallpaper: () => managedWallpaper,
    wallpaperFragment() {
      const params = new URLSearchParams({we:'1', props:JSON.stringify(nativeProps)});
      if (!document.getElementById('hostStatusPanel').hidden) params.set('status','1');
      return '#' + params.toString();
    },
    applySettingsPanel(visible) {
      setDrawer(visible === true);
    },

    setDataMode(mode) {
      if (mode === 'manual') {
        if (document.body.dataset.manual !== 'true') followSlots = [...config.agentSlots];
        window.STELLAR_BRIDGE.setConnectionBadge('manual');
      } else {
        delete document.body.dataset.manual;
      }
    },
    getFollowSnapshot() {
      return {
        agentSlots: [...config.agentSlots],
        agents: Object.fromEntries(AGENTS.map(a => [a.id, {
          activity:a.activity, todayTotalTokens:a.todayTotalTokens, weeklyRemainingPct:a.weeklyRemainingPct,
          fiveHourRemainingPct:a.fiveHourRemainingPct, weeklyRemainingHours:a.weeklyRemainingHours,
          fiveHourResetsAt:a.fiveHourResetsAt, weeklyResetsAt:a.weeklyResetsAt,
          fiveHourRemainingHours:a.fiveHourRemainingMin == null ? null : a.fiveHourRemainingMin / 60,
          qoderEdition:a.qoderEdition, todayCredits:a.todayCredits, creditQuota:a.creditQuota
        }]))
      };
    },
    getDemoSnapshot() {
      const nowMs = Date.now();
      return window.STELLAR_DEMO_DATA?.buildInstanceDemoSnapshot(nowMs, phase =>
        window.STELLAR_EVENTS.demoResetTimes(nowMs, phase)) || null;
    },
    applyManualSnapshot(snap, opts = {}) {
      if (!snap || !snap.agents) return false;
      if (Array.isArray(snap.agentSlots)) {
        config.agentSlots = window.STELLAR_TELEMETRY.normalizeAgentSlots(snap.agentSlots);
        refreshAgentSlots();
      }
      config.lastGeneratedAt = -Infinity;
      config.lastTelemetryAt = 0;
      for (const a of AGENTS) { a._telemetrySeen = false; a._eventGuard = null; }
      document.body.dataset.manual = 'true';
      delete document.body.dataset.demo;
      delete document.body.dataset.offline;
      window.STELLAR_BRIDGE.setConnectionBadge('manual');
      return applyBackendSnapshot({ generatedAt: snap.generatedAt, agents: snap.agents });
    },
    resumeFollowData() {
      delete document.body.dataset.manual;
      if (followSlots) config.agentSlots = followSlots;
      followSlots = null;
      config.lastGeneratedAt = -Infinity;
      for (const a of AGENTS) { a._telemetrySeen = false; a._eventGuard = null; }
      refreshAgentSlots();
      if (latestFollowFrame && window.STELLAR_BRIDGE.applyMonitoringFrame(latestFollowFrame)) return;
      window.STELLAR_BRIDGE.disconnect();
    },

    applySnapshot: applyBackendSnapshot,
    applyMonitoringFrame(frame) {
      const adapted = window.STELLAR_TELEMETRY?.adapt(frame, settings);
      if (!adapted || Date.parse(frame.generatedAt) < Date.parse(latestFollowFrame?.generatedAt)) return false;
      latestFollowFrame = frame;
      if (document.body.dataset.manual === 'true') return false;
      if (document.body.dataset.live !== 'true') {
        config.lastGeneratedAt = -Infinity;
        for (const a of AGENTS) { a._telemetrySeen = false; a._eventGuard = null; }
      }
      window.STELLAR_BRIDGE.setConnectionBadge(null);
      return applyBackendSnapshot(adapted);
    },
    applyConsumptionHistory(provider, days) {
      if (provider === 'qoder' && Array.isArray(days)) {
        const edition = AGENTS.find(a=>a.id==='qoder')?.qoderEdition ?? 'global';
        if (days.some(day => (day.edition ?? 'global') !== edition)) return;
      }
      if (provider === config.focusedId) renderConsumptionHistory(days, '暂无可用日统计');
    },
    disconnect() {
      latestFollowFrame = null;
      // Keep the manual preview, but never restore a disconnected Host frame on exit.
      if (document.body.dataset.manual === 'true') return;
      // Already on the labeled instance demo — avoid clearing/refilling on every poll tick.
      if (document.body.dataset.demo === 'true' && config.lastTelemetryAt) return;
      config.lastTelemetryAt = 0;
      config.lastGeneratedAt = -Infinity;
      for (const a of AGENTS) Object.assign(a, {weeklyRemainingPct:null, fiveHourRemainingPct:null, quotaAccountVerified:null, quotaPlan:null, quotaSource:null, quotaObservedAt:null, quotaFailure:null, historicalWeeklyRemainingPct:null, historicalFiveHourRemainingPct:null, historicalQuotaObservedAt:null, historicalWeeklyObservedAt:null, historicalFiveHourObservedAt:null, creditQuota:null, historicalCreditQuota:null, historicalCreditSource:null, creditQuotaStatus:null, creditQuotaObservedAt:null, weeklyTotalTokens:null, todayCredits:null, sevenDayCredits:null, yesterdayCredits:null, monthToDateCredits:null, yearToDateCredits:null, todayNonBillableCredits:null, sevenDayNonBillableCredits:null,
        todayTotalTokens:null, todayTokenScope:null, yesterdayTokens:null, monthToDateTokens:null, yearToDateTokens:null, accountRecentSevenTokens:null, accountLastReportedDate:null, recentRateNorm:null, activity:'unknown', fiveHourResetsAt:null,
        weeklyResetsAt:null, fiveHourRemainingMin:null, weeklyRemainingHours:null, _telemetrySeen:false, _eventGuard:null});
      renderSummaryRows(); updateAgentDetail();
      renderConsumptionHistory(null, '连接本机后台后查看趋势');
      // Instance/preview paths fall back to a clearly labeled fake fill, not an empty unknown sky.
      if (window.STELLAR_BRIDGE.shouldUseInstanceDemo()) {
        window.STELLAR_BRIDGE.startOfflineDemo({ force: true });
      } else {
        window.STELLAR_BRIDGE.setConnectionBadge('offline', '未连接本机 Host · 额度未知');
        publishFollowData();
      }
    }
  };

  window.wallpaperPropertyListener = {
    applyUserProperties(props) {
      beginNativeUpdate(props);
      const val = k => props[k]?.value;
      if (props.showhoststatus) document.getElementById('hostStatusPanel').hidden = !val('showhoststatus');
      if (props.connectlocalhost) document.body.dataset.autoConnect = String(val('connectlocalhost') === true);
      if (slotKeys.some(k=>props[k])) {
        const specified = slotKeys.filter(k=>props[k]);
        if (specified.length === 1) {
          const key = specified[0]; setAgentSlot(Number(key.slice(-1))-1,val(key));
        } else {
          config.agentSlots = window.STELLAR_TELEMETRY.normalizeAgentSlots(
            slotKeys.map((key,i)=>val(key) ?? config.agentSlots[i]));
          refreshAgentSlots();
        }
      } else if (props.visiblecount) {
        // Compatibility with legacy Wallpaper Engine projects only.
        config.agentSlots = window.STELLAR_TELEMETRY.normalizeAgentSlots(
          window.STELLAR_TELEMETRY.providerIds, finite(Number(val('visiblecount')),3,0,3)|0);
        refreshAgentSlots();
      }
      if (props.starscale) config.starScale = finite(Number(val('starscale')),1,.65,1.3);
      if (props.offsety) config.offsetY = finite(Number(val('offsety')),0,-.2,.2);
      if (props.particledensity) config.particleDensity = finite(Number(val('particledensity')),.8,.25,1);
      if (props.animspeed) config.animSpeed = finite(Number(val('animspeed')),1,.3,2);
      if (props.mousemode) config.mouseMode = oneOf(val('mousemode'),['attract','repel','off'],'attract');
      if (props.quality) setQuality(val('quality'));
      if (props.showicons) config.showIcons = val('showicons') === true;
      if (props.showsummary) setSummary(val('showsummary') === true);
      if (props.showdetails) setDetails(val('showdetails') === true);
      syncConfigUI();
    },
    applyGeneralProperties(props) {
      beginNativeUpdate({});
      if (props.fps) { config.fpsLimit = finite(Number(props.fps.value),45,1,60); nativeProps.fps={value:config.fpsLimit}; }
      syncConfigUI();
    },
    setPaused(isPaused) { config.paused = Boolean(isPaused); }
  };

  const GLSL_COMMON = `
  float gyroid(vec3 p) { return dot(sin(p), cos(p.yzx)); }
  float fbm3(vec3 p) {
    float v = 0.0, a = 0.54;
    for (int i = 0; i < 3; i++) {
      v += a * gyroid(p);
      p = p * 1.96 + vec3(1.73, 2.31, -1.42);
      a *= 0.48;
    }
    return v * 0.56;
  }
  vec3 smoothCurl(vec3 p, float t) {
    vec3 q = p * 1.1;
    return vec3(
      sin(q.y * 1.35 + t * 0.52) * cos(q.z * 1.15 - t * 0.34),
      sin(q.z * 1.25 - t * 0.40) * cos(q.x * 1.35 + t * 0.46),
      sin(q.x * 1.15 + t * 0.36) * cos(q.y * 1.25 - t * 0.48)
    );
  }
  mat2 rot2(float a) { float c = cos(a), s = sin(a); return mat2(c, -s, s, c); }
  `;

  const FULLSCREEN_VS = `#version 300 es
  out vec2 vUv;
  void main() {
    vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    vUv = p;
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
  }`;

  const BG_FS = `#version 300 es
  precision highp float;
  precision highp int;
  in vec2 vUv;
  out vec4 fragColor;
  uniform vec2 uRes;
  uniform float uTime;
  uniform vec3 uNebLeft;
  uniform vec3 uNebRight;
  uniform vec3 uNebBottom;
  uniform float uClusterEnergy;
  uniform float uPreDither;
  uniform float uDeepSpace;
  ${GLSL_COMMON}
  float hash21(vec2 p) {
    p = fract(p * vec2(234.34, 435.345)); p += dot(p, p + 34.23); return fract(p.x * p.y);
  }
  void main() {
    vec2 uv = (gl_FragCoord.xy - 0.5 * uRes) / min(uRes.x, uRes.y);
    float r = length(uv);
    float energy = clamp(uClusterEnergy, 0.0, 1.35);
    float deep = clamp(uDeepSpace, 0.0, 1.0);

    // Deep space plate — quasar mode goes near-black; cluster keeps a soft navy.
    vec3 baseLite = mix(vec3(0.0035, 0.0045, 0.012), vec3(0.0008, 0.0010, 0.0028), clamp(r * 0.75, 0.0, 1.0));
    vec3 baseDeep = mix(vec3(0.0004, 0.0005, 0.0010), vec3(0.0, 0.0, 0.0), clamp(r * 0.55, 0.0, 1.0));
    vec3 col = mix(baseLite, baseDeep, deep);

    // Ambient tint — nearly off in quasar mode.
    vec3 tint = mix(uNebLeft, uNebRight, smoothstep(-0.7, 0.7, uv.x));
    float tintAmt = mix(0.045, 0.008, deep);
    col += tint * exp(-r * r * 1.8) * tintAmt * (0.45 + 0.35 * energy);
    col += uNebBottom * exp(-r * r * 4.5) * mix(0.03, 0.004, deep) * energy;

    // Far-field galaxies: a few soft ellipses (keep a couple in quasar mode).
    int gCount = deep > 0.5 ? 4 : 5;
    for (int g = 0; g < 5; g++) {
      if (g >= gCount) break;
      float fi = float(g);
      vec2 gid = vec2(hash21(vec2(fi + 11.1, 3.7)), hash21(vec2(fi * 5.3, 9.1))) * 2.0 - 1.0;
      gid *= mix(1.15, 1.35, deep);
      float ang = hash21(vec2(fi, 17.0)) * 6.28318;
      mat2 Rg = mat2(cos(ang), -sin(ang), sin(ang), cos(ang));
      vec2 q = Rg * (uv - gid);
      q.y *= mix(2.2, 4.0, hash21(vec2(fi, 2.2)));
      float gr = length(q);
      float gBody = exp(-gr * gr * mix(55.0, 120.0, hash21(vec2(fi, 4.4))));
      vec3 gCol = mix(mix(uNebLeft, uNebRight, hash21(vec2(fi, 8.8))), vec3(0.55, 0.62, 0.85), 0.35);
      col += gCol * gBody * mix(0.085, 0.055, deep);
    }

    // Fine stars across the whole plate — denser/sharper for quasar.
    for (int layer = 0; layer < 4; layer++) {
      float scale = (layer == 0) ? 55.0 : (layer == 1) ? 95.0 : (layer == 2) ? 160.0 : 260.0;
      float bright = (layer == 0) ? 0.72 : (layer == 1) ? 0.42 : (layer == 2) ? 0.24 : 0.14;
      bright *= mix(1.0, 1.35, deep);
      float size = (layer == 0) ? 0.10 : (layer == 1) ? 0.075 : (layer == 2) ? 0.055 : 0.04;
      size *= mix(1.0, 0.82, deep);
      vec2 gv = fract(uv * scale) - 0.5;
      vec2 id = floor(uv * scale);
      float h = hash21(id + 19.0 + float(layer) * 131.0);
      float thresh = mix(0.985, 0.978, deep) - float(layer) * 0.004;
      if (h > thresh) {
        vec2 offs = vec2(hash21(id * 1.7), hash21(id * 3.1)) - 0.5;
        float d = length(gv - offs * 0.55);
        float tw = 0.62 + 0.38 * sin(uTime * (0.55 + fract(h * 19.0) * 1.8) + h * 40.0);
        vec3 starCol = mix(vec3(0.90, 0.93, 1.0), tint, mix(0.18, 0.05, deep));
        float core = smoothstep(size, 0.0, d);
        float bloom = smoothstep(size * 2.6, 0.0, d) * mix(0.35, 0.22, deep);
        col += starCol * (core * bright + bloom * bright * 0.65) * tw;
      }
    }

    if (uPreDither > 0.5) {
      float d1 = hash21(gl_FragCoord.xy);
      float d2 = hash21(gl_FragCoord.xy + vec2(17.3, 31.7));
      col = max(col + (d1 + d2 - 1.0) * (0.85 / 255.0), 0.0);
    }
    fragColor = vec4(col, 1.0);
  }`;

  const STAR_FS = `#version 300 es
  precision highp float;
  precision highp int;
  in vec2 vUv;
  out vec4 fragColor;

  uniform vec2 uRes;
  uniform float uTime;
  uniform vec2 uStarOffset;
  uniform float uStarScale;
  uniform float uDimFactor;
  uniform float uWeekly;
  uniform float uFiveH;
  uniform float uTokens;
  uniform float uRate;
  uniform float uFlowSpeed;
  uniform float uUnknown;
  uniform float uFiveHProg;
  uniform float uWeeklyProg;
  uniform float uFiveHKnown;
  uniform float uWeeklyKnown;
  uniform int uHoverPart;
  uniform float uHoverAmt;
  uniform float uPrismatic;
  uniform float uIgnite;
  uniform float uRebirth;
  uniform vec2 uRot;
  uniform vec2 uMouse;
  uniform float uMouseActive;
  uniform float uMouseSign;
  uniform vec3 uColCore;
  uniform vec3 uColMid;
  uniform vec3 uColOut;
  uniform int uSteps;

  ${GLSL_COMMON}

  vec3 orbitPoint(float orbR, float prog, float tiltX, float tiltZ) {
    float a = prog * 6.2831853;
    vec3 p = vec3(sin(a) * orbR, cos(a) * orbR, 0.0);
    p.yz = rot2(tiltX) * p.yz; p.xz = rot2(tiltZ) * p.xz;
    return p;
  }
  float rayPointGlow(vec3 pt, vec3 ro, vec3 rd, float sharp, float softSharp, out float soft) {
    vec3 toP = pt - ro;
    float proj = dot(toP, rd);
    if (proj <= 0.0) { soft = 0.0; return 0.0; }
    float perp = length(toP - rd * proj);
    soft = exp(-perp * softSharp);
    return exp(-perp * sharp);
  }

  // Project a tiny, actual three-axis cross into the camera plane.
  // The six tips foreshorten with rotation; no radial glow or filled disk.
  vec3 resetView(vec3 p) {
    p.xz = rot2(-uRot.y) * p.xz;
    p.yz = rot2(-uRot.x) * p.yz;
    return p;
  }
  vec2 resetProject(vec3 p) {
    vec3 view = resetView(p);
    return view.xy * (1.78 / max(5.5 - view.z, 0.1));
  }
  float resetSpike(vec2 q, vec2 tip, float pixel, float depthLight) {
    float along = clamp(dot(q, tip) / max(dot(tip, tip), 0.00000001), 0.0, 1.0);
    float d = length(q - tip * along);
    float width = mix(0.60, 0.12, along) * pixel;
    float line = 1.0 - smoothstep(max(0.0, width - 0.45 * pixel),
                                 width + 0.45 * pixel, d);
    return line * (1.0 - smoothstep(0.55, 1.0, along)) * depthLight;
  }
  vec3 resetStar(vec3 center, float arm, vec2 uv, vec3 color) {
    vec2 origin = resetProject(center);
    vec2 q = uv - origin;
    float pixel = 1.0 / max(min(uRes.x, uRes.y) * uStarScale, 1.0);
    // Cap the marker in render pixels, even in focus mode or at 4K.
    float projectedArm = arm * 1.78 / max(5.5 - resetView(center).z, 0.1);
    float scale = clamp(projectedArm, 1.5 * pixel, 2.8 * pixel)
                / max(projectedArm, 0.000001);
    if (dot(q,q) > 25.0 * pixel * pixel) return vec3(0.0);

    // Three orthogonal axes, tilted to reveal the depth pair.
    vec3 x = vec3(0.8660254, 0.0, 0.5);
    vec3 y = vec3(0.0, 1.0, 0.0);
    vec3 z = vec3(-0.5, 0.0, 0.8660254);
    vec3 axes[6] = vec3[6](x, -x, y, -y, z, -z);
    float spikes = 0.0;
    for (int i = 0; i < 6; i++) {
      vec3 axis = axes[i];
      vec2 tip = (resetProject(center + axis * arm) - origin) * scale;
      float depthLight = 0.72 + 0.28 * resetView(axis).z;
      spikes = max(spikes, resetSpike(q, tip, pixel, depthLight));
    }
    float core = 1.0 - smoothstep(0.20 * pixel, 0.85 * pixel, length(q));
    return color * max(spikes * 0.85, core * 0.92);
  }

  void evalStellarVolume(vec3 p, float radius, float t, out float dens, out vec3 emit) {
    float r = length(p);
    float rn = r / max(radius, 0.08);
    float lum = 0.12 + 0.92 * pow(clamp(uFiveH, 0.0, 1.0), 1.45);
    float alive = smoothstep(0.03, 0.22, uWeekly);
    float rebirthPulse = (uRebirth > 0.0) ? sin(uRebirth * 3.14159265) * 0.75 : 0.0;
    float ignitePulse  = (uIgnite > 0.0)  ? exp(-uIgnite * 3.2) * 0.75 : 0.0;

    vec3 q = p * (3.6 / max(radius, 0.22));
    float w1 = gyroid(q * 0.78 + vec3(0.0, t * 0.26, -t * 0.18));
    float f = fbm3(q + vec3(w1 * 0.85, -w1 * 0.65 + t * 0.22, w1 * 0.55));
    float filaments = pow(clamp(1.0 - abs(f) * 1.45, 0.0, 1.0), 2.8);

    float rOrganic = rn + f * 0.11 * alive;
    float heart  = exp(-rOrganic * rOrganic * 5.8);
    float veins  = exp(-pow((rOrganic - 0.62) * 3.0, 2.0)) * (0.14 + 0.86 * filaments);
    float corona = exp(-max(rOrganic - 0.72, 0.0) * 3.1) * (0.10 + 0.58 * filaments) * (0.35 + 0.65 * alive);

    vec3 tp = p; tp.yz = rot2(0.38) * tp.yz; tp.xy = rot2(-0.14) * tp.xy;
    float diskR = length(tp.xz) / max(radius, 0.16);
    float diskY = abs(tp.y) / max(radius, 0.16);
    float swirl = atan(tp.z, tp.x) + 2.2 / (diskR + 0.45) - t * 0.34;
    float mist = fbm3(vec3(cos(swirl) * diskR, tp.y * 2.4, sin(swirl) * diskR) * 1.75) * 0.5 + 0.5;
    float veil = exp(-diskY * 9.0) * smoothstep(0.65, 1.25, diskR) * exp(-max(diskR - 1.15, 0.0) * 1.45)
               * (0.15 + 0.65 * mist) * (0.72 * uTokens);
    float polar = pow(abs(tp.y) / max(r, 0.001), 6.5) * exp(-max(rn - 0.45, 0.0) * 1.8)
                * (0.58 * uRate) * (0.4 + 0.6 * filaments) * alive;

    dens = heart * 0.44 + veins * 0.58 + corona * 0.34 + veil * 0.28 + polar * 0.22;

    vec3 cCore = mix(uColCore, vec3(0.62, 0.68, 0.78), uUnknown * 0.55);
    vec3 cMid  = mix(uColMid,  vec3(0.28, 0.34, 0.44), uUnknown * 0.58);
    vec3 cOut  = mix(uColOut,  vec3(0.10, 0.13, 0.20), uUnknown * 0.62);

    vec3 cHeart  = mix(cMid, cCore, clamp(heart * 0.92 + filaments * 0.45, 0.0, 1.0));
    vec3 cVeins  = mix(cOut, cMid, clamp(filaments * 0.95 + 0.15, 0.0, 1.0));
    vec3 cCorona = mix(cOut, cMid, clamp(filaments * 0.72, 0.0, 1.0));
    if (uPrismatic > 0.01) {
      // Subtle Google 4-color prismatic iridescence around Antigravity's energy core
      vec3 pn = normalize(p + vec3(0.0001));
      float wRed = smoothstep(0.0, 0.85,  pn.y);
      float wGrn = smoothstep(0.0, 0.85, -pn.y);
      float wBlu = smoothstep(0.0, 0.85,  pn.x);
      float wYel = smoothstep(0.0, 0.85, -pn.x);
      vec3 gCol = (vec3(0.92, 0.26, 0.21) * wRed + vec3(0.20, 0.66, 0.33) * wGrn
                 + vec3(0.26, 0.52, 0.96) * wBlu + vec3(0.98, 0.74, 0.02) * wYel)
                 / max(0.35, wRed + wGrn + wBlu + wYel);
      cVeins  = mix(cVeins,  gCol, 0.48 * uPrismatic * (1.0 - uUnknown * 0.6));
      cCorona = mix(cCorona, gCol, 0.36 * uPrismatic * (1.0 - uUnknown * 0.6));
    }

    float lumScale = (mix(0.24, 1.0, alive) * lum + rebirthPulse + ignitePulse) * uDimFactor;
    float coreBoost = (uHoverPart == 1) ? (1.0 + 0.55 * uHoverAmt) : (uHoverPart >= 3 ? (1.0 - 0.18 * uHoverAmt) : 1.0);
    emit = (cHeart * heart * 0.72 * coreBoost + cVeins * veins * 0.78 * coreBoost + cCorona * corona * 0.52
          + cCorona * veil * 0.48 + mix(cMid, cCore, 0.4) * polar * 0.55) * lumScale;
  }

  void main() {
    float aspect = uRes.x / uRes.y;
    vec2 ndc = (gl_FragCoord.xy / uRes) * 2.0 - 1.0;
    vec2 localNdc = (ndc - uStarOffset) / max(uStarScale, 0.18);
    vec2 uv = (aspect > 1.0) ? vec2(localNdc.x * aspect * 0.5, localNdc.y * 0.5)
                             : vec2(localNdc.x * 0.5, (localNdc.y / aspect) * 0.5);

    float distCenter = length(uv);
    if (distCenter > 0.52) discard;

    vec3 ro = vec3(0.0, 0.0, 5.5);
    vec3 rd = normalize(vec3(uv, -1.78));
    ro.yz = rot2(uRot.x) * ro.yz; rd.yz = rot2(uRot.x) * rd.yz;
    ro.xz = rot2(uRot.y) * ro.xz; rd.xz = rot2(uRot.y) * rd.xz;

    float radius = mix(0.075, 0.30, pow(clamp(uWeekly, 0.0, 1.0), 0.68)) * ((uHoverPart == 1) ? (1.0 + 0.08 * uHoverAmt * (0.85 + 0.15 * sin(uTime * 5.0))) : 1.0);
    if (uRebirth > 0.0) {
      radius *= (1.0 - 0.28 * exp(-pow((uRebirth - 0.22) * 5.0, 2.0)) + 0.16 * exp(-pow((uRebirth - 0.55) * 3.5, 2.0)));
    }

    vec3 col = vec3(0.0);
    float boundR = radius * 2.85;
    float b = dot(ro, rd), c = dot(ro, ro) - boundR * boundR, h = b * b - c;

    if (h > 0.0) {
      float sq = sqrt(h);
      float tNear = max(-b - sq, 0.0), tFar = -b + sq;
      float dt = (tFar - tNear) / float(uSteps);
      float tRay = tNear + dt * fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453);
      float transmittance = 1.0, animT = uTime * uFlowSpeed;
      vec2 mLocal = (uMouse - uStarOffset) / max(uStarScale, 0.18);

      for (int i = 0; i < 44; i++) {
        if (i >= uSteps || transmittance < 0.04) break;
        vec3 p = ro + rd * tRay;
        if (uMouseActive > 0.01 && abs(uMouseSign) > 0.1) {
          vec3 mPos = vec3(mLocal * 2.2, 0.0);
          mPos.yz = rot2(uRot.x) * mPos.yz; mPos.xz = rot2(uRot.y) * mPos.xz;
          vec3 toM = p - mPos;
          p -= normalize(toM + 0.001) * exp(-length(toM) * 2.0) * 0.12 * uMouseActive * uMouseSign;
        }
        float dens; vec3 emit;
        evalStellarVolume(p, radius, animT, dens, emit);
        float alpha = 1.0 - exp(-dens * dt * 1.1);
        col += transmittance * emit * dt * 1.32;
        transmittance *= (1.0 - alpha * 0.48);
        tRay += dt;
      }
    }

    if (uIgnite > 0.0) {
      float sw = exp(-pow((distCenter - (0.05 + uIgnite * 0.56)) * 28.0, 2.0)) * exp(-uIgnite * 2.6);
      col += mix(uColMid, uColCore, 0.6) * sw * 0.72;
    }
    if (uRebirth > 0.30) {
      float rt = (uRebirth - 0.30) / 0.70;
      float sw = exp(-pow((distCenter - (0.05 + rt * 0.68)) * 20.0, 2.0)) * exp(-rt * 2.2);
      col += uColCore * sw * 0.85;
    }

    float edgeMask = smoothstep(0.50, 0.10, distCenter); edgeMask *= edgeMask;
    float angGlow = gyroid(vec3(uv * 3.5, uTime * 0.08)) * 0.12 + 0.88;
    col += mix(uColOut, uColMid, 0.28) * exp(-distCenter * 7.5) * (0.020 + 0.040 * uFiveH) * (0.3 + 0.7 * uWeekly) * angGlow * edgeMask * uDimFactor;

    for (int s = 0; s < 2; s++) {
      float orbR = (s == 0) ? (radius * 1.85 + 0.06) : (radius * 2.45 + 0.10);
      float tiltX = (s == 0) ? 0.28 : -0.22, tiltZ = (s == 0) ? 0.16 : -0.18;
      float known = (s == 0) ? uFiveHKnown : uWeeklyKnown;
      float prog  = (s == 0) ? uFiveHProg  : uWeeklyProg;
      // No simulated reset orbit when its source has not supplied a reset time.
      if (known < 0.001) continue;
      float activeProg = prog;
      vec3 resetCol = mix(uColMid, uColCore, 0.42);
      float nearReset = known * smoothstep(0.86, 0.995, prog);
      float orbitHi = ((s == 0 && uHoverPart == 5) || (s == 1 && uHoverPart == 6)) ? uHoverAmt : 0.0;
      float orbitBoost = 1.0 + 1.45 * orbitHi;
      if (orbitHi > 0.01) {
        for (int j = 0; j < 24; j++) {
          float guideSoft;
          float guideCore = rayPointGlow(orbitPoint(orbR, float(j) / 24.0, tiltX, tiltZ), ro, rd, 95.0, 30.0, guideSoft);
          col += mix(uColMid, uColCore, 0.45) * (guideCore * 0.025 + guideSoft * 0.008) * orbitHi * known * uDimFactor;
        }
      }
      float evtFlash = (s == 0 && uIgnite > 0.0) ? exp(-uIgnite * 4.0) : (s == 1 && uRebirth > 0.0) ? exp(-uRebirth * 3.0) : 0.0;

      vec3 resetCenter = orbitPoint(orbR, 0.0, tiltX, tiltZ);
      float nodeVis = known * (0.26 * (0.75 + 0.25 * sin(uTime * 1.6 + float(s) * 2.1)) + 0.75 * nearReset + 1.2 * evtFlash);
      // Running point and trail remain subordinate to the fixed reset star.

      float sSoft;
      float sCore = rayPointGlow(orbitPoint(orbR, activeProg, tiltX, tiltZ), ro, rd, 130.0, 26.0, sSoft);
      vec3 satCol = mix(uColMid, vec3(1.0), s == 0 ? 0.36 : 0.28);
      float runningBoost = 1.0 + 0.35 * orbitHi;
      col += satCol * (sCore * 0.16 + sSoft * 0.018) * (0.55 + 0.20 * uFiveH + 0.35 * nearReset + 0.30 * evtFlash) * known * uDimFactor * runningBoost;

      for (int w = 1; w <= 6; w++) {
        float wSoft;
        float wCore = rayPointGlow(orbitPoint(orbR, activeProg - float(w) * 0.017, tiltX, tiltZ), ro, rd, 175.0, 52.0, wSoft);
        float fade = pow(1.0 - float(w) / 7.0, 2.0) * mix(0.2, 0.52, known);
        col += mix(uColOut, satCol, 0.65) * (wCore * 0.05 + wSoft * 0.008) * fade * known * uDimFactor * runningBoost;
      }

      if (nearReset > 0.02 || evtFlash > 0.05) {
        float bridgeStr = max(nearReset, evtFlash);
        for (int k = 1; k <= 5; k++) {
          float frac = float(k) / 6.0;
          float bSoft;
          float bCore = rayPointGlow(orbitPoint(orbR, mix(activeProg, 1.0, frac), tiltX, tiltZ), ro, rd, 110.0, 34.0, bSoft);
          col += uColCore * (bCore * 0.12 + bSoft * 0.035) * bridgeStr * known * sin(frac * 3.14159) * uDimFactor;
        }
      }
      // Draw the six-point 3D reset star last. Do not move its orbit anchor.
      float arm = 0.020; // tiny six-point pin; hover changes luminance only
      col += resetStar(resetCenter, arm, uv, resetCol) * known
           * (0.28 + 0.22 * nearReset + 0.10 * nodeVis)
           * uDimFactor * (1.0 + 0.38 * orbitHi);
    }
    fragColor = vec4(col, 1.0);
  }`;

  const RIBBON_VS = `#version 300 es
  precision highp float;
  precision highp int;
  layout(location = 0) in vec4 aParam;
  uniform vec2 uRes; uniform float uTime; uniform vec2 uStarOffset; uniform float uStarScale; uniform float uDimFactor;
  uniform float uWeekly; uniform float uFiveH; uniform float uFlowSpeed; uniform float uUnknown; uniform int uHoverPart; uniform float uHoverAmt; uniform float uIgnite; uniform float uRebirth;
  uniform vec2 uRot; uniform vec2 uMouse; uniform float uMouseActive; uniform float uMouseSign;
  out float vSide; out float vAlpha; out float vEnergy;
  ${GLSL_COMMON}
  vec3 evalStrandPos(float t, float sid, float seed, float radius, float animT) {
    float env = sin(t * 3.14159265);
    float phi = sid * 6.2831853 + animT * (0.055 + 0.045 * fract(seed * 5.7));
    if (seed < 0.72) {
      float theta = mix(0.10, 3.04, t);
      float reach = radius * (1.18 + 0.92 * (seed / 0.72) + 0.22 * uFiveH);
      float r = reach * pow(sin(theta), 1.38);
      float twist = phi + 0.62 * sin(t * 3.14159265 + seed * 6.2831) + 0.22 * sin(animT * 0.35 + seed * 12.0);
      vec3 p = vec3(r * cos(twist), reach * 0.88 * cos(theta), r * sin(twist));
      return p + smoothCurl(p * 0.85, animT * 0.42 + seed * 8.0) * (0.16 + 0.14 * uFiveH) * env;
    } else {
      float u = (seed - 0.72) / 0.28;
      float r = radius * (0.95 + 1.35 * u) * (1.0 + 0.16 * sin(t * 6.2831 + u * 6.0));
      float ang = phi + t * 3.6 - animT * 0.18;
      vec3 p = vec3(cos(ang) * r, (u - 0.5) * 0.55 * radius * sin(t * 6.2831853), sin(ang) * r);
      p += smoothCurl(p * 0.95, animT * 0.38 + u * 9.0) * (0.14 + 0.10 * uFiveH) * env;
      p.yz = rot2(-0.38) * p.yz; p.xy = rot2(0.14) * p.xy;
      return p;
    }
  }
  vec2 project3D(vec3 p, out float camZ) {
    p.xz = rot2(-uRot.y) * p.xz; p.yz = rot2(-uRot.x) * p.yz;
    camZ = 5.5 - p.z;
    float aspect = uRes.x / uRes.y;
    vec2 ndc = (p.xy * 1.78) / max(camZ, 0.6);
    if (aspect > 1.0) ndc.x /= aspect; else ndc.y *= aspect;
    ndc = ndc * uStarScale + uStarOffset;
    if (uMouseActive > 0.01 && abs(uMouseSign) > 0.1) {
      vec2 toM = ndc - uMouse;
      float force = exp(-length(toM) * 4.2) * 0.08 * uMouseActive;
      ndc += (-toM * 0.42 * uMouseSign + vec2(-toM.y, toM.x) * 0.75) * force;
    }
    return ndc;
  }
  void main() {
    float t = aParam.x, side = aParam.y, sid = aParam.z, seed = aParam.w;
    float radius = mix(0.075, 0.30, pow(clamp(uWeekly, 0.0, 1.0), 0.68));
    float animT = uTime * uFlowSpeed;
    float camZ0, camZ1;
    vec2 ndc0 = project3D(evalStrandPos(t, sid, seed, radius, animT), camZ0);
    vec2 ndc1 = project3D(evalStrandPos(min(1.0, t + 0.012), sid, seed, radius, animT), camZ1);
    vec2 dir = ndc1 - ndc0; float len = length(dir);
    vec2 perp = (len > 0.00001) ? vec2(-dir.y, dir.x) / len : vec2(0.0, 1.0);
    float aspect = uRes.x / uRes.y;
    vec2 aspectFix = (aspect > 1.0) ? vec2(1.0 / aspect, 1.0) : vec2(1.0, aspect);
    float rank = fract(floor(sid * 60.0 + 0.5) * 0.61803398875);
    float fiveQuota = clamp(uFiveH, 0.0, 1.0);
    float activeSpan = fiveQuota * 1.12;
    float strandActive = (fiveQuota <= 0.005) ? 0.0 : smoothstep(activeSpan, activeSpan - 0.12, rank);
    float magHi = (uHoverPart == 2) ? uHoverAmt : 0.0;
    float activeHover = magHi * strandActive;
    float ghostHover = magHi * (1.0 - strandActive);
    float pulse = pow(0.5 + 0.5 * sin((t * 6.28318 * 1.5) - animT * (1.35 + seed * 1.1 + 1.8 * activeHover) + seed * 24.0), 3.0);
    float burst = (uIgnite > 0.0 ? exp(-uIgnite * 2.5) * 0.7 : 0.0) + (uRebirth > 0.3 ? sin(uRebirth * 3.14159) * 0.8 : 0.0);
    float taper = sin(t * 3.14159265);
    float strandScale = mix(0.52, 1.0, strandActive);
    float width = (0.0018 + 0.0036 * clamp(pulse * mix(0.25, 1.0, strandActive) + burst, 0.0, 1.2) + 0.0030 * activeHover) * strandScale * (0.35 + 0.65 * taper) * clamp(4.8 / max(camZ0, 1.5), 0.45, 1.35) * uStarScale;
    gl_Position = vec4(ndc0 + perp * aspectFix * side * width, 0.0, 1.0);
    vSide = side;
    float activeEnergy = clamp(pulse + burst * 0.6 + 0.72 * activeHover, 0.0, 1.0);
    vEnergy = mix(0.08 * pulse, activeEnergy, strandActive);
    float restAlpha = mix(0.055, 0.32 + 0.68 * fiveQuota, strandActive);
    float hoverAlpha = 0.88 * activeHover + 0.06 * ghostHover;
    vAlpha = taper * clamp(1.32 - (camZ0 - 4.0) * 0.26, 0.16, 1.15) * (restAlpha + burst * 0.45 * mix(0.35, 1.0, strandActive) + hoverAlpha) * (0.16 + 0.84 * smoothstep(0.02, 0.25, uWeekly)) * (1.0 - 0.55 * uUnknown) * uDimFactor;
  }`;

  const RIBBON_FS = `#version 300 es
  precision highp float; precision highp int;
  in float vSide; in float vAlpha; in float vEnergy; out vec4 fragColor;
  uniform float uUnknown; uniform vec3 uColCore; uniform vec3 uColMid; uniform vec3 uColOut;
  void main() {
    float profile = exp(-vSide * vSide * 5.2);
    vec3 cCore = mix(uColCore, vec3(0.62, 0.68, 0.78), uUnknown * 0.55);
    vec3 cMid  = mix(uColMid,  vec3(0.28, 0.34, 0.44), uUnknown * 0.58);
    vec3 cOut  = mix(uColOut,  vec3(0.10, 0.13, 0.20), uUnknown * 0.62);
    vec3 col = mix(mix(cOut, cMid, 0.50 + 0.50 * vEnergy), cCore, pow(vEnergy, 2.0) * 0.78);
    float a = profile * vAlpha * (0.16 + 0.68 * vEnergy) * 0.42;
    fragColor = vec4(col * a, a);
  }`;

  const PARTICLE_VS = `#version 300 es
  precision highp float; precision highp int;
  layout(location = 0) in vec4 aSeed;
  uniform vec2 uRes; uniform float uTime; uniform vec2 uStarOffset; uniform float uStarScale; uniform float uDimFactor;
  uniform float uWeekly; uniform float uFiveH; uniform float uTokens; uniform float uWeekTokens; uniform float uRate; uniform float uFlowSpeed; uniform float uDailyDissipate;
  uniform int uHoverPart; uniform float uHoverAmt;
  uniform vec2 uRot; uniform vec2 uMouse; uniform float uMouseActive; uniform float uMouseSign; uniform float uDpr;
  out float vAlpha; out float vTemp; out float vBokeh;
  ${GLSL_COMMON}
  void main() {
    float a0 = aSeed.x, a1 = aSeed.y, rSeed = aSeed.z, kind = aSeed.w;
    float radius = mix(0.075, 0.30, pow(clamp(uWeekly, 0.0, 1.0), 0.68));
    float animT = uTime * uFlowSpeed;
    float alive = smoothstep(0.02, 0.25, uWeekly);
    bool isJet = (kind >= 0.78);
    vec3 p; float vis = 1.0;
    if (isJet) {
      float life = fract(rSeed + animT * (0.11 + 0.24 * uRate));
      float dist = radius * (0.62 + life * (2.05 + 1.15 * uRate));
      float spread = dist * 0.36 * (0.20 + 0.80 * fract(a1 * 3.17));
      float ang = a1 + animT * 0.32 + life * 1.4;
      p = vec3(cos(ang) * spread, (a0 > 1.5707963 ? 1.0 : -1.0) * dist, sin(ang) * spread);
      p.yz = rot2(-0.38) * p.yz; p.xy = rot2(0.14) * p.xy;
      vis = smoothstep(0.0, 0.14, life) * smoothstep(1.0, 0.32, life) * uRate * alive;
      vTemp = 0.88 - life * 0.48;
    } else if (kind < 0.40) {
      // Inner Ring: Daily Tokens
      float dissFade = 1.0 - smoothstep(0.15, 0.95, uDailyDissipate);
      float effTok = max(uTokens, (uDailyDissipate > 0.01 ? 0.65 * dissFade : 0.0));
      vis = smoothstep(fract(kind * 29.31) - 0.14, fract(kind * 29.31) + 0.08, 0.06 + 0.96 * effTok) * step(0.00001, effTok);
      if (uDailyDissipate > 0.01) vis *= dissFade;
      float phi = a1 + animT * (0.095 + 0.075 * (1.0 - rSeed));
      float shellBase = mix(0.55, 1.05, pow(clamp(uWeekly, 0.0, 1.0), 0.55));
      float ringR = shellBase * (1.15 + pow(rSeed, 1.15) * (0.85 + 0.30 * effTok) + uDailyDissipate * (1.1 + 0.8 * rSeed));
      p = vec3(cos(phi) * ringR, cos(a0) * 0.16 * shellBase, sin(phi) * ringR);
      p.yz = rot2(-0.36) * p.yz; p.xy = rot2(0.14) * p.xy;
      p += smoothCurl(p * 1.0, animT * 0.28) * 0.08;
      vTemp = 0.62 + (1.0 - rSeed) * 0.36;
    } else {
      // Outer Ring: Weekly Tokens
      vis = smoothstep(fract((kind - 0.40) * 31.17) - 0.14, fract((kind - 0.40) * 31.17) + 0.08, 0.06 + 0.96 * uWeekTokens) * step(0.00001, uWeekTokens);
      float phi = a1 - animT * (0.032 + 0.030 * (1.0 - rSeed));
      float shellBase = mix(0.55, 1.05, pow(clamp(uWeekly, 0.0, 1.0), 0.55));
      float ringR = shellBase * (2.15 + pow(rSeed, 1.25) * (1.35 + 0.42 * uWeekTokens));
      p = vec3(cos(phi) * ringR, cos(a0) * (kind > 0.62 ? 0.46 : 0.18) * shellBase, sin(phi) * ringR);
      p.yz = rot2(0.28) * p.yz; p.xy = rot2(-0.12) * p.xy;
      p += smoothCurl(p * 0.65, animT * 0.16) * 0.13;
      vTemp = 0.14 + (1.0 - rSeed) * 0.34;
    }
    p.xz = rot2(-uRot.y) * p.xz; p.yz = rot2(-uRot.x) * p.yz;
    float camZ = 5.5 - p.z;
    float aspect = uRes.x / uRes.y;
    vec2 ndc = (p.xy * 1.78) / max(camZ, 0.5);
    if (aspect > 1.0) ndc.x /= aspect; else ndc.y *= aspect;
    ndc = ndc * uStarScale + uStarOffset;
    if (uMouseActive > 0.01 && abs(uMouseSign) > 0.1) {
      vec2 toM = uMouse - ndc;
      float pull = exp(-length(toM) * 3.8) * 0.11 * uMouseActive;
      ndc += (toM * 0.65 * uMouseSign + vec2(-toM.y, toM.x) * 0.55) * pull;
    }
    gl_Position = vec4(ndc, 0.0, 1.0);
    float dof = clamp(abs(camZ - 5.3) * 0.45, 0.0, 1.0);
    vBokeh = dof;
    float inHi = (uHoverPart == 3) ? uHoverAmt : 0.0; float outHi = (uHoverPart == 4) ? uHoverAmt : 0.0;
    float sizeHi = isJet ? 1.0 : (kind < 0.40 ? (1.0 + 0.36 * inHi) : (1.0 + 0.36 * outHi));
    gl_PointSize = clamp(((isJet ? 2.4 : 2.0) * sizeHi + dof * 2.0) * (0.55 + 0.85 * fract(a0 * 7.3)) * clamp(4.6 / max(camZ, 1.5), 0.35, 1.75) * (0.65 + 0.35 * uStarScale) * uDpr, 1.0, 8.2);
    float ringBoost = isJet ? (0.24 + 0.76 * uFiveH) : (kind < 0.40 ? (0.86 + 0.85 * inHi - 0.42 * outHi) : (0.68 + 0.90 * outHi - 0.42 * inHi));
    vAlpha = vis * (0.66 + 0.34 * sin(uTime * (1.2 + rSeed * 2.5) + a1 * 12.0)) * (1.0 - dof * 0.35) * clamp(1.22 - (camZ - 4.0) * 0.22, 0.14, 1.0) * ringBoost * uDimFactor;
  }`;

  const PARTICLE_FS = `#version 300 es
  precision highp float; precision highp int;
  in float vAlpha; in float vTemp; in float vBokeh; out vec4 fragColor;
  uniform float uUnknown; uniform vec3 uColCore; uniform vec3 uColMid; uniform vec3 uColOut;
  void main() {
    vec2 c = gl_PointCoord - 0.5; float r2 = dot(c, c);
    if (r2 > 0.25) discard;
    vec3 cCore = mix(uColCore, vec3(0.62, 0.68, 0.78), uUnknown * 0.55);
    vec3 cMid  = mix(uColMid,  vec3(0.28, 0.34, 0.44), uUnknown * 0.58);
    vec3 cOut  = mix(uColOut,  vec3(0.10, 0.13, 0.20), uUnknown * 0.62);
    vec3 col = mix(mix(cOut, cMid, clamp(vTemp * 1.25, 0.0, 1.0)), cCore, smoothstep(0.52, 1.0, vTemp) * 0.78);
    float a = exp(-r2 * mix(22.0, 10.0, vBokeh)) * vAlpha * 0.58;
    fragColor = vec4(col * a, a);
  }`;

  // Single-agent wallpaper: one quasar (thin tilted spiral disk + AGN core + bipolar jets).
  const QUASAR_FS = `#version 300 es
  precision highp float;
  precision highp int;
  in vec2 vUv;
  out vec4 fragColor;
  uniform vec2 uRes;
  uniform float uTime;
  uniform float uWeekly;
  uniform float uFiveH;
  uniform float uTokens;
  uniform float uRate;
  uniform float uFlowSpeed;
  uniform float uUnknown;
  uniform float uDimFactor;
  uniform float uIgnite;
  uniform float uRebirth;
  uniform float uScale;
  uniform vec3 uColCore;
  uniform vec3 uColMid;
  uniform vec3 uColOut;
  ${GLSL_COMMON}
  float hash21(vec2 p) {
    p = fract(p * vec2(234.34, 435.345)); p += dot(p, p + 34.23); return fract(p.x * p.y);
  }
  float fbm4(vec3 p) {
    float v = 0.0, a = 0.52;
    for (int i = 0; i < 4; i++) {
      v += a * gyroid(p);
      p = p * 2.08 + vec3(1.73, 2.31, -1.42);
      a *= 0.50;
    }
    return v * 0.55;
  }
  void main() {
    vec2 uv = (gl_FragCoord.xy - 0.5 * uRes) / min(uRes.x, uRes.y);
    uv.y -= 0.01;

    float weekly = clamp(uWeekly, 0.0, 1.0);
    float fiveH = clamp(uFiveH, 0.0, 1.0);
    float tokens = clamp(uTokens, 0.0, 1.0);
    float rate = clamp(uRate, 0.0, 1.0);
    float alive = smoothstep(0.03, 0.18, weekly);
    float energy = mix(0.40, 1.0, pow(weekly, 0.85)) * mix(0.78, 1.0, fiveH);
    float t = uTime * max(uFlowSpeed, 0.10);

    float scale = mix(1.08, 1.34, clamp((uScale - 0.55) / 0.75, 0.0, 1.0));

    // Major axis near-horizontal with a mild diagonal (matches Gemini plate).
    float diskAng = 0.32;
    mat2 Rd = rot2(-diskAng);
    mat2 Ri = rot2(diskAng);
    vec2 p = Rd * uv;

    // Thin side-on ellipse (thickness << length).
    float incline = 0.112;
    float halfH = max(scale * incline, 0.001);
    vec2 pe = vec2(p.x / scale, p.y / halfH);
    float diskR = max(length(pe), 1e-4);
    float ang = atan(pe.y, pe.x);

    // Two primary log-spiral arms + ragged secondary filaments (avoid nested-ring look).
    float twist = 0.85;
    float armPhase = ang * 2.0 / 6.2831853 - log(max(diskR, 0.035)) * twist - t * 0.022;
    float warp = 0.12 * fbm4(vec3(pe * 2.2, 0.4));
    float band = abs(fract(armPhase + warp) - 0.5);
    float arms = smoothstep(0.18, 0.02, band);
    float band2 = abs(fract(armPhase + 0.5 - warp * 0.7) - 0.5);
    arms = max(arms, smoothstep(0.14, 0.025, band2) * 0.72);
    // Broken outer filaments.
    float band3 = abs(fract(armPhase * 1.5 + 0.22 + warp) - 0.5);
    arms = max(arms, smoothstep(0.10, 0.02, band3) * smoothstep(0.35, 0.85, diskR) * 0.45);

    // High-frequency structure: hash clumps + fbm dust/mist.
    float mist = fbm4(vec3(pe * 4.0, t * 0.018)) * 0.5 + 0.5;
    float dustN = fbm4(vec3(pe * 7.0 + vec2(2.4, -1.1), t * 0.012)) * 0.5 + 0.5;
    float grain = fbm4(vec3(pe * 18.0, 5.1)) * 0.5 + 0.5;

    // Discrete bright knots along the arms (star-forming clumps).
    vec2 knotId = floor(vec2(ang * 7.0 + diskR * 3.0, diskR * 14.0));
    float knotH = hash21(knotId + 3.7);
    float knotH2 = hash21(knotId * 1.7 + 9.1);
    float knotGate = step(0.42, knotH) * max(arms, 0.35 * smoothstep(0.22, 0.05, abs(fract(armPhase + 0.25) - 0.5)));
    float knot = knotGate * pow(smoothstep(0.28, 0.95, knotH2), 1.2) * smoothstep(1.05, 0.1, diskR);
    vec2 knotId2 = floor(vec2(ang * 11.0, diskR * 22.0));
    float micro = step(0.78, hash21(knotId2 + 4.4)) * arms * smoothstep(1.0, 0.15, diskR);

    // Thin plate mask — hard vertical falloff so the ellipse stays flat.
    float diskMask = smoothstep(1.12, 0.10, diskR) * exp(-max(diskR - 0.92, 0.0) * 5.5);
    float plane = exp(-pow(abs(p.y) / halfH, 2.0) * 6.5);
    float diskBase = diskMask * plane;

    float armGlow = arms * (0.35 + 0.65 * mist) * (0.50 + 0.50 * grain);
    // Dust lanes: dark ribbons offset from bright arms, broken by noise.
    float laneBand = abs(fract(armPhase + 0.16 + warp * 0.5) - 0.5);
    float lane = smoothstep(0.13, 0.02, laneBand) * smoothstep(0.35, 0.90, dustN);
    float dustField = max(lane, smoothstep(0.58, 0.95, dustN) * (1.0 - armGlow * 0.65));
    dustField *= 0.55 + 0.45 * grain;
    float dust = dustField * diskBase * smoothstep(1.0, 0.15, diskR);

    float diskAmt = diskBase * (0.04 + 0.70 * armGlow + 1.7 * knot + 0.55 * micro + 0.12 * grain);
    diskAmt *= (1.0 - dust * 0.96);
    diskAmt *= (0.45 + 0.55 * weekly) * (0.70 + 0.30 * tokens) * alive;

    // Compact nucleus — keep surrounding disk readable.
    float coreDist = length(uv) / max(scale, 0.001);
    float core = exp(-coreDist * coreDist * 980.0);
    float coreHot = exp(-coreDist * coreDist * 280.0);
    float coreHalo = exp(-coreDist * coreDist * 70.0);

    // Wide bipolar jets: mostly vertical like the reference, slight disk-normal lean.
    vec2 jetAxis = normalize(mix(vec2(0.0, 1.0), Ri * vec2(0.0, 1.0), 0.28));
    float along = dot(uv, jetAxis);
    float across = length(uv - jetAxis * along);
    float jetReach = 1.65 * scale;
    float jetLen = smoothstep(jetReach, 0.015 * scale, abs(along));
    float jetWidth = (0.032 + 0.078 * abs(along / max(scale, 0.001))) * scale;
    float jetCore = exp(-pow(across / max(jetWidth, 0.0015), 2.0) * 2.0);
    float jetSheath = exp(-pow(across / max(jetWidth * 2.4, 0.0025), 2.0) * 1.35);
    float rib = 0.5 + 0.5 * sin(along * 22.0 - t * 2.6 + across * 55.0);
    float jetFil = 0.35 + 0.65 * gyroid(vec3(along * 8.0, across * 42.0, t * 0.6));
    jetFil = pow(clamp(jetFil * (0.45 + 0.55 * rib), 0.0, 1.0), 1.05);
    float jetKnots = pow(smoothstep(0.48, 0.96, 0.5 + 0.5 * sin(along * 11.0 - t * 1.8)), 1.8);
    // Side filaments.
    float side = exp(-pow((across - jetWidth * 0.55) / max(jetWidth * 0.35, 0.001), 2.0)) * 0.45;
    float jetGate = smoothstep(0.028 * scale, 0.10 * scale, abs(along));
    float jets = (jetCore * 1.2 + jetSheath * 0.55 + side * jetFil) * jetLen
               * (0.28 + 0.72 * jetFil) * (0.70 + 0.65 * jetKnots) * jetGate
               * (0.25 + 0.95 * rate) * (0.65 + 0.35 * fiveH) * alive;

    // High-contrast reference palette.
    vec3 cCore = vec3(1.0, 0.98, 0.90);
    vec3 cGold = vec3(1.0, 0.78, 0.32);
    vec3 cHot = mix(cGold, uColMid, 0.10);
    vec3 cPink = vec3(1.0, 0.28, 0.70);
    vec3 cViolet = vec3(0.78, 0.30, 1.0);
    vec3 cBlue = mix(vec3(0.12, 0.48, 1.0), uColOut, 0.08);
    vec3 cCyan = vec3(0.30, 0.85, 1.0);
    vec3 cJet = vec3(0.38, 0.76, 1.0);

    vec3 col = vec3(0.0);

    // Thin luminous floor (keep low so arms dominate).
    vec3 floorCol = mix(cBlue * 0.45, cViolet * 0.35, mist);
    col += floorCol * diskBase * (1.0 - dust * 0.85) * 0.14 * (0.50 + 0.50 * weekly) * energy * uDimFactor;

    // Arms + pink/purple/blue knots.
    float armHue = fract(armPhase);
    vec3 diskCol = mix(cBlue, cCyan, smoothstep(0.0, 0.35, armHue));
    diskCol = mix(diskCol, cViolet, smoothstep(0.25, 0.55, armHue));
    diskCol = mix(diskCol, cPink, smoothstep(0.50, 0.85, armHue));
    diskCol = mix(diskCol, cPink, knot * 1.25);
    diskCol = mix(diskCol, cViolet, knot * (1.0 - armHue) * 0.7);
    diskCol = mix(diskCol, cCyan, micro * 0.8);
    diskCol = mix(diskCol, cHot, smoothstep(0.50, 0.06, diskR) * (0.45 + 0.55 * armGlow));
    // Granular sparkle on arms.
    float sparkle = step(0.74, hash21(floor(pe * 48.0) + 2.3)) * max(arms, micro) * smoothstep(1.0, 0.2, diskR);
    diskCol += vec3(1.0, 0.70, 0.95) * sparkle * 0.75;
    diskCol += cCyan * micro * 0.45;
    col += diskCol * diskAmt * (0.90 + 0.25 * energy) * uDimFactor;

    // Inner accretion — warm, tight.
    float ring = exp(-pow((diskR - 0.10) * 14.0, 2.0)) * plane * weekly;
    col += cHot * ring * 0.55 * energy * uDimFactor;
    col += cGold * exp(-pow((diskR - 0.045) * 22.0, 2.0)) * plane * 0.28 * weekly * energy * uDimFactor;

    // Nucleus.
    float corePow = (0.60 + 1.10 * weekly) * energy;
    col += cCore * core * corePow * 2.8 * uDimFactor;
    col += cGold * coreHot * corePow * 0.40 * uDimFactor;
    col += mix(cHot, cCore, 0.35) * coreHalo * corePow * 0.10 * uDimFactor;

    // Jets.
    col += cJet * jets * 1.7 * uDimFactor;
    col += cCyan * jets * jetCore * (0.40 + 0.50 * rib) * uDimFactor;
    col += vec3(0.80, 0.92, 1.0) * jets * jetKnots * 0.7 * uDimFactor;

    // Very faint outer shell (reference halo) — keep subtle.
    float shell = exp(-pow((length(uv) - 0.78 * scale) * 5.5, 2.0));
    col += mix(cBlue, cViolet, 0.35) * shell * 0.02 * weekly * energy * uDimFactor;

    if (uIgnite > 0.0) {
      float sw = exp(-pow((coreDist - (0.015 + uIgnite * 0.3)) * 36.0, 2.0)) * exp(-uIgnite * 2.6);
      col += mix(uColMid, cCore, 0.45) * sw * 0.5 * uDimFactor;
    }
    if (uRebirth > 0.28) {
      float rt = (uRebirth - 0.28) / 0.72;
      float sw = exp(-pow((coreDist - (0.015 + rt * 0.4)) * 30.0, 2.0)) * exp(-rt * 2.2);
      col += cCore * sw * 0.55 * uDimFactor;
    }

    col = mix(col, col * vec3(0.55, 0.58, 0.66), uUnknown * 0.55);
    fragColor = vec4(max(col, 0.0), 1.0);
  }`;

  const BRIGHT_FS = `#version 300 es
  precision highp float; precision highp int; in vec2 vUv; out vec4 fragColor; uniform sampler2D uTex;
  void main() {
    vec3 c = texture(uTex, vUv).rgb;
    float lum = dot(c, vec3(0.2126, 0.7152, 0.0722));
    float knee = lum > 1.0 ? (1.0 + (lum - 1.0) * 0.35) / lum : 1.0;
    fragColor = vec4(c * knee * smoothstep(0.38, 0.92, lum), 1.0);
  }`;

  const BLUR_FS = `#version 300 es
  precision highp float; precision highp int; in vec2 vUv; out vec4 fragColor; uniform sampler2D uTex; uniform vec2 uDir;
  void main() {
    vec3 sum = texture(uTex, vUv).rgb * 0.227027;
    const float w[4] = float[4](0.1945946, 0.1216216, 0.054054, 0.016216);
    for (int i = 1; i <= 4; i++) {
      vec2 off = uDir * float(i) * 1.5;
      sum += (texture(uTex, vUv + off).rgb + texture(uTex, vUv - off).rgb) * w[i - 1];
    }
    fragColor = vec4(sum, 1.0);
  }`;

  const COMPOSITE_FS = `#version 300 es
  precision highp float; precision highp int; in vec2 vUv; out vec4 fragColor;
  uniform sampler2D uScene; uniform sampler2D uBloom; uniform float uBloomStrength;
  vec3 aces(vec3 x) { return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0); }
  float hash12(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
  void main() {
    vec2 p = vUv * 2.0 - 1.0, ca = p * 0.0015;
    vec3 bloom = vec3(texture(uBloom, vUv + ca).r, texture(uBloom, vUv).g, texture(uBloom, vUv - ca).b);
    vec3 hdr = (texture(uScene, vUv).rgb + bloom * uBloomStrength) * clamp(1.0 - dot(p, p) * 0.16, 0.58, 1.0);
    vec3 mapped = pow(aces(hdr * 1.12), vec3(1.0 / 2.2));
    float dither = (hash12(gl_FragCoord.xy) + hash12(gl_FragCoord.xy + 19.37) - 1.0) * (1.5 / 255.0);
    fragColor = vec4(mapped + dither, 1.0);
  }`;

  function compile(t, s) { const sh = gl.createShader(t); gl.shaderSource(sh, s); gl.compileShader(sh); if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(sh)); return sh; }
  function link(v, f) { const p = gl.createProgram(); gl.attachShader(p, compile(gl.VERTEX_SHADER, v)); gl.attachShader(p, compile(gl.FRAGMENT_SHADER, f)); gl.linkProgram(p); if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p)); return p; }

  let progBg, progStar, progQuasar, progRib, progPart, progBright, progBlur, progComp;
  try {
    progBg = link(FULLSCREEN_VS, BG_FS); progStar = link(FULLSCREEN_VS, STAR_FS);
    progQuasar = link(FULLSCREEN_VS, QUASAR_FS);
    progRib = link(RIBBON_VS, RIBBON_FS); progPart = link(PARTICLE_VS, PARTICLE_FS);
    progBright = link(FULLSCREEN_VS, BRIGHT_FS); progBlur = link(FULLSCREEN_VS, BLUR_FS); progComp = link(FULLSCREEN_VS, COMPOSITE_FS);
  } catch (err) {
    document.getElementById('fallbackMsg').textContent = '着色器初始化异常：' + err.message;
    document.getElementById('fallbackNotice').style.display = 'flex';
    return;
  }

  const getU = (p, ns) => Object.fromEntries(ns.map(n => [n, gl.getUniformLocation(p, n)]));
  const uBg = getU(progBg, ['uRes','uTime','uNebLeft','uNebRight','uNebBottom','uClusterEnergy','uPreDither','uDeepSpace']);
  const uStar = getU(progStar, ['uRes','uTime','uStarOffset','uStarScale','uDimFactor','uWeekly','uFiveH','uTokens','uRate','uFlowSpeed','uUnknown','uFiveHProg','uWeeklyProg','uFiveHKnown','uWeeklyKnown','uHoverPart','uHoverAmt','uPrismatic','uIgnite','uRebirth','uRot','uMouse','uMouseActive','uMouseSign','uColCore','uColMid','uColOut','uSteps']);
  const uQuasar = getU(progQuasar, ['uRes','uTime','uWeekly','uFiveH','uTokens','uRate','uFlowSpeed','uUnknown','uDimFactor','uIgnite','uRebirth','uScale','uColCore','uColMid','uColOut']);
  const uRib = getU(progRib, ['uRes','uTime','uStarOffset','uStarScale','uDimFactor','uWeekly','uFiveH','uFlowSpeed','uUnknown','uHoverPart','uHoverAmt','uIgnite','uRebirth','uRot','uMouse','uMouseActive','uMouseSign','uColCore','uColMid','uColOut']);
  const uPart = getU(progPart, ['uRes','uTime','uStarOffset','uStarScale','uDimFactor','uWeekly','uFiveH','uTokens','uWeekTokens','uRate','uFlowSpeed','uUnknown','uHoverPart','uHoverAmt','uDailyDissipate','uRot','uMouse','uMouseActive','uMouseSign','uDpr','uColCore','uColMid','uColOut']);
  const uBright = getU(progBright, ['uTex']), uBlur = getU(progBlur, ['uTex','uDir']), uComp = getU(progComp, ['uScene','uBloom','uBloomStrength']);

  const emptyVao = gl.createVertexArray();
  const MAX_STRANDS = 60, SEGMENTS = 64, VERTS_PER_STRAND = SEGMENTS * 6;
  const ribData = new Float32Array(MAX_STRANDS * VERTS_PER_STRAND * 4);
  {
    let ptr = 0, rng = 2026;
    const rand = () => { rng = (rng * 16807) % 2147483647; return (rng - 1) / 2147483646; };
    for (let s = 0; s < MAX_STRANDS; s++) {
      const sid = s / MAX_STRANDS, seed = rand();
      for (let i = 0; i < SEGMENTS; i++) {
        const t0 = i / SEGMENTS, t1 = (i + 1) / SEGMENTS;
        ribData[ptr++] = t0; ribData[ptr++] = -1; ribData[ptr++] = sid; ribData[ptr++] = seed;
        ribData[ptr++] = t0; ribData[ptr++] =  1; ribData[ptr++] = sid; ribData[ptr++] = seed;
        ribData[ptr++] = t1; ribData[ptr++] = -1; ribData[ptr++] = sid; ribData[ptr++] = seed;
        ribData[ptr++] = t0; ribData[ptr++] =  1; ribData[ptr++] = sid; ribData[ptr++] = seed;
        ribData[ptr++] = t1; ribData[ptr++] =  1; ribData[ptr++] = sid; ribData[ptr++] = seed;
        ribData[ptr++] = t1; ribData[ptr++] = -1; ribData[ptr++] = sid; ribData[ptr++] = seed;
      }
    }
  }
  const ribVao = gl.createVertexArray();
  gl.bindVertexArray(ribVao);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, ribData, gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 0, 0);

  const MAX_PARTICLES = 7200;
  const partData = new Float32Array(MAX_PARTICLES * 4);
  {
    let rng = 9001;
    const rand = () => { rng = (rng * 16807) % 2147483647; return (rng - 1) / 2147483646; };
    for (let i = 0; i < MAX_PARTICLES; i++) {
      partData[i * 4 + 0] = Math.acos(rand() * 2.0 - 1.0);
      partData[i * 4 + 1] = rand() * Math.PI * 2.0;
      partData[i * 4 + 2] = rand();
      partData[i * 4 + 3] = rand();
    }
  }
  const partVao = gl.createVertexArray();
  gl.bindVertexArray(partVao);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, partData, gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 4, gl.FLOAT, false, 0, 0);
  gl.bindVertexArray(null);

  // Probe safe 16-bit half-float FBO support (eliminates 8-bit dark-sky color banding & preserves HDR detail)
  let useHalfFloatFBO = (() => {
    while (gl.getError() !== gl.NO_ERROR) {}
    const ext = gl.getExtension('EXT_color_buffer_float') || gl.getExtension('EXT_color_buffer_half_float');
    if (!ext) return false;
    gl.getExtension('EXT_float_blend');
    const tTex = gl.createTexture();
    const tFbo = gl.createFramebuffer();
    let ok = false;
    try {
      gl.bindTexture(gl.TEXTURE_2D, tTex);
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, 2, 2, 0, gl.RGBA, gl.HALF_FLOAT, null);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
      gl.bindFramebuffer(gl.FRAMEBUFFER, tFbo);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tTex, 0);
      ok = (gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE) && (gl.getError() === gl.NO_ERROR);
    } catch (_) { ok = false; }
    while (gl.getError() !== gl.NO_ERROR) {}
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.deleteFramebuffer(tFbo);
    gl.deleteTexture(tTex);
    return ok;
  })();

  function createFBO(w, h, halfFloat) {
    const tex = gl.createTexture();
    const fbo = gl.createFramebuffer();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    if (halfFloat) {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA16F, w, h, 0, gl.RGBA, gl.HALF_FLOAT, null);
    } else {
      gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    }
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
    if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE || gl.getError() !== gl.NO_ERROR) {
      while (gl.getError() !== gl.NO_ERROR) {}
      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      gl.deleteFramebuffer(fbo);
      gl.deleteTexture(tex);
      throw Error('Framebuffer allocation failed');
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return { fbo, tex, w, h };
  }
  const destroyFBO = o => { if (o) { gl.deleteFramebuffer(o.fbo); gl.deleteTexture(o.tex); } };

  let fboScene = null, fboBloomA = null, fboBloomB = null;
  let renderW = 1, renderH = 1, renderDpr = 1, lastClientW = 0, lastClientH = 0;

  const QUALITY_PRESETS = {
    low:   { scale: 0.72, maxDpr: 1.0, steps: 20, strands: 32, particles: 2400 },
    high:  { scale: 1.00, maxDpr: 1.5, steps: 28, strands: 46, particles: 4800 },
    ultra: { scale: 1.00, maxDpr: 2.0, steps: 38, strands: 60, particles: 7200 }
  };

  function allocateFBOs(w, h) {
    destroyFBO(fboScene); destroyFBO(fboBloomA); destroyFBO(fboBloomB);
    fboScene = fboBloomA = fboBloomB = null;
    try {
      fboScene = createFBO(w, h, useHalfFloatFBO);
      fboBloomA = createFBO(Math.max(2, w >> 1), Math.max(2, h >> 1), useHalfFloatFBO);
      fboBloomB = createFBO(Math.max(2, w >> 1), Math.max(2, h >> 1), useHalfFloatFBO);
    } catch (err) {
      if (!useHalfFloatFBO) throw err;
      useHalfFloatFBO = false;
      destroyFBO(fboScene); destroyFBO(fboBloomA); destroyFBO(fboBloomB);
      fboScene = createFBO(w, h, false);
      fboBloomA = createFBO(Math.max(2, w >> 1), Math.max(2, h >> 1), false);
      fboBloomB = createFBO(Math.max(2, w >> 1), Math.max(2, h >> 1), false);
    }
  }

  function resize() {
    const cw = Math.max(1, canvas.clientWidth || window.innerWidth || 1280);
    const ch = Math.max(1, canvas.clientHeight || window.innerHeight || 720);
    lastClientW = cw; lastClientH = ch;
    const q = QUALITY_PRESETS[config.quality] || QUALITY_PRESETS.high;
    const cap = { low: [1920,1080], high: [2560,1440], ultra: [3840,2160] }[config.quality] || [2560,1440];
    renderDpr = Math.min(window.devicePixelRatio || 1, q.maxDpr, cap[0]/cw, cap[1]/ch);
    renderW = Math.max(2, Math.floor(cw * renderDpr * q.scale));
    renderH = Math.max(2, Math.floor(ch * renderDpr * q.scale));
    canvas.width = renderW; canvas.height = renderH;
    allocateFBOs(renderW, renderH);
    document.getElementById('resReadout').textContent = `Canvas: ${renderW}×${renderH} (${useHalfFloatFBO ? '16F' : '8b'})`;
  }
  window.addEventListener('resize', resize);
  if (typeof ResizeObserver !== 'undefined') new ResizeObserver(resize).observe(canvas);
  resize();

  // Brand anchors per star
  const anchorContainer = document.getElementById('brandAnchors');
  const emblemEls = {};
  for (const a of AGENTS) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 64 64');
    svg.classList.add('star-emblem');
    if (a.id === 'antigravity') svg.classList.add('emblem-multicolor');
    svg.style.color = a.dotHex;
    if (a.id === 'qoder') {
      svg.classList.add('emblem-qoder');
      const logo = document.createElementNS('http://www.w3.org/2000/svg', 'image');
      logo.setAttribute('href', 'qoder-mark-transparent.png');
      logo.setAttribute('width', '64');
      logo.setAttribute('height', '64');
      logo.setAttribute('preserveAspectRatio', 'xMidYMid meet');
      svg.appendChild(logo);
    } else {
      svg.innerHTML = BRAND_SVGS[a.id] || BRAND_SVGS.codex;
    }
    anchorContainer.appendChild(svg);
    emblemEls[a.id] = svg;
  }

  // =========================================================================
  // UI Rendering (Summary + Constellation Launch Dock + Popover)
  // =========================================================================
  const fmtTokens = window.STELLAR_TELEMETRY.formatTokens;
  const exactTokens = window.STELLAR_TELEMETRY.exactTokens;
  function showTokenValue(id, value) {
    const el = document.getElementById(id);
    el.textContent = fmtTokens(value);
    el.title = exactTokens(value);
    el.classList.toggle('metric-unknown', value === null);
  }
  function renderConsumptionHistory(days, emptyText) {
    const qoder = config.focusedId === 'qoder';
    const history = window.STELLAR_TELEMETRY.adaptRecentDays(days, qoder ? 'credits' : 'tokens')
      .map(day => ({date:day.date, amount:qoder ? day.totalCredits : day.totalTokens}));
    const chart = document.getElementById('consumptionChart');
    const message = document.getElementById('consumptionTrendStatus');
    chart.hidden = !history.some(day => day.amount !== null);
    message.hidden = !chart.hidden;
    message.textContent = chart.hidden ? emptyText : '';
    if (chart.hidden) { chart.replaceChildren(); return; }
    chart.style.setProperty('--chart-days', history.length);
    const max = Math.max(1, ...history.map(day => day.amount ?? 0));
    chart.innerHTML = history.map(({date,amount}, index) => {
      const day = index + 1;
      const tick = day === 1 || day % 5 === 0;
      const label = `${Number(date.slice(5,7))}/${Number(date.slice(8,10))}`;
      const value = qoder ? creditFmt(amount) : exactTokens(amount) || '未知';
      const height = amount > 0 ? Math.round(amount / max * 100) : 0;
      const marker = amount === null ? 'day-unknown' : amount === 0 ? 'day-zero' : '';
      return `<li class="${marker}" title="${date} · ${value}" aria-label="${date} · ${value}">
        <span class="chart-track" aria-hidden="true"><i style="--bar-height:${height}%"></i></span>
        <span aria-hidden="true">${tick ? label : ''}</span></li>`;
    }).join('');
  }
  const fmtMin = m => m == null ? '未知' : `${Math.floor(Math.round(m) / 60)}h ${String(Math.round(m) % 60).padStart(2, '0')}m`;
  const fmtHr  = h => h == null ? '未知' : `${Math.floor(Math.round(h) / 24)}d ${String(Math.round(h) % 24).padStart(2, '0')}h`;
  function getLifeClass(a) {
    if (a.id === 'qoder') return a.creditQuota || a.todayCredits != null || a.sevenDayCredits != null || a.activity !== 'unknown' ? 'local' : 'unknown';
    if (a.weeklyRemainingPct === 0) return 'collapsed';
    if (a.fiveHourRemainingPct === 0) return 'dormant';
    if (a.weeklyRemainingPct === null && a.fiveHourRemainingPct === null) return (a.todayTotalTokens !== null || a.weeklyTotalTokens !== null) ? 'local' : 'unknown';
    return 'active';
  }
  function getLifeLabel(a) {
    const c = getLifeClass(a);
    if (a.id === 'qoder') {
      const activity = ({working:'Working',idle:'Idle',waiting:'Waiting'})[a.activity] || 'Unknown';
      return a.creditQuota?.quotaExceeded === true ? activity + ' · 积分耗尽' : activity;
    }
    if (c === 'local') return ({working:'Working',idle:'Idle',waiting:'Waiting'})[a.activity] || 'Token · 本地监控';
    if (c === 'unknown') return 'Unknown · 待同步';
    if (c === 'collapsed') return 'Collapsed · 引力坍缩';
    if (c === 'dormant') return 'Dormant · 5h休眠';
    return ({ idle:'Idle', working:'Working', waiting:'Waiting', burst:'Burst' })[a.activity] || 'Unknown';
  }

  function formatTagMetrics(a) {
    if (a.id === 'qoder') {
      const remaining = a.creditQuota?.remainingPercent;
      const today = a.todayCredits == null ? '未知' : creditFmt(a.todayCredits);
      const rem = remaining == null ? '未知' : Math.round(remaining) + '%';
      return `剩余 ${rem} · 今日 ${today}`;
    }
    const w = a.weeklyRemainingPct == null ? '未知' : Math.round(a.weeklyRemainingPct) + '%';
    const f = a.fiveHourRemainingPct == null ? '未知' : Math.round(a.fiveHourRemainingPct) + '%';
    return `周 ${w} · 5h ${f}`;
  }

  function renderStarTags() {
    const host = document.getElementById('starTags');
    if (!host) return;
    const vis = getVisibleAgents();
    const ids = vis.map(a => a.id).join(',');
    if (host.dataset.slots !== ids) {
      host.dataset.slots = ids;
      host.innerHTML = vis.map(a => `<button type="button" class="star-tag" data-star="${a.id}" style="--agent-color:${a.dotHex}">
        <span class="tag-name">${a.shortName}</span>
        <span class="tag-metrics"></span>
        <span class="tag-activity"></span>
      </button>`).join('');
    }
    for (const a of vis) {
      const el = host.querySelector(`[data-star="${a.id}"]`);
      if (!el) continue;
      const metrics = el.querySelector('.tag-metrics');
      const activity = el.querySelector('.tag-activity');
      const nextMetrics = formatTagMetrics(a);
      const nextActivity = ({working:'working',waiting:'waiting',idle:'idle'})[a.activity] || 'unknown';
      if (metrics.textContent !== nextMetrics) metrics.textContent = nextMetrics;
      if (activity.textContent !== nextActivity) activity.textContent = nextActivity;
      const hot = hoveredAgentId === a.id || config.focusedId === a.id;
      el.classList.toggle('is-focused', config.focusedId === a.id);
      el.classList.toggle('is-hot', hot);
      el.classList.toggle('is-dim', !!(config.focusedId && config.focusedId !== a.id));
      el.setAttribute('aria-pressed', String(config.focusedId === a.id));
      el.disabled = !config.showDetails;
    }
    for (const el of host.querySelectorAll('.star-tag')) {
      if (!vis.some(a => a.id === el.dataset.star)) el.remove();
    }
  }

  function renderSummaryRows() {
    const vis = getVisibleAgents();
    const box = document.getElementById('agentSummaryRows');
    const card = document.getElementById('agentCard');
    const detail = document.getElementById('agentDetail');
    // Cluster redesign: never surface the old left summary / consumption cards.
    if (card) card.hidden = true;
    const consumption = document.getElementById('consumptionCard');
    if (consumption) consumption.hidden = true;
    renderStarTags();
    renderQuotaContext();
    if (!box || !detail) return;
    const slots = vis.map(a => a.id).join(',');
    if (box.dataset.slots !== slots) {
      if (box.contains(detail)) card?.append(detail);
      box.dataset.slots = slots;
      box.innerHTML = vis.map(a => `<div class="agent-row" style="--agent-color:${a.dotHex};--agent-tint:${a.dotHex}19">
          <button type="button" class="agent-line" data-open="${a.id}" aria-controls="agentDetail">
            <span class="name"><span class="dot"></span>${a.shortName}</span>
            <strong data-part="1"></strong><strong data-part="2"></strong><strong data-part="3"></strong>
          </button></div>`).join('');
    }
    if (detail) detail.hidden = true;
  }

  function focusAgent(id) {
    if (!config.showDetails || !getVisibleAgents().some(a=>a.id===id)) return;
    if (config.focusedId === id) { clearFocus(); return; }
    config.focusedId = id;
    config.hoverPart = 0;
    renderSummaryRows();
    document.getElementById('agentDetail').scrollTop = 0;
    updateAgentDetail();
    renderConsumptionHistory(null, location.protocol === 'file:' ? '连接本机后台后查看趋势' : '正在读取日统计…');
    window.dispatchEvent(new CustomEvent('stellar-consumption-selection', {detail:id}));
  }
  function clearFocus() {
    const selected = config.focusedId !== null;
    config.focusedId = null; config.hoverPart = 0;
    renderSummaryRows();
    if (selected) window.dispatchEvent(new CustomEvent('stellar-consumption-selection', {detail:null}));
  }
  function updateAgentDetail() {
    if (!config.focusedId) return;
    const a = agentById(config.focusedId);
    const detail = document.getElementById('agentDetail');
    detail.style.setProperty('--agent-color', a.dotHex);

    detail.setAttribute('aria-label', `${a.name} 详情`);
    document.getElementById('consumptionCard').style.setProperty('--agent-color', a.dotHex);
    document.getElementById('consumptionAgent').textContent = a.name;
    showTokenValue('pWeekTokens', a.weeklyTotalTokens);
    showTokenValue('tokenYesterday', a.yesterdayTokens);
    showTokenValue('tokenMonth', a.monthToDateTokens);
    showTokenValue('tokenYear', a.yearToDateTokens);
    const notes = [];
    const qoder = a.id === 'qoder';
    document.getElementById('consumptionTitle').textContent = qoder ? '本机 Credits 消耗' : '本机 Token 消耗';
    if (qoder) {
      for (const [id,value] of [['tokenYesterday',a.yesterdayCredits],['tokenMonth',a.monthToDateCredits],['tokenYear',a.yearToDateCredits]]) {
        const el = document.getElementById(id);
        el.textContent = creditFmt(value);
        el.title = value == null ? '未知' : '本机可计费积分 · ' + creditFmt(value);
        el.classList.toggle('metric-unknown', value == null);
      }
    }
    const detailGrid = document.getElementById('agentDetailGrid');
    detailGrid.querySelector('[data-part="4"] dt').textContent = qoder ? '本机近7日积分' : '本机近7日 Token';
    detailGrid.querySelector('[data-part="5"]').hidden = qoder;
    detailGrid.querySelector('[data-part="6"]').hidden = qoder;
    detailGrid.querySelectorAll('[data-qoder-only]').forEach(el=>el.hidden=!qoder);
    if (qoder) {
      const quota = a.creditQuota ?? a.historicalCreditQuota;
      const pool = b => !b ? '未知' : creditFmt(b.remaining)+' / '+creditFmt(b.total);
      document.getElementById('pQoderIncluded').textContent = pool(quota?.included);
      document.getElementById('pQoderAddOn').textContent = pool(quota?.addOn);
      document.getElementById('pQoderOrg').textContent = pool(quota?.organization);
      document.getElementById('pQoderOrg').parentElement.hidden = !quota?.organization;
      document.getElementById('pQoderExpiry').textContent = quota?.expiresAt ? new Date(quota.expiresAt).toLocaleString() : '未知';
      document.getElementById('pQoderExpiry').title = '套餐到期时间，非已确认的重置时间';
      document.getElementById('pQoderIncluded').title = (a.creditQuota ? '' : '历史快照 · ') + '套餐剩余 / 总积分';
      document.getElementById('pQoderAddOn').title = (a.creditQuota ? '' : '历史快照 · ') + '额外积分包剩余 / 总积分';
    }
    if (qoder) {
      const total = document.getElementById('pWeekTokens');
      total.textContent = creditFmt(a.sevenDayCredits);
      total.classList.toggle('metric-unknown', a.sevenDayCredits == null);
      total.title = '本地日志记录，非账户实扣';
      notes.push(a.qoderEdition === 'cn' ? '国内版' : '国际版');
      const failure = {
        'cli-not-installed':'CLI 未安装',
        'authorization-required':'CLI 未登录',
        'authorization-expired':'CLI 登录过期',
        'cli-version-unsupported':'CLI 版本不兼容',
        'cli-query-capability-unavailable':'CLI 查询不可用',
        'cli-query-failed':'CLI 查询失败'
      }[a.quotaFailure];
      if (failure) notes.push(failure);
      if (a.creditQuota) {
        notes.push((a.quotaSource === 'current-cli' ? 'CLI 实时' : '桌面端快照') + ' · 未绑定');
        if (a.creditQuota.plan) notes.push(a.creditQuota.plan);
      } else {
        notes.push(a.creditQuotaStatus === 'stale' ? '额度已过期' : '额度不可用');
      }
      if ((a.todayNonBillableCredits ?? 0) > 0 || (a.sevenDayNonBillableCredits ?? 0) > 0)
        notes.push('非计费 今 '+creditFmt(a.todayNonBillableCredits)+' · 7日 '+creditFmt(a.sevenDayNonBillableCredits));
    }
    if (a.id === 'antigravity') {
      notes.push('Gemini 模型池');
      if (a.quotaPlan) notes.push(a.quotaPlan);
      if (a.historicalQuotaObservedAt) notes.push('历史额度 · ' + new Date(a.historicalQuotaObservedAt).toLocaleString());
      if (a.quotaSource === 'island-cache') notes.push('AgentIsland 缓存');
      else if (a.quotaSource === 'headless') notes.push('实时查询快照');
      else if (a.quotaSource === 'statusline') notes.push('AGY 状态栏快照');
      else if (a.quotaSource === 'current-cli') notes.push('CLI 当前账户');
      else notes.push(({'cli-not-installed':'未安装 Antigravity CLI','cli-version-unsupported':'Antigravity CLI 版本过旧','headless-query-failed':'CLI /usage 查询失败','authorization-required':'本地额度接口需授权','no-listener':'未发现 Antigravity 监听服务','endpoint-unavailable':'本地额度接口不可读','ambiguous':'多个额度源，请选择安装路径'})[a.quotaFailure] || '额度暂不可用');
    }
    if (a.id === 'claude' && a.weeklyRemainingPct === null && a.fiveHourRemainingPct === null) notes.push('本地 Token 模式 · 订阅额度未接入');
    document.getElementById('orbitLegend').hidden = a.fiveHourRemainingMin === null && a.weeklyRemainingHours === null;
    if (a.id !== 'antigravity' && a.quotaAccountVerified === false && (a.weeklyRemainingPct !== null || a.fiveHourRemainingPct !== null)) notes.push('本地实时额度 · 账户未验证');
    if (a.quotaObservedAt) notes.push('更新于 ' + new Date(a.quotaObservedAt).toLocaleTimeString());
    if (a.accountRecentSevenTokens !== null && a.accountRecentSevenTokens !== undefined)
      notes.push('账户近7日已报 ' + fmtTokens(a.accountRecentSevenTokens) + (a.accountLastReportedDate ? ' · ' + a.accountLastReportedDate : ''));
    document.getElementById('quotaSourceNote').textContent = notes.join(' · ');
    document.getElementById('quotaSourceNote').title = exactTokens(a.accountRecentSevenTokens);
    document.getElementById('pState').textContent = getLifeLabel(a);
    document.getElementById('pFiveHReset').textContent = fmtMin(a.fiveHourRemainingMin);
    document.getElementById('pWeeklyReset').textContent = fmtHr(a.weeklyRemainingHours);
  }

  const quotaFailures = Object.freeze({
    'cli-not-installed':'未安装 Antigravity CLI', 'cli-version-unsupported':'Antigravity CLI 版本过旧',
    'headless-query-failed':'CLI 查询失败', 'authorization-required':'需要重新授权或登录',
    'authorization-expired':'登录已失效', 'no-listener':'未发现本地监听服务',
    'endpoint-unavailable':'本地额度接口不可读', 'cache-stale':'缓存已过期',
    'ambiguous':'有多个额度来源', 'cli-query-capability-unavailable':'CLI 不支持额度查询',
    'cli-query-failed':'CLI 查询失败', 'preflight-unconfirmed':'无法确认查询能力',
    'query-timeout':'额度查询超时', 'format-incompatible':'额度格式不兼容',
    'statusline-not-configured':'尚未配置 Claude Statusline', 'statusline-waiting':'等待 Claude Statusline 数据',
    'statusline-no-quota':'Claude Statusline 没有订阅额度', 'statusline-stale':'Claude Statusline 已过期',
    'statusline-invalid':'Claude Statusline 格式不兼容'
  });
  function renderQuotaContext() {
    const panel = document.getElementById('quotaContext');
    const a = agentById(config.focusedId);
    panel.hidden = !a || !['antigravity','claude'].includes(a.id);
    if (panel.hidden) return;
    const isLive = document.body.dataset.live === 'true';
    panel.querySelector('h2').textContent = a.shortName + ' 额度';
    panel.querySelector('[data-quota-refresh]').hidden = a.id !== 'antigravity' || !!document.body.dataset.manual;
    const status = panel.querySelector('[data-quota-refresh-status]');
    status.hidden = a.id !== 'antigravity' || !!document.body.dataset.manual;
    const current = panel.querySelector('[data-quota-current]');
    current.textContent = formatTagMetrics(a);
    const labels = [];
    if (isLive) {
      if (a.quotaObservedAt) labels.push('最近观测 ' + new Date(a.quotaObservedAt).toLocaleString());
      if (a.quotaSource) labels.push(({ headless:'实时查询快照', 'current-cli':'CLI', statusline:'Statusline', 'island-cache':'AgentIsland 缓存' })[a.quotaSource] || '本机快照');
      if (a.quotaAccountVerified === false && a.quotaSource) labels.push('账户未验证');
      if (a.quotaFailure) labels.push(quotaFailures[a.quotaFailure] || '额度查询失败');
      for (const [label, live, historical, at] of [
        ['周', a.weeklyRemainingPct, a.historicalWeeklyRemainingPct, a.historicalWeeklyObservedAt],
        ['5h', a.fiveHourRemainingPct, a.historicalFiveHourRemainingPct, a.historicalFiveHourObservedAt]
      ]) {
        if (live == null && historical != null && at)
          labels.push(label + ' 上次成功 ' + Math.round(historical) + '% · ' + new Date(at).toLocaleString() + '（历史）');
      }
    } else labels.push(document.getElementById('connectionBadge').textContent);
    panel.querySelector('[data-quota-metadata]').textContent = labels.join(' · ');
  }

  function refreshAgentSlots() {
    if (config.focusedId && !getVisibleAgents().some(a => a.id === config.focusedId)) clearFocus();
    renderSummaryRows();
  }
  function setAgentSlot(index,id) {
    config.agentSlots = window.STELLAR_TELEMETRY.changeAgentSlot(config.agentSlots,index,id);
    refreshAgentSlots();
  }
  function setQuality(q) {
    if (!QUALITY_PRESETS[q]) return;
    if (config.quality === q) return;
    config.quality = q; resize();
  }
  // Browser design controls share the same config as Wallpaper Engine properties.
  const byId = id => document.getElementById(id);
  const engineSlotMenus = [];
  function prepareEngineControls() {
    if (engineSlotMenus.length) return;
    for (const select of byId('drawer').querySelectorAll('.agent-slots select')) {
      const wrapper = document.createElement('span');
      wrapper.className = 'engine-slot';
      const trigger = document.createElement('button');
      trigger.type = 'button';
      trigger.className = 'engine-slot-trigger';
      trigger.setAttribute('aria-expanded', 'false');
      const choices = document.createElement('span');
      choices.className = 'engine-slot-choices';
      choices.hidden = true;
      const close = () => {
        choices.hidden = true;
        trigger.setAttribute('aria-expanded', 'false');
      };
      for (const option of select.options) {
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = option.textContent;
        button.addEventListener('click', () => {
          select.value = option.value;
          select.dispatchEvent(new Event('change'));
          close();
          trigger.focus();
        });
        choices.appendChild(button);
      }
      trigger.addEventListener('click', () => {
        const open = choices.hidden;
        engineSlotMenus.forEach(menu => menu.close());
        choices.hidden = !open;
        trigger.setAttribute('aria-expanded', String(open));
      });
      engineSlotMenus.push({close, sync() {
        trigger.textContent = select.selectedOptions[0]?.textContent;
        trigger.setAttribute('aria-label', select.getAttribute('aria-label') + ' · ' + trigger.textContent);
        Array.from(choices.children).forEach((option, i) => {
          option.setAttribute('aria-pressed', String(i === select.selectedIndex));
        });
      }});
      wrapper.append(trigger, choices);
      select.hidden = true;
      select.after(wrapper);
    }
  }
  function setDrawer(open) {
    if (open && managedWallpaper) {
      prepareEngineControls();
      syncConfigUI();
    }
    if (!open) engineSlotMenus.forEach(menu => menu.close());
    byId('drawer').classList.toggle('open', open);
    document.body.classList.toggle('settings-open', open);
  }
  function syncConfigUI() {
    config.agentSlots.forEach((id,i)=>{ const el=byId('agentSlot'+(i+1)); el.value=id; el.parentElement.classList.toggle('slot-inactive',id==='none'); });
    byId('cScale').value = Math.round(config.starScale*100);
    byId('vScale').textContent = Math.round(config.starScale*100)+'%';
    byId('cOffsetY').value = Math.round(config.offsetY*100);
    byId('vOffsetY').textContent = Math.round(config.offsetY*100)+'%';
    byId('cParticles').value = Math.round(config.particleDensity*100);
    byId('vParticles').textContent = Math.round(config.particleDensity*100)+'%';
    byId('cSpeed').value = Math.round(config.animSpeed*100);
    byId('vSpeed').textContent = config.animSpeed.toFixed(2)+'x';
    byId('cFps').value = Math.round(config.fpsLimit);
    byId('vFps').textContent = Math.round(config.fpsLimit)+' FPS';
    byId('cSummary').checked = config.showSummary;
    byId('cDetails').checked = config.showDetails;
    engineSlotMenus.forEach(menu => menu.sync());
    byId('vMouseMode').textContent = {attract:'吸引',repel:'排斥',off:'关闭'}[config.mouseMode];
    for (const [selector,active] of [
      ['#mouseSeg [data-val]',config.mouseMode],
      ['#qualSeg [data-val]',config.quality],
      ['#iconSeg [data-val]',config.showIcons?'1':'0']
    ]) document.querySelectorAll(selector).forEach(b=>{
      const on=(b.dataset.count??b.dataset.val)===active;
      b.classList.toggle('active',on); b.setAttribute('aria-pressed',String(on));
    });
  }
  function setSummary(flag) { config.showSummary=flag; renderSummaryRows(); }
  function setDetails(flag) { config.showDetails=flag; if(!flag) clearFocus(); else renderSummaryRows(); }
  function resetCamera() {
    config.targetRotX = .2;
    config.targetRotY = 0;
    for (const agent of AGENTS) {
      agent.targetLocalRotX = 0;
      agent.targetLocalRotY = 0;
    }
  }
  const visualDefaults = Object.freeze({
    agentSlots:[...config.agentSlots], starScale:config.starScale, offsetY:config.offsetY,
    particleDensity:config.particleDensity, animSpeed:config.animSpeed, mouseMode:config.mouseMode,
    quality:config.quality, fpsLimit:config.fpsLimit, showIcons:config.showIcons,
    showSummary:config.showSummary, showDetails:config.showDetails
  });
  const storageKey='stellar.visual.v3';
  function saveVisual() {
    // Browser preview only; native wallpaper overrides are never stored.
    if (managedWallpaper) return;
    try { localStorage.setItem(storageKey,JSON.stringify(Object.fromEntries(Object.keys(visualDefaults).map(k=>[k,config[k]])))); } catch {}
  }
  function applyVisual(v) {
    if(!v || typeof v!=='object') return;
    const d=visualDefaults;
    config.agentSlots=window.STELLAR_TELEMETRY.normalizeAgentSlots(v.agentSlots ?? d.agentSlots,v.visibleCount);
    refreshAgentSlots();
    config.starScale=finite(v.starScale,d.starScale,.65,1.3);
    config.offsetY=finite(v.offsetY,d.offsetY,-.2,.2);
    config.particleDensity=finite(v.particleDensity,d.particleDensity,.25,1);
    config.animSpeed=finite(v.animSpeed,d.animSpeed,.3,2);
    config.mouseMode=oneOf(v.mouseMode,['attract','repel','off'],d.mouseMode);
    setQuality(oneOf(v.quality,['low','high','ultra'],d.quality));
    config.fpsLimit=finite(v.fpsLimit,d.fpsLimit,1,60);
    config.showIcons=typeof v.showIcons==='boolean'?v.showIcons:d.showIcons;
    setSummary(typeof v.showSummary==='boolean'?v.showSummary:d.showSummary);
    setDetails(typeof v.showDetails==='boolean'?v.showDetails:d.showDetails);
    syncConfigUI();
  }
  try {
    const saved=managedWallpaper ? null : localStorage.getItem(storageKey);
    if(saved) applyVisual(JSON.parse(saved));
    else if (!managedWallpaper) {
      const previous=localStorage.getItem('stellar.visual.v2');
      const oldest=localStorage.getItem('stellar.visual.v1');
      if(previous) { applyVisual(JSON.parse(previous)); saveVisual(); }
      else if(oldest) { applyVisual({...JSON.parse(oldest),showIcons:visualDefaults.showIcons}); saveVisual(); }
    }
  } catch {}
  if (managedWallpaper && entryParams.has('props')) {
    try {
      const initial = JSON.parse(entryParams.get('props'));
      rememberNative(initial);
      window.wallpaperPropertyListener.applyUserProperties(nativeProps);
      if (initial.fps) window.wallpaperPropertyListener.applyGeneralProperties({fps:initial.fps});
    } catch {}
  }
  function updateVisual(fn) { fn(); syncConfigUI(); saveVisual(); }
  for (const [id,key,scale] of [['cScale','starScale',100],['cOffsetY','offsetY',100],['cParticles','particleDensity',100],['cSpeed','animSpeed',100],['cFps','fpsLimit',1]])
    byId(id).addEventListener('input',e=>updateVisual(()=>{config[key]=Number(e.target.value)/scale;}));
  for(let i=0;i<slotKeys.length;i++) byId('agentSlot'+(i+1)).addEventListener('change',e=>updateVisual(()=>setAgentSlot(i,e.target.value)));
  document.querySelectorAll('#mouseSeg [data-val]').forEach(b=>b.addEventListener('click',()=>updateVisual(()=>{config.mouseMode=b.dataset.val;})));
  document.querySelectorAll('#qualSeg [data-val]').forEach(b=>b.addEventListener('click',()=>updateVisual(()=>setQuality(b.dataset.val))));
  document.querySelectorAll('#iconSeg [data-val]').forEach(b=>b.addEventListener('click',()=>updateVisual(()=>{config.showIcons=b.dataset.val==='1'; document.body.dataset.showIcons=config.showIcons?'true':'false';})));
  byId('cSummary').addEventListener('change',e=>updateVisual(()=>setSummary(e.target.checked)));
  byId('cDetails').addEventListener('change',e=>updateVisual(()=>setDetails(e.target.checked)));
  byId('btnResetCam').addEventListener('click',resetCamera);
  byId('btnResetSettings').addEventListener('click',()=>{applyVisual(visualDefaults); resetCamera();saveVisual();});
  byId('agentDetailClose').addEventListener('click', () => {
    const selected = document.querySelector('#agentSummaryRows .focused');
    clearFocus();
    if (config.showSummary) selected?.focus();
  });
  byId('agentSummaryRows').addEventListener('click', e => {
    const row = e.target.closest('[data-open]');
    if (row && !row.disabled) focusAgent(row.dataset.open);
  });
  byId('agentCard').addEventListener('pointerover', e => {
    const metric = e.target.closest('[data-part]');
    const row = metric?.closest('[data-open]');
    config.hoverPart = metric && (!row || row.dataset.open === config.focusedId) ? Number(metric.dataset.part) : 0;
  });
  byId('agentCard').addEventListener('pointerleave', () => { config.hoverPart = 0; });
  const starTags = document.getElementById('starTags');
  starTags.addEventListener('click', event => {
    const star = event.target.closest('[data-star]');
    if (star) focusAgent(star.dataset.star);
  });
  document.getElementById('quotaContextClose').addEventListener('click', () => {
    const selected = config.focusedId;
    clearFocus();
    starTags.querySelector(`[data-star="${selected}"]`)?.focus();
  });
  window.addEventListener('keydown',e=>{
    if (e.repeat || e.ctrlKey || e.altKey || e.metaKey || ['INPUT','TEXTAREA','SELECT'].includes(e.target?.tagName)) return;
    if(e.key==='Escape') { engineSlotMenus.forEach(menu => menu.close()); clearFocus(); }
  });
  syncConfigUI();
  
  function agentAtPointer(e) {
    const mx = (e.clientX / Math.max(1, window.innerWidth)) * 2 - 1;
    const my = 1 - (e.clientY / Math.max(1, window.innerHeight)) * 2;
    const aspect = window.innerWidth / Math.max(1, window.innerHeight);
    const visible = getVisibleAgents();
    const baseScale = config.starScale * (CONSTELLATION_LAYOUTS[visible.length]?.scale ?? 1);
    let hit = null, bestD = Infinity;
    for (const a of visible) {
      const dx = (mx - a.curPosX) * (aspect > 1 ? aspect * 0.5 : 0.5);
      const dy = (my - a.curPosY) * (aspect > 1 ? 0.5 : 0.5 / aspect);
      const d = Math.hypot(dx, dy);
      const hitRadius = 0.24 * baseScale * a.curScaleBoost;
      if (d < hitRadius && d < bestD) { bestD = d; hit = a; }
    }
    return hit;
  }

  let canvasOrbitHover = false;
  canvas.addEventListener('pointermove', event => {
    hoveredAgentId = config.showDetails && !config.isDragging ? agentAtPointer(event)?.id ?? null : null;
    const wasOrbitHover = canvasOrbitHover;
    canvasOrbitHover = false;
    if (config.showDetails && !config.isDragging && config.focusedId) {
      const focused = agentById(config.focusedId);
      if (focused) {
        const mx = (event.clientX / Math.max(1, window.innerWidth)) * 2 - 1;
        const my = 1 - (event.clientY / Math.max(1, window.innerHeight)) * 2;
        const visible = getVisibleAgents();
        const baseScale = config.starScale * (CONSTELLATION_LAYOUTS[visible.length]?.scale ?? 1) * focused.curScaleBoost;
        const part = window.STELLAR_EVENTS?.orbitHoverPartFromPointer(
          mx - focused.curPosX, my - focused.curPosY, baseScale,
          focused.curFiveHOrbKnown, focused.curWeeklyOrbKnown) || 0;
        if (part) {
          config.hoverPart = part;
          canvasOrbitHover = true;
        } else if (wasOrbitHover) {
          config.hoverPart = 0;
        }
      }
    } else if (wasOrbitHover) {
      config.hoverPart = 0;
    }
    canvas.style.cursor = (canvasOrbitHover || hoveredAgentId) ? 'pointer' : '';
  });
  canvas.addEventListener('pointerleave', () => {
    hoveredAgentId = null;
    if (canvasOrbitHover) config.hoverPart = 0;
    canvasOrbitHover = false;
    canvas.style.cursor = '';
  });

  const clampPitch = angle => Math.max(-1.05, Math.min(1.05, angle));
  let draggedAgent = null;
  canvas.addEventListener('pointerdown', e => {
    if (e.button !== 0 || config.isDragging) return;
    const hit = config.focusedId ? agentAtPointer(e) : null;
    draggedAgent = hit?.id === config.focusedId ? hit : null;
    config.isDragging = true; config.dragMoved = false;
    config.dragStartX = e.clientX; config.dragStartY = e.clientY;
    config.dragOriginX = e.clientX; config.dragOriginY = e.clientY;
  });
  window.addEventListener('pointermove', e => {
    config.mouseNDC[0] = (e.clientX / Math.max(1, window.innerWidth)) * 2 - 1;
    config.mouseNDC[1] = 1 - (e.clientY / Math.max(1, window.innerHeight)) * 2;
    config.mouseTargetActive = 1.0;
    if (config.isDragging && (config.dragMoved || Math.hypot(e.clientX-config.dragOriginX, e.clientY-config.dragOriginY) > 4)) {
      const dx = e.clientX - config.dragStartX, dy = e.clientY - config.dragStartY;
      config.dragMoved = true;
      if (draggedAgent) {
        draggedAgent.targetLocalRotY += dx * 0.0052;
        draggedAgent.targetLocalRotX = clampPitch(config.targetRotX + draggedAgent.targetLocalRotX + dy * 0.0052) - config.targetRotX;
      } else {
        config.targetRotY += dx * 0.0052;
        config.targetRotX = clampPitch(config.targetRotX + dy * 0.0052);
      }
      config.dragStartX = e.clientX; config.dragStartY = e.clientY;
    }
  });
  canvas.addEventListener('click', e => {
    if (!config.dragMoved) {
      const hit = agentAtPointer(e);
      if (hit) focusAgent(hit.id);
      else clearFocus();
    }
    config.dragMoved = false;
  });
  function endDrag() { config.isDragging = false; draggedAgent = null; }
  window.addEventListener('pointerup', endDrag);
  window.addEventListener('blur', endDrag);
  window.addEventListener('pointerleave', () => { config.mouseTargetActive = 0.0; });
  window.addEventListener('pointercancel', () => { endDrag(); config.mouseTargetActive = 0; });
  canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); config.paused = true; });
  canvas.addEventListener('webglcontextrestored', () => location.reload());

  renderSummaryRows();
  refreshAgentSlots();
  setInterval(() => {
    const now = Date.now();
    const maxAge = finite(settings.maxFrameAgeMs, 20000, 1000, 75000);
    const expired = document.body.dataset.demo !== 'true' && config.lastTelemetryAt &&
      (now - config.lastTelemetryAt > maxAge || now - config.lastGeneratedAt > maxAge);
    if (expired && document.body.dataset.manual !== 'true') { window.STELLAR_BRIDGE.disconnect(); return; }
    for (const a of AGENTS) {
      if (a.fiveHourResetsAt && Date.parse(a.fiveHourResetsAt) <= now) {
        const cross = window.STELLAR_EVENTS?.detectResetCrossing(a.fiveHourResetsAt, now, 'five');
        if (a._telemetrySeen) fireMotionEvent(a, 'ignite', cross);
        if (a.id === 'antigravity' && a.quotaObservedAt) {
          a.historicalFiveHourRemainingPct = a.fiveHourRemainingPct;
          a.historicalFiveHourObservedAt = a.quotaObservedAt;
        }
        a.fiveHourResetsAt = null; a.fiveHourRemainingPct = null;
      }
      if (a.weeklyResetsAt && Date.parse(a.weeklyResetsAt) <= now) {
        const cross = window.STELLAR_EVENTS?.detectResetCrossing(a.weeklyResetsAt, now, 'weekly');
        if (a._telemetrySeen) fireMotionEvent(a, 'rebirth', cross);
        if (a.id === 'antigravity' && a.quotaObservedAt) {
          a.historicalWeeklyRemainingPct = a.weeklyRemainingPct;
          a.historicalWeeklyObservedAt = a.quotaObservedAt;
        }
        a.weeklyResetsAt = null; a.weeklyRemainingPct = null;
      }
      a.fiveHourRemainingMin = a.fiveHourResetsAt ? (Date.parse(a.fiveHourResetsAt)-now)/60000 : null;
      a.weeklyRemainingHours = a.weeklyResetsAt ? (Date.parse(a.weeklyResetsAt)-now)/3600000 : null;
    }
    renderSummaryRows(); updateAgentDetail(); publishFollowData();
  }, 1000);

  // =========================================================================
  // Main Render Loop (Adaptive 1–6 Star GPU Budget)
  // =========================================================================
  const isStaticCapture = false;
  let renderedFrames = 0, lastFrameMs = 0, simTime = 16.0, autoRotatePhase = 0.0, fpsCount = 0, fpsTimer = 0;
  const lerp = (a, b, k) => a + (b - a) * k;

  function frame(now) {
    if (!isStaticCapture || renderedFrames < 1) requestAnimationFrame(frame);
    renderedFrames++;
    if (config.paused) return;

    const cw = canvas.clientWidth || window.innerWidth, ch = canvas.clientHeight || window.innerHeight;
    if (cw > 0 && ch > 0 && (cw !== lastClientW || ch !== lastClientH)) resize();

    // Low quality keeps a calmer draw budget even if the slider is high.
    const drawFps = config.quality === 'low' ? Math.min(config.fpsLimit, 30) : config.fpsLimit;
    const minDelta = drawFps > 0 ? (1000 / drawFps) : 0;
    const dtMs = now - lastFrameMs;
    if (renderedFrames > 2 && minDelta > 0 && dtMs < minDelta - 1.5) return;
    lastFrameMs = now;

    const dt = Math.min(dtMs / 1000, 0.05) || 0.016;
    if (!reducedMotion.matches) simTime += dt * config.animSpeed;
    // Scene spin uses its own rate so animSpeed only drives volume/ribbon/particle flow.
    if (!reducedMotion.matches) autoRotatePhase += dt * config.autoRotateRate;

    fpsCount++; fpsTimer += Math.max(0,dtMs/1000);
    if (fpsTimer >= 0.5) {
      document.getElementById('fpsReadout').textContent = `FPS: ${Math.round(fpsCount / fpsTimer)}`;
      fpsCount = 0; fpsTimer = 0;
    }

    const k = isStaticCapture || reducedMotion.matches ? 1.0 : (1.0 - Math.exp(-dt * 4.5));
    config.rotX = lerp(config.rotX, config.targetRotX, k);
    config.rotY = lerp(config.rotY, config.targetRotY + autoRotatePhase, k);
    const dragDeformMute = config.isDragging && config.dragMoved;
    config.mouseActive = lerp(config.mouseActive, dragDeformMute ? 0.0 : config.mouseTargetActive, k);

    const visible = getVisibleAgents();
    const nVis = visible.length;
    const preset = CONSTELLATION_LAYOUTS[nVis] || CONSTELLATION_LAYOUTS[1];
    const baseScale = config.starScale * preset.scale;
    const mouseSign = (reducedMotion.matches || dragDeformMute || config.mouseMode === 'off') ? 0.0
      : (config.mouseMode === 'attract' ? 1.0 : (config.mouseMode === 'repel' ? -1.0 : 0.0));

    // Adaptive GPU budget so 6 stars at 4K remain silky smooth
    const q = QUALITY_PRESETS[config.quality] || QUALITY_PRESETS.high;
    const starSteps = Math.max(16, Math.round(q.steps * (nVis <= 2 ? 1.0 : 0.78)));
    const starStrands = Math.max(18, Math.round(q.strands / Math.pow(Math.max(1,nVis), 0.35)));
    const starParticles = Math.max(700, Math.round((q.particles * config.particleDensity * 1.15) / Math.pow(Math.max(1,nVis), 0.38)));

    if (config.hoverPart > 0) config.curHoverPart = config.hoverPart;
    config.curHoverAmt = lerp(config.curHoverAmt, config.hoverPart > 0 ? 1.0 : 0.0, k * 1.4);
    if (config.curHoverAmt < 0.01 && config.hoverPart === 0) config.curHoverPart = 0;
    const drawerOpen = document.body.classList.contains('settings-open');
    const dataOpen = document.body.classList.contains('data-panel-open');
    const drawerShiftX = drawerOpen ? 0.14 : (dataOpen ? -0.10 : 0.0);
    const focusIdx = config.focusedId ? visible.findIndex(x => x.id === config.focusedId) : -1;
    config.targetStageAngle = focusIdx < 0 ? 0.0 : ((focusIdx - (nVis - 1) * 0.5) * -0.22);
    config.stageAngle = reducedMotion.matches ? 0 : lerp(config.stageAngle, config.targetStageAngle, k * 0.85);
    const arcLift = reducedMotion.matches ? 0 : Math.sin(Math.min(1.0, Math.abs(config.stageAngle - config.targetStageAngle) * 4.5) * 3.14159) * 0.07;

    visible.forEach((a, idx) => {
      const pt = preset.pts[idx] || [0, 0];
      let tgtX = pt[0] + drawerShiftX * 0.65, tgtY = pt[1] + config.offsetY, tgtScale = drawerOpen ? 0.92 : 1.0, tgtDim = 1.0;
      if (focusIdx >= 0) {
        // Wallpaper cluster: keep shared mass; only lift the focused member.
        if (idx === focusIdx) { tgtScale = drawerOpen || dataOpen ? 1.16 : 1.22; tgtDim = 1.18; }
        else { tgtScale = 0.86; tgtDim = 0.52; }
      } else if (a.id === hoveredAgentId || document.activeElement?.dataset.star === a.id) {
        tgtDim = 1.12;
      }
      // stageAngle is applied as view yaw while drawing — keep layout/hit centers stable.
      a.posX = tgtX; a.posY = tgtY;
      a.curPosX = lerp(a.curPosX, tgtX, k * 0.9);
      a.curPosY = lerp(a.curPosY, tgtY, k * 0.9);
      a.curScaleBoost = lerp(a.curScaleBoost, tgtScale, k * 0.9);
      a.curDim = lerp(a.curDim ?? 1.0, tgtDim, k * 0.9);
      a.localRotX = lerp(a.localRotX, a.targetLocalRotX, k);
      a.localRotY = lerp(a.localRotY, a.targetLocalRotY, k);

      const isUnknown = a.id === 'qoder' ? !a.creditQuota && a.todayCredits == null && a.sevenDayCredits == null && a.activity === 'unknown' : (a.weeklyRemainingPct === null && a.fiveHourRemainingPct === null && a.todayTotalTokens === null && a.weeklyTotalTokens === null);
      const weeklyCollapsed = (a.weeklyRemainingPct === 0);
      const fiveHDormant = (a.fiveHourRemainingPct === 0);

      const accountEnergy = a.creditQuota?.remainingPercent ?? null;
      // Zero paid credits is not evidence that all models are unavailable; keep the star alive.
      // Unknown/empty stays dimmer than a real mid-quota star (no 0.62/0.46 "semi-live" fill).
      const dormantWeekly = 0.14, dormantFiveH = 0.09;
      a.curWeekly  = lerp(a.curWeekly, a.id === 'qoder'
        ? (accountEnergy === null ? dormantWeekly : Math.max(0.08, accountEnergy / 100))
        : a.weeklyRemainingPct === null ? dormantWeekly : a.weeklyRemainingPct / 100, k);
      a.curFiveH   = lerp(a.curFiveH,   weeklyCollapsed ? 0.05 : (a.fiveHourRemainingPct === null ? dormantFiveH : (a.fiveHourRemainingPct / 100)), k);
      const tokenNorm = a.id === 'qoder' ? (a.todayCredits == null ? 0 : Math.min(1,Math.log1p(a.todayCredits)/Math.log1p(finite(settings.dailyCreditCeiling,500,1,1e9)))) : a.todayTotalTokens === null ? 0 : Math.min(1, Math.log1p(a.todayTotalTokens / 120000) / Math.log1p(finite(settings.dailyTokenCeiling, 30000000, 1000000, 1000000000000) / 120000));
      const weekTokNorm = a.id === 'qoder' ? (a.sevenDayCredits == null ? 0 : Math.min(1,Math.log1p(a.sevenDayCredits)/Math.log1p(finite(settings.weeklyCreditCeiling,3500,1,1e9)))) : a.weeklyTotalTokens === null ? 0 : Math.min(1, Math.log1p(a.weeklyTotalTokens / 800000) / Math.log1p(finite(settings.weeklyTokenCeiling, 150000000, 1000000, 1000000000000) / 800000));
      const actLook = window.STELLAR_EVENTS?.activityVisual(a.activity, a.recentRateNorm, simTime, a.phaseOffset, {
        unknown: isUnknown, collapsed: weeklyCollapsed || fiveHDormant
      }) || {rate: a.recentRateNorm ?? 0, flow: 0.35, veil: 1, dimPulse: 1};
      // Veil/corona channel follows activity; quota-driven token mass stays in weekTok / weekly size.
      a.curTokens  = lerp(a.curTokens, tokenNorm * actLook.veil, k);
      a.curWeekTokens = lerp(a.curWeekTokens, weekTokNorm, k);
      a.curRate    = lerp(a.curRate, actLook.rate, k);
      a.curUnknown = lerp(a.curUnknown, isUnknown ? 1.0 : 0.0, k);
      a.curFlowSpeed = lerp(a.curFlowSpeed, actLook.flow, k);
      a.curVeil = lerp(a.curVeil ?? 1, actLook.veil, k);
      a.curActivityDim = lerp(a.curActivityDim ?? 1, actLook.dimPulse, k);

      const fKnown = a.fiveHourRemainingMin !== null, wKnown = a.weeklyRemainingHours !== null;
      if (fKnown) a.curFiveHProg = lerp(a.curFiveHProg, Math.max(0, Math.min(0.999, 1.0 - a.fiveHourRemainingMin / 300)), k);
      if (wKnown) a.curWeeklyProg = lerp(a.curWeeklyProg, Math.max(0, Math.min(0.999, 1.0 - a.weeklyRemainingHours / 168)), k);
      a.curFiveHOrbKnown = lerp(a.curFiveHOrbKnown, fKnown ? 1.0 : 0.0, k);
      a.curWeeklyOrbKnown = lerp(a.curWeeklyOrbKnown, wKnown ? 1.0 : 0.0, k);

      if (a.igniteTimer >= 0) { a.igniteTimer += dt; if (a.igniteTimer >= 2.2) a.igniteTimer = -1; }
      if (a.rebirthTimer >= 0) { a.rebirthTimer += dt; if (a.rebirthTimer >= 3.2) a.rebirthTimer = -1; }
      if (a.dailyDissipateTimer >= 0) { a.dailyDissipateTimer += dt; if (a.dailyDissipateTimer >= 3.5) a.dailyDissipateTimer = -1; }
    });

    document.body.dataset.showIcons = config.showIcons ? 'true' : 'false';
    for (const a of AGENTS) {
      const el = emblemEls[a.id];
      if (visible.includes(a) && config.showIcons) {
        el.style.left = ((a.curPosX * 0.5 + 0.5) * 100) + '%';
        el.style.top  = ((0.5 - a.curPosY * 0.5) * 100) + '%';
        el.style.opacity = (!config.focusedId || config.focusedId === a.id) ? '0.86' : '0.28';
        el.style.transform = `translate(-50%, -50%) scale(${(0.72 + 0.28 * a.curScaleBoost).toFixed(2)})`;
      } else {
        el.style.opacity = '0';
      }
    }

    const tagHost = document.getElementById('starTags');
    if (tagHost) {
      for (const a of visible) {
        const tag = tagHost.querySelector(`[data-star="${a.id}"]`);
        if (!tag) continue;
        tag.style.left = ((a.curPosX * 0.5 + 0.5) * 100) + '%';
        tag.style.top = ((0.5 - a.curPosY * 0.5) * 100) + '%';
        const hot = hoveredAgentId === a.id || config.focusedId === a.id;
        tag.classList.toggle('is-hot', hot);
        tag.classList.toggle('is-focused', config.focusedId === a.id);

      }
    }

    // PASS 1A: Background
    gl.bindFramebuffer(gl.FRAMEBUFFER, fboScene.fbo);
    gl.viewport(0, 0, fboScene.w, fboScene.h);
    gl.disable(gl.BLEND);
    gl.useProgram(progBg);
    gl.uniform2f(uBg.uRes, fboScene.w, fboScene.h);
    gl.uniform1f(uBg.uTime, simTime);
    const quietNebula = [0.10, 0.14, 0.26];
    const lPal = visible[0]?.palette.mid ?? visible[0]?.palette.outer ?? quietNebula;
    const rPal = visible[Math.min(1, nVis - 1)]?.palette.mid ?? visible[Math.min(1, nVis - 1)]?.palette.outer ?? quietNebula;
    const bPal = nVis >= 3
      ? (visible[2]?.palette.mid ?? visible[2]?.palette.outer ?? quietNebula)
      : [ (lPal[0]+rPal[0])*0.5, (lPal[1]+rPal[1])*0.5, (lPal[2]+rPal[2])*0.5 ];
    // Wallpaper dust: multi-agent cluster keeps a soft tint; single-agent quasar wants deep black.
    const nebMul = nVis === 1 ? 0.10 : 0.55;
    const nebBotMul = nVis === 1 ? 0.06 : 0.48;
    gl.uniform3f(uBg.uNebLeft, lPal[0] * nebMul, lPal[1] * nebMul, lPal[2] * nebMul);
    gl.uniform3f(uBg.uNebRight, rPal[0] * nebMul, rPal[1] * nebMul, rPal[2] * nebMul);
    gl.uniform3f(uBg.uNebBottom, bPal[0] * nebBotMul, bPal[1] * nebBotMul, bPal[2] * nebBotMul);
    const clusterEnergy = nVis === 1
      ? 0.18
      : (nVis
        ? visible.reduce((sum, a) => sum + Math.max(a.curWeekly || 0, 0.12) * (0.65 + 0.35 * (a.curFiveH || 0)), 0) / nVis
        : 0.35);
    gl.uniform1f(uBg.uClusterEnergy, clusterEnergy);
    gl.uniform1f(uBg.uPreDither, useHalfFloatFBO ? 0.0 : 1.0);
    gl.uniform1f(uBg.uDeepSpace, nVis === 1 ? 1.0 : 0.0);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // PASS 1B: single visible agent → one quasar; 2+ agents keep the star path.
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    let maxIgnite = 0;

    if (nVis === 1) {
      const a = visible[0];
      const sScale = baseScale * a.curScaleBoost;
      const highlighted = hoveredAgentId === a.id && config.showDetails && !config.isDragging;
      const dim = (a.curDim ?? 1.0) * (a.curActivityDim ?? 1.0) * (highlighted ? 1.12 : 1);
      const igniteNorm  = a.igniteTimer >= 0 ? Math.min(1, a.igniteTimer / 2.2) : 0;
      const rebirthNorm = a.rebirthTimer >= 0 ? Math.min(1, a.rebirthTimer / 3.2) : 0;
      maxIgnite = Math.max(maxIgnite, igniteNorm > 0 ? Math.sin(igniteNorm * 3.14) : 0);
      const tStar = simTime + a.phaseOffset;

      gl.useProgram(progQuasar);
      gl.uniform2f(uQuasar.uRes, fboScene.w, fboScene.h);
      gl.uniform1f(uQuasar.uTime, tStar);
      gl.uniform1f(uQuasar.uWeekly, a.curWeekly);
      gl.uniform1f(uQuasar.uFiveH, a.curFiveH);
      gl.uniform1f(uQuasar.uTokens, a.curTokens);
      gl.uniform1f(uQuasar.uRate, a.curRate);
      gl.uniform1f(uQuasar.uFlowSpeed, a.curFlowSpeed * config.volumeFlow);
      gl.uniform1f(uQuasar.uUnknown, a.curUnknown);
      gl.uniform1f(uQuasar.uDimFactor, dim);
      gl.uniform1f(uQuasar.uIgnite, igniteNorm);
      gl.uniform1f(uQuasar.uRebirth, rebirthNorm);
      gl.uniform1f(uQuasar.uScale, sScale);
      gl.uniform3fv(uQuasar.uColCore, a.palette.core);
      gl.uniform3fv(uQuasar.uColMid, a.palette.mid);
      gl.uniform3fv(uQuasar.uColOut, a.palette.outer);
      gl.bindVertexArray(emptyVao);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }

    for (const a of visible) {
      if (nVis === 1) break;
      const sScale = baseScale * a.curScaleBoost;
      const rotX = clampPitch(config.rotX + a.localRotX);
      const stageYaw = window.STELLAR_EVENTS?.stageViewYaw(config.stageAngle) || 0;
      const rotY = config.rotY + a.localRotY + a.phaseOffset * 0.4 + stageYaw;
      const highlighted = hoveredAgentId === a.id && config.showDetails && !config.isDragging;
      const dim = (a.curDim ?? 1.0) * (a.curActivityDim ?? 1.0) * (highlighted ? 1.16 : 1);
      const isF = config.focusedId === a.id; const hPart = isF ? config.curHoverPart : 0; const hAmt = isF ? config.curHoverAmt : 0;
      const igniteNorm  = a.igniteTimer >= 0 ? Math.min(1, a.igniteTimer / 2.2) : 0;
      const rebirthNorm = a.rebirthTimer >= 0 ? Math.min(1, a.rebirthTimer / 3.2) : 0;
      const dailyNorm   = a.dailyDissipateTimer >= 0 ? Math.min(1, a.dailyDissipateTimer / 3.5) : 0;
      maxIgnite = Math.max(maxIgnite, igniteNorm > 0 ? Math.sin(igniteNorm * 3.14) : 0);
      const tStar = simTime + a.phaseOffset;

      gl.useProgram(progStar);
      gl.uniform2f(uStar.uRes, fboScene.w, fboScene.h);
      gl.uniform1f(uStar.uTime, tStar);
      gl.uniform2f(uStar.uStarOffset, a.curPosX, a.curPosY);
      gl.uniform1f(uStar.uStarScale, sScale);
      gl.uniform1f(uStar.uDimFactor, dim);
      gl.uniform1f(uStar.uWeekly, a.curWeekly);
      gl.uniform1f(uStar.uFiveH, a.curFiveH);
      gl.uniform1f(uStar.uTokens, a.curTokens);
      gl.uniform1f(uStar.uRate, a.curRate);
      gl.uniform1f(uStar.uFlowSpeed, a.curFlowSpeed * config.volumeFlow);
      gl.uniform1f(uStar.uUnknown, a.curUnknown);
      gl.uniform1f(uStar.uFiveHProg, a.curFiveHProg);
      gl.uniform1f(uStar.uWeeklyProg, a.curWeeklyProg);
      gl.uniform1f(uStar.uFiveHKnown, a.curFiveHOrbKnown);
      gl.uniform1f(uStar.uWeeklyKnown, a.curWeeklyOrbKnown); gl.uniform1i(uStar.uHoverPart, hPart); gl.uniform1f(uStar.uHoverAmt, hAmt); gl.uniform1f(uStar.uPrismatic, a.id === 'antigravity' ? 1.0 : 0.0);
      gl.uniform1f(uStar.uIgnite, igniteNorm);
      gl.uniform1f(uStar.uRebirth, rebirthNorm);
      gl.uniform2f(uStar.uRot, rotX, rotY);
      gl.uniform2f(uStar.uMouse, config.mouseNDC[0], config.mouseNDC[1]);
      gl.uniform1f(uStar.uMouseActive, config.mouseActive);
      gl.uniform1f(uStar.uMouseSign, mouseSign);
      gl.uniform3fv(uStar.uColCore, a.palette.core);
      gl.uniform3fv(uStar.uColMid, a.palette.mid);
      gl.uniform3fv(uStar.uColOut, a.palette.outer);
      gl.uniform1i(uStar.uSteps, starSteps);
      gl.bindVertexArray(emptyVao);
      gl.drawArrays(gl.TRIANGLES, 0, 3);

      gl.useProgram(progRib);
      gl.uniform2f(uRib.uRes, fboScene.w, fboScene.h);
      gl.uniform1f(uRib.uTime, tStar);
      gl.uniform2f(uRib.uStarOffset, a.curPosX, a.curPosY);
      gl.uniform1f(uRib.uStarScale, sScale);
      gl.uniform1f(uRib.uDimFactor, dim);
      gl.uniform1f(uRib.uWeekly, a.curWeekly);
      gl.uniform1f(uRib.uFiveH, a.curFiveH);
      gl.uniform1f(uRib.uFlowSpeed, a.curFlowSpeed * config.ribbonFlow);
      gl.uniform1f(uRib.uUnknown, a.curUnknown); gl.uniform1i(uRib.uHoverPart, hPart); gl.uniform1f(uRib.uHoverAmt, hAmt);
      gl.uniform1f(uRib.uIgnite, igniteNorm);
      gl.uniform1f(uRib.uRebirth, rebirthNorm);
      gl.uniform2f(uRib.uRot, rotX, rotY);
      gl.uniform2f(uRib.uMouse, config.mouseNDC[0], config.mouseNDC[1]);
      gl.uniform1f(uRib.uMouseActive, config.mouseActive);
      gl.uniform1f(uRib.uMouseSign, mouseSign);
      gl.uniform3fv(uRib.uColCore, a.palette.core);
      gl.uniform3fv(uRib.uColMid, a.palette.mid);
      gl.uniform3fv(uRib.uColOut, a.palette.outer);
      gl.bindVertexArray(ribVao);
      gl.drawArrays(gl.TRIANGLES, 0, starStrands * VERTS_PER_STRAND);

      gl.useProgram(progPart);
      gl.uniform2f(uPart.uRes, fboScene.w, fboScene.h);
      gl.uniform1f(uPart.uTime, tStar);
      gl.uniform2f(uPart.uStarOffset, a.curPosX, a.curPosY);
      gl.uniform1f(uPart.uStarScale, sScale);
      gl.uniform1f(uPart.uDimFactor, dim);
      gl.uniform1f(uPart.uWeekly, a.curWeekly);
      gl.uniform1f(uPart.uFiveH, a.curFiveH);
      gl.uniform1f(uPart.uTokens, a.curTokens);
      gl.uniform1f(uPart.uWeekTokens, a.curWeekTokens);
      gl.uniform1f(uPart.uRate, a.curRate);
      gl.uniform1f(uPart.uFlowSpeed, a.curFlowSpeed * config.particleFlow);
      gl.uniform1f(uPart.uUnknown, a.curUnknown); gl.uniform1i(uPart.uHoverPart, hPart); gl.uniform1f(uPart.uHoverAmt, hAmt);
      gl.uniform1f(uPart.uDailyDissipate, dailyNorm);
      gl.uniform2f(uPart.uRot, rotX, rotY);
      gl.uniform2f(uPart.uMouse, config.mouseNDC[0], config.mouseNDC[1]);
      gl.uniform1f(uPart.uMouseActive, config.mouseActive);
      gl.uniform1f(uPart.uMouseSign, mouseSign);
      gl.uniform1f(uPart.uDpr, renderDpr);
      gl.uniform3fv(uPart.uColCore, a.palette.core);
      gl.uniform3fv(uPart.uColMid, a.palette.mid);
      gl.uniform3fv(uPart.uColOut, a.palette.outer);
      gl.bindVertexArray(partVao);
      gl.drawArrays(gl.POINTS, 0, starParticles);
    }

    // PASS 4, 5, 6: Shared Optical Bloom + ACES Composite
    gl.disable(gl.BLEND);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fboBloomA.fbo);
    gl.viewport(0, 0, fboBloomA.w, fboBloomA.h);
    gl.useProgram(progBright);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, fboScene.tex);
    gl.uniform1i(uBright.uTex, 0);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    gl.useProgram(progBlur);
    gl.uniform1i(uBlur.uTex, 0);
    for (let i = 0; i < 2; i++) {
      const spread = (i === 0) ? 1.0 : 2.3;
      gl.bindFramebuffer(gl.FRAMEBUFFER, fboBloomB.fbo);
      gl.bindTexture(gl.TEXTURE_2D, fboBloomA.tex);
      gl.uniform2f(uBlur.uDir, spread / fboBloomA.w, 0.0);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.bindFramebuffer(gl.FRAMEBUFFER, fboBloomA.fbo);
      gl.bindTexture(gl.TEXTURE_2D, fboBloomB.tex);
      gl.uniform2f(uBlur.uDir, 0.0, spread / fboBloomA.h);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
    }

    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.viewport(0, 0, renderW, renderH);
    gl.useProgram(progComp);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, fboScene.tex);
    gl.uniform1i(uComp.uScene, 0);
    gl.activeTexture(gl.TEXTURE1);
    gl.bindTexture(gl.TEXTURE_2D, fboBloomA.tex);
    gl.uniform1i(uComp.uBloom, 1);
    gl.uniform1f(uComp.uBloomStrength, (nVis === 1 ? 0.14 : 0.40) + 0.18 * maxIgnite);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  // Data control panel: preview-only manual overrides, separate from visual drawer.
  dataPanel = window.STELLAR_DATA_PANEL?.initDataPanel(window.STELLAR_BRIDGE);

  requestAnimationFrame(frame);
})();
