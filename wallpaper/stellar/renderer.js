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
  // Staggered Constellation Presets (Astronomical Balance + Negative Space)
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
      curDim: 1.0,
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
      clockFiveTimer:-1, clockWeekTimer:-1, clockStreams:new Float32Array(36),
      _telemetrySeen: false, _eventGuard: null, curVeil: 1.0, curActivityDim: 1.0,
      shape: cfg.shape, angle: cfg.angle, flowTime: 0,
      phaseOffset: cfg.phaseOffset
    };
  }

  // Shape and inclination follow provider identity even when slots are reordered.
  const AGENTS = [
    createAgentStar({
      id: 'codex', shape: 0, angle: -.49, name: 'Codex', dotHex: '#52e5ff', launchCmdHint: 'codex',
      palette: { core: [0.86, 0.98, 1.00], mid: [0.14, 0.74, 1.00], outer: [0.04, 0.24, 0.72] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 0.0
    }),
    createAgentStar({
      id: 'claude', shape: 1, angle: .31, name: 'Claude Code', shortName: 'Claude', dotHex: '#ffb85c', launchCmdHint: 'claude',
      palette: { core: [1.00, 0.95, 0.82], mid: [1.00, 0.44, 0.13], outer: [0.68, 0.20, 0.05] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 2.3
    }),
    createAgentStar({
      id: 'antigravity', shape: 2, angle: -.31, name: 'Antigravity', shortName: 'Antigravity', dotHex: '#a7a4ff', launchCmdHint: 'agy',
      palette: { core: [0.89, 0.92, 1.00], mid: [0.42, 0.48, 1.00], outer: [0.27, 0.08, 0.72] },
      weekly: null, fiveH: null, tokens: null, rate: null, fiveHRem: null, weeklyRem: null, activity: 'unknown', phaseOffset: 4.6
    }),
    createAgentStar({
      id: 'qoder', shape: 3, angle: .53, name: 'Qoder', dotHex: '#65e9b8', launchCmdHint: 'qoder',
      palette: { core: [0.88,1.0,0.90], mid: [0.12,0.86,0.57], outer: [0.015,0.28,0.31] },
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

  let lastFocusSlotOrder = '';
  const leavingStars = new Map();
  const layoutMotionSeconds = .82;
  function getVisibleAgents() {
    return config.agentSlots.map(agentById).filter(Boolean);
  }

  // =========================================================================
  // Backend Bridge & Launch Contract (window.STELLAR_BRIDGE)
  // =========================================================================
  // Full normalized snapshots replace, never merge, telemetry. No fake quota recovery.
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  let dataPanel, latestFollowFrame, followSlots;
  let recentUsage, recentReader, recentFrameValid = false;
  function invalidateRecent() {
    recentFrameValid = false;
    recentUsage?.sync(null,null);
  }
  function syncRecent() {
    const a = agentById(config.focusedId);
    const active = a && recentReader && recentFrameValid && document.body.dataset.autoConnect === 'true' &&
      document.body.dataset.live === 'true' && !config.paused && !document.hidden &&
      Date.now() - config.lastGeneratedAt <= finite(settings.maxFrameAgeMs,20000,1000,75000);
    recentUsage?.sync(active ? a.id : null, active ? a.recentContext : null);
  }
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
    const clock=events.clockResetEventKind(key);
    if(clock===5) a.clockFiveTimer=0;
    if(clock===6) a.clockWeekTimer=0;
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
      a.creditUsageIncomplete = src.creditUsageIncomplete === true;
      a.agyCachesFailed = src.agyCachesFailed === true;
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
      a.recentContext = src.recentContext ?? null;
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
    renderAgentUi(); publishFollowData();
    return true;
  }

  // Native properties own the persistent wallpaper settings. Browser preview preferences are separate.
  const entryParams = new URLSearchParams(location.hash.slice(1));
  let managedWallpaper = location.protocol === 'file:' || entryParams.get('we') === '1';
  document.body.dataset.wallpaperEngine = String(managedWallpaper);
  document.body.dataset.autoConnect = String(location.protocol !== 'file:');
  const nativeKeys = ['connectlocalhost','showhoststatus','starscale','offsety','particledensity','animspeed',
    'mousemode','quality','showicons','showdetails',...slotKeys,'visiblecount'];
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
    setRecentReader(read) { recentReader = read; },
    invalidateRecent,
    setConnectionBadge(mode, message) {
      if (mode) invalidateRecent();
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

    dismissAgentDetails() { clearFocus(); },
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
          activity:a.activity, todayTotalTokens:a.todayTotalTokens, todayTokenScope:a.todayTokenScope, weeklyRemainingPct:a.weeklyRemainingPct,
          fiveHourRemainingPct:a.fiveHourRemainingPct,
          weeklyRemainingHours:a.weeklyRemainingHours == null ? null : (a.weeklyRemainingHours < 1 && a.weeklyRemainingHours > 0 ? Math.round(a.weeklyRemainingHours * 10) / 10 : Math.round(a.weeklyRemainingHours)),
          fiveHourResetsAt:a.fiveHourResetsAt, weeklyResetsAt:a.weeklyResetsAt,
          fiveHourRemainingHours:a.fiveHourRemainingMin == null ? null : Math.round((a.fiveHourRemainingMin / 60) * 10) / 10,
          qoderEdition:a.qoderEdition, todayCredits:a.todayCredits, creditQuota:a.creditQuota
        }]))
      };
    },
    getDemoSnapshot() {
      const nowMs = Date.now();
      return window.STELLAR_DEMO_DATA?.buildInstanceDemoSnapshot(nowMs, phase =>
        window.STELLAR_EVENTS.demoResetTimes(nowMs, phase)) || null;
    },
    applyManualSnapshot(snap) {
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
      if (!adapted || Date.parse(frame.generatedAt) < Date.parse(latestFollowFrame?.generatedAt)) {
        invalidateRecent();
        return false;
      }
      latestFollowFrame = frame;
      if (document.body.dataset.manual === 'true') return false;
      if (document.body.dataset.live !== 'true') {
        config.lastGeneratedAt = -Infinity;
        for (const a of AGENTS) { a._telemetrySeen = false; a._eventGuard = null; }
      }
      window.STELLAR_BRIDGE.setConnectionBadge(null);
      recentFrameValid = true;
      return applyBackendSnapshot(adapted);
    },
    disconnect() {
      invalidateRecent();
      latestFollowFrame = null;
      // Keep the manual preview, but never restore a disconnected Host frame on exit.
      if (document.body.dataset.manual === 'true') return;
      // Already on the labeled instance demo — avoid clearing/refilling on every poll tick.
      if (document.body.dataset.demo === 'true' && config.lastTelemetryAt) return;
      config.lastTelemetryAt = 0;
      config.lastGeneratedAt = -Infinity;
      for (const a of AGENTS) Object.assign(a, {creditUsageIncomplete:false, agyCachesFailed:false, weeklyRemainingPct:null, fiveHourRemainingPct:null, quotaAccountVerified:null, quotaPlan:null, quotaSource:null, quotaObservedAt:null, quotaFailure:null, historicalWeeklyRemainingPct:null, historicalFiveHourRemainingPct:null, historicalQuotaObservedAt:null, historicalWeeklyObservedAt:null, historicalFiveHourObservedAt:null, creditQuota:null, historicalCreditQuota:null, historicalCreditSource:null, creditQuotaStatus:null, creditQuotaObservedAt:null, weeklyTotalTokens:null, todayCredits:null, sevenDayCredits:null, yesterdayCredits:null, monthToDateCredits:null, yearToDateCredits:null, todayNonBillableCredits:null, sevenDayNonBillableCredits:null,
        todayTotalTokens:null, todayTokenScope:null, yesterdayTokens:null, monthToDateTokens:null, yearToDateTokens:null, accountRecentSevenTokens:null, accountLastReportedDate:null, recentRateNorm:null, activity:'unknown', fiveHourResetsAt:null,
        weeklyResetsAt:null, fiveHourRemainingMin:null, weeklyRemainingHours:null, _telemetrySeen:false, _eventGuard:null});
      renderAgentUi();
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
      if (props.connectlocalhost) {
        document.body.dataset.autoConnect = String(val('connectlocalhost') === true);
        if (!val('connectlocalhost')) invalidateRecent();
      }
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
      if (props.showdetails) setDetails(val('showdetails') === true);
      syncConfigUI();
    },
    applyGeneralProperties(props) {
      beginNativeUpdate({});
      if (props.fps) { config.fpsLimit = finite(Number(props.fps.value),45,1,60); nativeProps.fps={value:config.fpsLimit}; }
      syncConfigUI();
    },
    setPaused(isPaused) { config.paused = Boolean(isPaused); resetRenderClock(); syncRecent(); }
  };

  const GLSL_COMMON = `
  float hash21(vec2 p) {
    vec3 q = fract(p.xyx * vec3(.1031,.1030,.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
  }
  float noise2(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f*f*(3.-2.*f);
    return mix(mix(hash21(i),hash21(i+vec2(1,0)),f.x),
               mix(hash21(i+vec2(0,1)),hash21(i+1.),f.x),f.y);
  }
  float clouds(vec2 p) {
    float sum = 0., weight = .52;
    for(int i=0; i<6; i++) {
      sum += (noise2(p)-.5)*weight;
      p = mat2(1.64,1.23,-1.23,1.64)*p + 13.17;
      weight *= .53;
    }
    return sum;
  }
  float nebulaRadius(float weekly) { return .087+.091*sqrt(weekly); }
  float diskHeight(float pitch) { return .61+.19*pitch; }
  float spiralAngle(float r,float t,float yaw) {
    return yaw+.155*t-3.65*log(.18+r)+.14*sin(5.*r-.92*t);
  }
  float shellReach(float t) { return 1.+.12*sin(1.85*t); }
  float wingAngle(float yaw,float t) { return .13+.11*sin(yaw)+.064*sin(1.28*t); }
  float wingHeight(float x,float t,float pitch) {
    return (.39+.06*pitch)*(.77+.23*smoothstep(.0,.48,x))*(1.+.11*sin(1.72*t-3.25*x));
  }
  float ringRadius(float a,float yaw,float t) {
    return .65+.084*sin(2.*a+yaw+.36*t)+.034*sin(4.*a-1.14*t);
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
  uniform vec3 uViewCam;
  uniform float uDustPhase;
  uniform vec3 uNebLeft;
  uniform vec3 uNebRight;
  uniform vec3 uNebBottom;
  uniform float uClusterEnergy;
  uniform float uPreDither;
  ${GLSL_COMMON}
  void main() {
    vec2 uv = (gl_FragCoord.xy - 0.5 * uRes) / min(uRes.x, uRes.y);
    uv = uv/(1.+.19*uViewCam.z) + uViewCam.xy;
    // Distant band, dark lanes and a sparse foreground at different depths.
    vec2 sky = uv * vec2(.94,1.) + vec2(0.,-.31*uv.x);
    float dust = clouds(sky*vec2(4.,8.) + vec2(8.,uDustPhase*.003));
    float rift = clouds(sky*vec2(16.,24.) + dust*.9);
    float d = sky.y + .04*sin(sky.x*7.) + dust*.28;
    float extinction = 1.-.88*exp(-abs(d+.055+rift*.14)*34.);
    float band = exp(-abs(d)*6.)*extinction*clamp(.43+dust+rift*1.4,0.,1.);
    vec3 tint = mix(uNebLeft,uNebRight,smoothstep(-.65,.7,uv.x));
    vec3 col = vec3(.0016,.003,.008) + vec3(.003,.005,.011)*exp(-length(uv));
    vec3 gas = mix(vec3(.016,.041,.097),vec3(.092,.046,.083),smoothstep(-.3,.6,sky.x+rift));
    col += (gas + .012*(tint+uNebBottom))*band*(.40+.27*uClusterEnergy);
    col *= 1.-.60*uViewCam.z*smoothstep(.0,.34,vUv.x-.42);
    float px = 1./min(uRes.x,uRes.y);
    for(int layer=0;layer<3;layer++) {
      float scale = layer==0 ? 27. : layer==1 ? 88. : 220.;
      vec2 v = uv*scale + float(layer)*uViewCam.xy*4.;
      vec2 id = floor(v);
      float seed = hash21(id+scale);
      if(seed < (layer==0 ? .022 : layer==1 ? .034 : .012+band*.16)) {
        vec2 q = (fract(v)-.16-.68*vec2(hash21(id+1.),hash21(id+5.)))/scale;
        float r = length(q)/max(.00075,px);
        float glint = .87+.13*sin(uTime*.65+seed*237.);
        float light = layer==0 ? 1.2*exp(-r*r*1.3)+.065*exp(-r*.48)
                    : layer==1 ? .24*exp(-r*r*2.1) : .09*exp(-r*r*3.);
        col += mix(vec3(.52,.72,1.),vec3(1.,.8,.56),hash21(id+7.))*light*glint;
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
  uniform float uShape;
  uniform float uIgnite;
  uniform float uRebirth;
  uniform vec2 uRot;
  uniform vec3 uColCore;
  uniform vec3 uColMid;
  uniform vec3 uColOut;

  ${GLSL_COMMON}

  // Each ring has one data point; tracks are drawn by the shared atlas overlay.
  uniform vec4 uResetPlane;
  uniform vec3 uClockPoints[12];
  uniform vec4 uClockEnds;
  uniform vec2 uClockFlash;



  vec3 clockFusion(vec2 uv,vec2 where,float age,bool weekly) {
    // age is driven only by a deduplicated real reset event. A stamp becomes
    // unknown on expiry; the residual glow is not another running clock.
    if(age<=0. || age>=1.) return vec3(0.);
    float pixel=1./max(min(uRes.x,uRes.y)*uStarScale,1.);
    float d=length(uv-where)/pixel;
    float spread=(weekly?8.:5.)*(1.+1.5*age);
    float pulse=sin(3.14159*age)*(1.-age);
    return mix(uColMid,uColCore,.55+float(weekly)*.15) *
      exp(-d*d/(spread*spread))*pulse*.85*uDimFactor;
  }

  // Advect two scales of density in each provider's own flow coordinates.
  // Gas and particles share the projected axes, never the reset clock phase.
  vec3 nebula(vec2 uv) {
    float power = uShape > 2.5 ? .24+.73*sqrt(uWeekly)
                 : mix(.19,1.,sqrt(uFiveH)) * mix(.42,1.,smoothstep(0.,.28,uWeekly));
    float radius = nebulaRadius(uWeekly);
    vec2 p = vec2(dot(uv,vec2(uResetPlane.x,-uResetPlane.y)),
                  dot(uv,uResetPlane.yx))/radius;
    // uStarOffset already includes the same pointer displacement as the DOM
    // emblem, projected orbit planes and hit testing. The nucleus stays at p=0.
    float t = uTime*uFlowSpeed;
    float yaw = uRot.y;
    float pitch = sin(uRot.x);
    vec2 q = p / vec2(1., diskHeight(pitch));
    float r = length(q);
    float a = atan(q.y,q.x+.00001);
    float f, g, ridge, haze, current;
    vec2 gas;
    if (uShape < .5) {
      // Slow spiral density wave. The inner material overtakes the arm;
      // two independent, bounded flows avoid winding the texture into aliasing.
      float armPhase = a - spiralAngle(r,t,yaw);
      gas = rot2(yaw+.53*t+.86*r)*q;
      f = clouds(gas*3.1);
      g = clouds(rot2(yaw+.32*t-1.3*r)*q*9.7+f*1.5);
      float arm = abs(sin(armPhase+.58*f)+.15*g);
      ridge = exp(-arm*5.)+.28*exp(-abs(arm-.41)*16.);
      current = .5+.5*cos(3.*(a-yaw)+3.9*r-1.95*t+f*3.);
      haze = exp(-r*2.15)*(.23+ridge*(1.8+1.23*current))
           * (1.-smoothstep(.88,1.45,r));
    } else if (uShape < 1.5) {
      // Ejecta move out along persistent rays. Two soft fronts overlap:
      // the next shell is already forming when the previous one dissolves.
      q.y *= .78;
      r = length(q);
      vec2 dir = q/max(.025,r);
      float rays = clouds(rot2(yaw*.32)*dir*6.1 + .1*sin(t));
      float reach = shellReach(t) + .58*rays;
      float depth = r / max(.48,reach);
      gas = dir*(2.6+depth*1.5) - vec2(.24,.39)*t;
      f = clouds(gas*1.25);
      g = clouds(dir*11.+vec2(1.,-.67)*(depth*6.-t*1.64)+f);
      float front = depth-.065*f-.035*g;
      ridge = exp(-abs(front-.63)*19.)+.54*exp(-abs(front-.43)*26.);
      current = pow(.5+.5*cos(16.*front-3.65*t+2.*rays),3.);
      haze = (.15+ridge+.54*current+.8*max(0.,rays))*exp(-r*1.72)
           * (1.-smoothstep(.69,1.16,depth)) * max(.14,.84+3.*rays);
    } else if (uShape < 2.5) {
      // Opposite sides of a figure eight. A crest leaves the waist on
      // the upper rim, rounds the tip and folds back below the central jet.
      vec2 wing = rot2(wingAngle(yaw,t))*p;
      float side = wing.x<0. ? -1. : 1.;
      vec2 lobe = vec2(abs(wing.x)-.55,wing.y*side);
      lobe.y /= wingHeight(abs(wing.x),t,pitch);
      vec2 stream = vec2(lobe.x/.55,lobe.y);
      float dist = length(stream);
      gas = rot2(.92*t)*stream;
      f = clouds(gas*1.74+side*7.);
      g = clouds(rot2(1.37*t)*stream*4.2+f);
      float edge = dist-1.+.17*f+.065*g;
      float path = atan(stream.y,stream.x+.00001);
      current = .5+.5*cos(2.*path-2.35*t+side+f*2.);
      ridge = exp(-abs(edge)*9.)+.55*exp(-abs(edge+.33)*12.);
      haze = (.12+ridge*(.42+.51*current))*(.61+.39*exp(-abs(wing.x)))
           * (1.-smoothstep(.08,.64,edge));
      haze += .17*exp(-abs(wing.y)*15.-abs(wing.x)*1.25);
    } else {
      // Two speeds within a hollow torus. Material slides past the
      // slowly flexing rim without dragging the aperture round with it.
      q.y *= .92;
      r = length(q);
      a = atan(q.y,q.x+.00001);
      float edge = r-ringRadius(a,yaw,t);
      gas = rot2(-t*.64-yaw)*q;
      f = clouds(gas*3.4);
      g = clouds(rot2(-t*.93-yaw)*q*8.7+f*1.8);
      edge -= .125*f+.055*g;
      ridge = exp(-abs(edge)*23.)+.62*exp(-abs(edge+.13)*34.);
      current = .5+.5*cos(3.*(a+yaw)+2.18*t+f*2.+edge*6.);
      haze = (.085+ridge)*exp(-abs(edge)*2.7)*(.49+.68*current)
           * smoothstep(.19,.41,r);
    }
    float knots = max(0.,.57+f*1.26+g*1.55);
    float light = max(0.,haze)*(.18+knots*knots*(.81+.27*noise2(gas*93.)));
    vec3 color = mix(uColOut,uColMid,clamp(.31+g+ridge*.38+.19*current,0.,1.));
    color = mix(color,uColCore,clamp(light*.68,0.,.74));
    vec3 cloud = color*light*(.71+.29*uTokens);

    float d = length(p);
    vec2 ray = abs(rot2(.09)*p);
    float spikes = exp(-min(ray.x,ray.y)*172.)*exp(-d*4.);
    float nucleus = 2.6*exp(-d*39.)+.41*spikes+.29*exp(-d*8.);
    vec3 core = uColCore*nucleus + uColMid*.15*exp(-d*3.8);
    vec3 col = cloud*(.85+.15*uRate) + core*(uShape>2.5 ? .032 : .90);
    float hover = uHoverPart==1 || uHoverPart==2 ? 1.+uHoverAmt*.42 : 1.;
    col = mix(col*power, (cloud*.19+core*.018)*vec3(.66,.77,.85),uUnknown);
    return col*uDimFactor*hover*(1.-smoothstep(1.32,1.68,d));
  }

  void main() {
    float aspect = uRes.x / uRes.y;
    vec2 ndc = (gl_FragCoord.xy / uRes) * 2.0 - 1.0;
    vec2 localNdc = (ndc - uStarOffset) / max(uStarScale, 0.18);
    vec2 uv = (aspect > 1.0) ? vec2(localNdc.x * aspect * 0.5, localNdc.y * 0.5)
                             : vec2(localNdc.x * 0.5, (localNdc.y / aspect) * 0.5);

    float distCenter = length(uv);
    if (distCenter > 0.32) discard;

    vec3 col = distCenter < .30 ? nebula(uv) : vec3(0.);

    // Only the event detector can trigger a transient front.
    float age = max(uIgnite, uRebirth);
    if (age > 0.) {
      float wave = (distCenter - (.015 + age*.24))*34.;
      col += mix(uColMid,uColCore,.4)*exp(-wave*wave)*(.15+.16*uRebirth)
           * sin(age*3.14159)*(1.-age)*uDimFactor;
    }

    if(uFiveHKnown>.001) col += clockFusion(uv,uClockEnds.xy,uClockFlash.x,false);
    if(uWeeklyKnown>.001) col += clockFusion(uv,uClockEnds.zw,uClockFlash.y,true);
    fragColor = vec4(col, 1.0);
  }`;

  const PARTICLE_VS = `#version 300 es
  precision highp float; precision highp int;
  layout(location = 0) in vec4 aSeed;
  uniform vec2 uRes; uniform float uTime; uniform vec2 uStarOffset; uniform float uStarScale; uniform float uDimFactor;
  uniform float uWeekly; uniform float uFiveH; uniform float uTokens; uniform float uWeekTokens; uniform float uRate; uniform float uFlowSpeed; uniform float uDailyDissipate;
  uniform int uHoverPart; uniform float uHoverAmt;
  uniform vec2 uRot; uniform vec2 uMouse; uniform float uMouseActive; uniform float uMouseSign; uniform float uDpr;
  uniform vec2 uPlane;
  uniform float uShape;
  out float vAlpha; out float vTemp; out float vBokeh; out vec2 vDrift;
  ${GLSL_COMMON}
  void main() {
    float a0 = aSeed.x, a1 = aSeed.y, rSeed = aSeed.z, kind = aSeed.w;
    float t = uTime * uFlowSpeed;
    float yaw = uRot.y, pitch = sin(uRot.x);
    bool isJet = kind >= .78;
    bool daily = kind < .40;
    // Preserve daily / seven-day mass and reserve the brightest moving
    // knots for observed activity. No rate enters a trajectory's phase.
    float amount = daily ? uTokens : uWeekTokens;
    float fade = 1.;
    if (daily && uDailyDissipate>0.) {
      fade = 1.-smoothstep(.15,.95,uDailyDissipate);
      amount = max(amount,.65*fade);
    }
    float threshold = fract(kind*31.17);
    float vis = isJet ? uRate*smoothstep(.02,.25,uWeekly)
      : step(.00001,amount)*smoothstep(threshold-.14,threshold+.08,amount)*fade;
    float depth = cos(a0);
    float spread = (daily ? .14 : .28)*depth;
    float lane = (daily ? -.08 : .12)+spread;
    float speed = .84+.32*fract(a1*2.9);
    vec2 q, tangent;
    float h = diskHeight(pitch);
    if (uShape < .5) {
      // An inward logarithmic streamline follows the tangent of an arm.
      float life = fract(rSeed+t*.115*speed);
      float r = 1.31-1.18*life+lane*.4;
      float phi = spiralAngle(r,t,yaw)+step(3.14159,a1)*3.14159+spread*2.;
      q = r*vec2(cos(phi),sin(phi)*h);
      tangent = vec2(-sin(phi),cos(phi)*h)-.28*q;
      vis *= sin(life*3.14159);
    } else if (uShape < 1.5) {
      float life = fract(rSeed+t*.225*speed);
      float phi = a1+yaw*.32+.043*sin(2.*t+a1*7.);
      float r = (.09+life*(1.02+lane))*shellReach(t);
      q = r*vec2(cos(phi),sin(phi)*h/.78);
      tangent = q;
      vis *= sin(life*3.14159);
    } else if (uShape < 2.5) {
      float phi = a1+t*(1.05+.24*rSeed);
      float side = rSeed<.5 ? -1. : 1.;
      float x = .55+.55*cos(phi)*(1.+lane);
      float y = sin(phi)*wingHeight(abs(x),t,pitch)*(1.+lane);
      mat2 bend = rot2(-wingAngle(yaw,t));
      q = bend*vec2(x,y)*side;
      tangent = bend*vec2(-.55*sin(phi),wingHeight(abs(x),t,pitch)*cos(phi))*side;
    } else {
      float phi = a1-yaw-t*(.98-.38*rSeed);
      float r = ringRadius(phi,yaw,t)+.64*lane;
      q = r*vec2(cos(phi),sin(phi)*h/.92);
      tangent = vec2(sin(phi),-cos(phi)*h/.92);
    }
    float z = depth*.26+sin(t+a1)*.08;
    float camZ = 5.5-z;
    float radius = nebulaRadius(uWeekly)*(daily ? 1.+uDailyDissipate : 1.);
    q.y += z*.29;
    mat2 project = mat2(uPlane.x,-uPlane.y,uPlane.y,uPlane.x);
    vec2 uv = project*q*radius*(5.5/camZ);
    vec2 ndc = uv*2.*min(uRes.x,uRes.y)/uRes*uStarScale+uStarOffset;
    vTemp = isJet ? .94 : (daily ? .69 : .34)+.24*depth;
    if (uMouseActive > 0.01 && abs(uMouseSign) > 0.1) {
      // Keep local particle shear, but subtract the displacement at the
      // shared center so the whole particle system does not translate twice.
      vec2 toM = uMouse - ndc, toCenter = uMouse - uStarOffset;
      float pull = exp(-length(toM)*3.8)*.11*uMouseActive;
      float centerPull = exp(-length(toCenter)*3.8)*.11*uMouseActive;
      ndc += (toM*.65*uMouseSign + vec2(-toM.y,toM.x)*.55)*pull
           - (toCenter*.65*uMouseSign + vec2(-toCenter.y,toCenter.x)*.55)*centerPull;
    }
    gl_Position = vec4(ndc, 0.0, 1.0);
    float dof = abs(z)*1.8;
    vBokeh = dof;
    float inHi = (uHoverPart == 3) ? uHoverAmt : 0.0; float outHi = (uHoverPart == 4) ? uHoverAmt : 0.0;
    float sizeHi = isJet ? 1.0 : (kind < 0.40 ? (1.0 + 0.36 * inHi) : (1.0 + 0.36 * outHi));
    float bright = pow(fract(a0*7.3),5.);
    // Only the near, bright grains elongate along the local tangent.
    float streak = smoothstep(.35,.99,bright)*smoothstep(-.18,.26,z);
    vDrift = vec2(1.,-1.)*(project*normalize(tangent))*streak;
    gl_PointSize = clamp((1.24+bright*2.5+streak*2.+dof*.45)*sizeHi*(.72+.37*uStarScale)*uDpr,1.,8.);
    float ringBoost = isJet ? (uShape>2.5 ? .85 : .22+.68*uFiveH)
      : (daily ? .66+.85*inHi-.42*outHi : .49+.90*outHi-.42*inHi);
    float twinkle = .79+.21*sin(uTime*(.65+rSeed*.84)+a1*12.);
    vAlpha = vis*twinkle*(.53+1.02*bright)*(.81+z)*ringBoost*uDimFactor;
  }`;

  const PARTICLE_FS = `#version 300 es
  precision highp float; precision highp int;
  in float vAlpha; in float vTemp; in float vBokeh; in vec2 vDrift; out vec4 fragColor;
  uniform float uUnknown; uniform vec3 uColCore; uniform vec3 uColMid; uniform vec3 uColOut;
  void main() {
    vec2 c = gl_PointCoord - 0.5; float r2 = dot(c, c);
    if (r2 > 0.25) discard;
    vec3 cCore = mix(uColCore, vec3(0.62, 0.68, 0.78), uUnknown * 0.55);
    vec3 cMid  = mix(uColMid,  vec3(0.28, 0.34, 0.44), uUnknown * 0.58);
    vec3 cOut  = mix(uColOut,  vec3(0.10, 0.13, 0.20), uUnknown * 0.62);
    vec3 col = mix(mix(cOut, cMid, clamp(vTemp * 1.25, 0.0, 1.0)), cCore, smoothstep(0.52, 1.0, vTemp) * 0.78);
    float along = dot(c,vDrift);
    float falloff = r2*mix(20.,12.,vBokeh) + (r2*dot(vDrift,vDrift)-along*along)*58.;
    float a = exp(-falloff+along*2.) * vAlpha * .52;
    fragColor = vec4(col * a, a);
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

  let progBg, progStar, progPart, progBright, progBlur, progComp;
  try {
    progBg = link(FULLSCREEN_VS, BG_FS); progStar = link(FULLSCREEN_VS, STAR_FS);
    progPart = link(PARTICLE_VS, PARTICLE_FS);
    progBright = link(FULLSCREEN_VS, BRIGHT_FS); progBlur = link(FULLSCREEN_VS, BLUR_FS); progComp = link(FULLSCREEN_VS, COMPOSITE_FS);
  } catch (err) {
    document.getElementById('fallbackMsg').textContent = '着色器初始化异常：' + err.message;
    document.getElementById('fallbackNotice').style.display = 'flex';
    return;
  }

  const getU = (p, ns) => Object.fromEntries(ns.map(n => [n, gl.getUniformLocation(p, n)]));
  const uBg = getU(progBg, ['uRes','uTime','uViewCam','uDustPhase','uNebLeft','uNebRight','uNebBottom','uClusterEnergy','uPreDither']);
  const uStar = getU(progStar, ['uRes','uTime','uStarOffset','uStarScale','uDimFactor','uWeekly','uFiveH','uTokens','uRate','uFlowSpeed','uUnknown','uFiveHProg','uWeeklyProg','uFiveHKnown','uWeeklyKnown','uResetPlane','uClockPoints[0]','uClockEnds','uClockFlash','uHoverPart','uHoverAmt','uShape','uIgnite','uRebirth','uRot','uColCore','uColMid','uColOut']);
  const uPart = getU(progPart, ['uPlane','uShape','uRes','uTime','uStarOffset','uStarScale','uDimFactor','uWeekly','uFiveH','uTokens','uWeekTokens','uRate','uFlowSpeed','uUnknown','uHoverPart','uHoverAmt','uDailyDissipate','uRot','uMouse','uMouseActive','uMouseSign','uDpr','uColCore','uColMid','uColOut']);
  const uBright = getU(progBright, ['uTex']), uBlur = getU(progBlur, ['uTex','uDir']), uComp = getU(progComp, ['uScene','uBloom','uBloomStrength']);

  const emptyVao = gl.createVertexArray();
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
    low:   { scale: 0.72, maxDpr: 1.0, particles: 2400 },
    high:  { scale: 1.00, maxDpr: 1.5, particles: 4800 },
    ultra: { scale: 1.00, maxDpr: 2.0, particles: 7200 }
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
  function formatUsage(a) {
    if (a.id !== 'qoder') return '今日 ' + (a.todayTotalTokens == null ? 'Token 未知' : fmtTokens(a.todayTotalTokens) + ' Token');
    if (a.todayCredits != null) return '今日 ' + creditFmt(a.todayCredits);
    return a.creditUsageIncomplete ? '今日积分 · 采集不完整' : '今日积分未知';
  }

  function formatTagMetrics(a) {
    const pct = n => n == null ? '未知' : n > 0 && n < 1 ? '<1%' : Math.round(n) + '%';
    if (a.id === 'qoder') return '积分剩余 ' + pct(a.creditQuota?.remainingPercent);
    if (a.weeklyRemainingPct == null && a.fiveHourRemainingPct == null) return '额度暂不可用';
    return '周余 ' + pct(a.weeklyRemainingPct) + ' · 5h 余 ' + pct(a.fiveHourRemainingPct);
  }

  function displayProgress(n,time=false) {
    if(n==null)return '—';
    if(n>0 && n<1)return '<1%';
    return (time && n<100 ? Math.min(99,Math.floor(n)) : Math.round(n))+'%';
  }
  // Keep the nodes under the pointer stable across one-second clock ticks.
  function renderQuotaGrid(host,a,focused=false,now=Date.now()) {
    if (!host.querySelector('.quota-grid')) {
      const meter=kind=>'<span class="meter-cell meter-'+kind+'">'+
        '<span class="meter-rail"><i></i></span><span class="meter-num"></span></span>';
      const rows=['5h','周'].map((period,i)=>
        '<span class="quota-row" data-quota-period="'+period+'"><span class="clock-key '+(i?'clock-week':'clock-five')+'">'+
        period+(focused?(i?' 右':' 左'):'')+'</span>'+meter('used')+meter('time')+
        (focused?'<span class="reset-countdown"></span>':'')+'</span>').join('');
      host.innerHTML='<span class="quota-grid"><span class="quota-head"><span></span><span>已用</span><span>'+(focused?'周期已过':'重置')+'</span>'+
        (focused?'<span>距重置</span>':'')+'</span>'+rows+'</span>';
    }
    function meter(cell,value,kind,title) {
      const attr=value==null?'unknown':value.toFixed(4);
      if(cell.title!==title)cell.title=title;
      if(cell.getAttribute('data-meter-'+kind)===attr)return;
      cell.setAttribute('data-meter-'+kind,attr);
      cell.querySelector('i').style.width=(value??0)+'%';
      cell.querySelector('.meter-num').textContent=displayProgress(value,kind==='time');
    }
    for(const row of host.querySelectorAll('.quota-row')) {
      const weekly=row.dataset.quotaPeriod==='周';
      const timeInfo=resetClockInfo(a,weekly,now);
      const {used,time}=window.STELLAR_EVENTS.quotaProgressValues(weekly?a.weeklyRemainingPct:a.fiveHourRemainingPct,
        weekly?a.weeklyResetsAt:a.fiveHourResetsAt,(weekly?168:5)*3600000,now);
      const detail=timeInfo?.detail??'重置时间未知';
      row.querySelector('.clock-key').title=detail;
      meter(row.querySelector('.meter-used'),used,'used',used==null?'额度使用未知':'已使用 '+used.toFixed(1)+'%');
      meter(row.querySelector('.meter-time'),time,'time',detail);
      if(focused) {
        const countdown=row.querySelector('.reset-countdown');
        const text=timeInfo?.countdown??'未知';
        if(countdown.textContent!==text)countdown.textContent=text;
        const title=timeInfo?'预计重置 · '+timeInfo.date:detail;
        if(countdown.title!==title)countdown.title=title;
      }
    }
  }

  function renderStarTags() {
    const host = document.getElementById('starTags');
    if (!host) return;
    const vis = getVisibleAgents();
    const ids = vis.map(a => a.id).join(',');
    if (host.dataset.slots !== ids) {
      host.dataset.slots = ids;
      host.innerHTML = vis.map(a => `<button type="button" class="star-tag" aria-controls="agentContext" data-star="${a.id}" style="--agent-color:${a.dotHex}">
        <span class="tag-index">${String(vis.indexOf(a)+1).padStart(2,"0")} /</span><span class="tag-name">${a.shortName}</span>
        <span class="tag-usage"></span>
        <span class="tag-metrics"></span>
        <span class="tag-activity"></span>
      </button>`).join('');
    }
    for (const a of vis) {
      const el = host.querySelector(`[data-star="${a.id}"]`);
      if (!el) continue;
      const usage = el.querySelector('.tag-usage');
      const nextUsage = (a.todayTokenScope === 'account' ? '账号' : '') + formatUsage(a);
      if (usage.textContent !== nextUsage) usage.textContent = nextUsage;
      const metrics = el.querySelector('.tag-metrics');
      const activity = el.querySelector('.tag-activity');
      const nextMetrics = formatTagMetrics(a);
      const nextActivity = ({working:'working',waiting:'waiting',idle:'idle'})[a.activity] || 'unknown';
      if(a.id==='qoder'){
        if(metrics.textContent!==nextMetrics)metrics.textContent=nextMetrics;
      } else {
        renderQuotaGrid(metrics,a);
      }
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

  function renderAgentUi() {
    renderStarTags();
    renderAgentContext();
  }
  function focusAgent(id) {
    if (!config.showDetails || !getVisibleAgents().some(a => a.id === id)) return;
    if (config.focusedId === id) { clearFocus(); return; }
    if (!sideBySide.matches) dataPanel?.setOpen(false);
    config.focusedId = id;
    config.hoverPart = 0;
    canvas.title='';
    renderAgentUi();
  }
  function clearFocus(restoreFocus = false) {
    const selected = config.focusedId;
    config.focusedId = null;
    config.hoverPart = 0;
    canvas.title='';
    renderAgentUi();
    if (restoreFocus && selected) document.querySelector(`[data-star="${selected}"]`)?.focus();
  }

  const resetDateFormat=new Intl.DateTimeFormat('zh-CN',{
    month:'numeric',day:'numeric',hour:'2-digit',minute:'2-digit',hourCycle:'h23'
  });
  function resetClockInfo(a,weekly,now=Date.now()) {
    const stamp=weekly?a.weeklyResetsAt:a.fiveHourResetsAt;
    const at=Date.parse(stamp), remaining=at-now;
    if(a.id==='qoder' || !Number.isFinite(remaining) || remaining<=0) return null;
    const duration=(weekly?168:5)*3600000;
    const progress=(100*Math.max(0,Math.min(1,1-remaining/duration))).toFixed(1);
    const countdown=window.STELLAR_EVENTS.resetCountdown(remaining);
    const label=weekly?'周':'5h';
    const date=resetDateFormat.format(at);
    return {countdown,date,detail:label+' 重置时间进度 '+progress+'% · 剩 '+countdown+' · '+date};
  }

  function renderAgentContext() {
    const panel = document.getElementById('agentContext');
    const a = agentById(config.focusedId);
    document.body.dataset.orbitFocus = a ? a.id : '';
    panel.hidden = !a;
    syncRecent();
    if (panel.hidden) return;
    const isLive = document.body.dataset.live === 'true';
    const refresh = a.id === 'antigravity' && document.body.dataset.manual !== 'true';
    panel.style.setProperty('--agent-color', a.dotHex);
    panel.querySelector('h2').textContent = a.name;
    panel.querySelector('[data-quota-actions]').hidden = !refresh;
    const resetNow = Date.now();
    const planExpiry = a.id === 'qoder' && isLive ? window.STELLAR_TELEMETRY.formatQoderPlanExpiry(a, resetNow) : '';
    const legend = panel.querySelector('[data-orbit-legend]');
    legend.hidden = a.id==='qoder';
    if(legend.hidden)legend.replaceChildren();
    else renderQuotaGrid(legend,a,true,resetNow);
    panel.querySelector('[data-quota-resets]').textContent=planExpiry;
    const current = panel.querySelector('[data-quota-current]');
    current.textContent = formatTagMetrics(a);
    current.hidden = a.id!=='qoder';
    panel.querySelector('[data-local-usage]').textContent = a.id === 'qoder' && a.todayCredits != null
      ? '本机今日 ' + window.STELLAR_TELEMETRY.recentAmount([a.todayCredits]) + ' 计费积分'
      : (a.todayTokenScope === 'account' ? '账号' : '本机') + formatUsage(a);
    const labels = [];
    const history = [];
    const details = panel.querySelector('[data-credit-details]');
    details.textContent = a.id === 'qoder' ? window.STELLAR_TELEMETRY.creditDetails(a.creditQuota).join(' · ') : '';
    if (isLive) {
      if (a.id === 'qoder') labels.push(a.qoderEdition === 'cn' ? '国内版' : '国际版');
      if (a.quotaObservedAt) labels.push('最近观测 ' + resetDateFormat.format(Date.parse(a.quotaObservedAt)));
      if (a.quotaSource) labels.push(({ headless:'实时查询快照', 'current-cli':'CLI', statusline:'Statusline', 'island-cache':'AgentIsland 缓存', 'desktop-global':'桌面端快照', 'desktop-cn':'桌面端快照' })[a.quotaSource] || '本机快照');
      if (a.quotaAccountVerified === false && a.quotaSource) labels.push('账户未验证');
      if (a.creditQuotaStatus === 'stale')
        labels.push(a.historicalCreditSource?.startsWith('desktop-') ? '桌面端额度快照已过期' : '积分额度快照已过期');
      if (a.quotaFailure && !(a.id === 'qoder' && a.creditQuotaStatus === 'fresh'))
        labels.push(window.STELLAR_TELEMETRY.formatQuotaFailure(a.id, a.quotaFailure));
      if (a.agyCachesFailed) labels.push('Statusline 和 Island 缓存均不可用');
      for (const [label, live, historical, at] of [
        ['周', a.weeklyRemainingPct, a.historicalWeeklyRemainingPct, a.historicalWeeklyObservedAt],
        ['5h', a.fiveHourRemainingPct, a.historicalFiveHourRemainingPct, a.historicalFiveHourObservedAt]
      ]) {
        if (live == null && historical != null && at && resetNow - Date.parse(at) < 7 * 86400000)
          history.push(label + ' 上次成功 ' + Math.round(historical) + '% · ' + new Date(at).toLocaleString() + '（历史）');
      }
    } else labels.push(document.getElementById('connectionBadge').textContent);
    panel.querySelector('[data-quota-history]').textContent = history.join(' · ');
    panel.querySelector('[data-quota-metadata]').textContent = labels.join(' · ');
  }

  function refreshAgentSlots() {
    const visible = getVisibleAgents();
    const order = visible.map(a => a.id);
    const ordered = order.join(',');
    if (ordered !== lastFocusSlotOrder) {
      const prev = lastFocusSlotOrder.split(',').filter(Boolean);
      if (reducedMotion.matches) leavingStars.clear();
      else for (const id of prev) {
        const a = agentById(id);
        if (!order.includes(id) && a.layoutScale != null && (a.layoutAlpha ?? 1) > 0) {
          leavingStars.set(id, {a, scale:a.layoutScale, alpha:a.layoutAlpha ?? 1});
        }
      }
      for (const a of visible) {
        if (prev.includes(a.id)) continue;
        const returning = leavingStars.get(a.id);
        a.layoutAlpha = reducedMotion.matches ? 1 : (returning?.alpha ?? 0);
        a.layoutNew = !returning;
        leavingStars.delete(a.id);
      }
      const active = document.activeElement;
      const previousStar = active?.dataset.star;
      const focusInsideCard = document.getElementById('agentContext')?.contains(active);
      const previousFocus = config.focusedId;
      if (previousFocus) clearFocus();
      lastFocusSlotOrder = ordered;
      if (focusInsideCard || previousStar) {
        renderAgentUi();
        const preferred = previousStar ?? previousFocus;
        const next = order.includes(preferred) ? preferred : order[0];
        const nextControl = next ? document.querySelector(`[data-star="${next}"]`) : document.getElementById('dataPanelToggle');
        nextControl?.focus();
      }
    }
    renderAgentUi();
  }

  function advanceLayout(a, x, y, scale, dt) {
    if (a.layoutTargetX !== x || a.layoutTargetY !== y || a.layoutTargetScale !== scale) {
      a.layoutFromX = a.basePosX ?? a.curPosX;
      a.layoutFromY = a.basePosY ?? a.curPosY;
      a.layoutFromScale = a.layoutScale ?? scale;
      a.layoutProgress = 0;
      a.layoutTargetX = x;
      a.layoutTargetY = y;
      a.layoutTargetScale = scale;
    }
    if (a.layoutNew && !reducedMotion.matches) {
      // Newly visible stars condense from a shallow approach, not a flash.
      a.layoutFromX=x*.95+.04; a.layoutFromY=y+.065; a.layoutFromScale=scale*.55;
      a.layoutProgress=0; a.layoutNew=false;
    }
    if (reducedMotion.matches) {
      a.layoutNew = false;
      a.layoutProgress = 1;
    }
    a.layoutProgress = Math.min(1, (a.layoutProgress ?? 1) + dt / layoutMotionSeconds);
    // Quintic stop/start, with the projected camera path bending perpendicular
    // to translation. Interruption restarts at the currently drawn pose.
    const p = a.layoutProgress, blend = p*p*p*(10+p*(-15+6*p));
    const dx=x-(a.layoutFromX??x), dy=y-(a.layoutFromY??y);
    const sweep=Math.sin(Math.PI*blend)*.12;
    a.basePosX = lerp(a.layoutFromX ?? x, x, blend) - dy*sweep;
    a.basePosY = lerp(a.layoutFromY ?? y, y, blend) + dx*sweep;
    a.layoutScale = lerp(a.layoutFromScale ?? scale, scale, blend);
    a.layoutAlpha = reducedMotion.matches ? 1 : Math.min(1, (a.layoutAlpha ?? 1) + dt / layoutMotionSeconds);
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
    if (open && config.focusedId) clearFocus();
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
    byId('vSpeed').textContent = config.animSpeed.toFixed(1)+'x';
    byId('cFps').value = Math.round(config.fpsLimit);
    byId('vFps').textContent = Math.round(config.fpsLimit)+' FPS';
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
  function setDetails(flag) { config.showDetails=flag; if(!flag) clearFocus(); else renderAgentUi(); }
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
    showDetails:config.showDetails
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
  byId('cDetails').addEventListener('change',e=>updateVisual(()=>setDetails(e.target.checked)));
  byId('btnResetCam').addEventListener('click',resetCamera);
  byId('btnResetSettings').addEventListener('click',()=>{applyVisual(visualDefaults); resetCamera();saveVisual();});
  const starTags = document.getElementById('starTags');
  starTags.addEventListener('click', event => {
    const star = event.target.closest('[data-star]');
    if (!star || star.disabled) return;
    focusAgent(star.dataset.star);
    if (event.detail === 0 && config.focusedId) byId('agentContextClose').focus();
  });
  byId('agentContextClose').addEventListener('click', () => clearFocus(true));
  // A legend hover emphasizes only the corresponding time stream.
  const clockLegend=byId('agentContext').querySelector('[data-orbit-legend]');
  clockLegend.addEventListener('pointerover',e=>{
    const row=e.target.closest('.quota-row');
    config.hoverPart=row ? (row.dataset.quotaPeriod==='周'?6:5) : 0;
  });
  clockLegend.addEventListener('pointerleave',()=>{if(config.hoverPart>=5)config.hoverPart=0;});
  window.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || e.repeat || e.ctrlKey || e.altKey || e.metaKey) return;
    if (['INPUT','TEXTAREA','SELECT'].includes(e.target?.tagName)) return;
    engineSlotMenus.forEach(menu => menu.close());
    if (recentUsage?.collapse(true)) return;
    clearFocus(byId('agentContext').contains(document.activeElement));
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
      const hitRadius = 0.24 * (a.layoutScale ?? baseScale);
      if (d < hitRadius && d < bestD) { bestD = d; hit = a; }
    }
    return hit;
  }

  let canvasClockHover = false, canvasClockAgentId = null;
  canvas.addEventListener('pointermove', event => {
    hoveredAgentId=config.showDetails && !config.isDragging?agentAtPointer(event)?.id??null:null;
    const focused=config.showDetails && !config.isDragging ? agentById(config.focusedId || hoveredAgentId) : null;
    const wasClockHover=canvasClockHover;
    canvasClockHover=false; canvasClockAgentId=null;
    let tip='';
    if(focused && focused.id!=='qoder') {
      const rect=canvas.getBoundingClientRect();
      const dx=event.clientX-rect.left-(1+focused.curPosX)*rect.width/2;
      const dy=event.clientY-rect.top-(1-focused.curPosY)*rect.height/2;
      const px=Math.min(rect.width,rect.height)*Math.max(focused.layoutScale,.18);
      const part=window.STELLAR_EVENTS.clockStreamHoverPart(dx,dy,focused.clockStreams,px,
        focused.curFiveHOrbKnown,focused.curWeeklyOrbKnown,focused.shape,focused.clockPathParams);
      const info=part?resetClockInfo(focused,part===6):null;
      if(info) {
        config.hoverPart=part;
        canvasClockHover=true; canvasClockAgentId=focused.id;
        tip=info.detail;
      }
    }
    if(!canvasClockHover && wasClockHover) config.hoverPart=0;
    if(canvas.title!==tip)canvas.title=tip;
    canvas.style.cursor=(canvasClockHover || hoveredAgentId)?'pointer':'';
  });
  canvas.addEventListener('pointerleave', () => {
    hoveredAgentId=null;
    if(canvasClockHover)config.hoverPart=0;
    canvasClockHover=false; canvasClockAgentId=null;
    canvas.title='';
    canvas.style.cursor='';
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
  canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); config.paused = true; syncRecent(); });
  canvas.addEventListener('webglcontextrestored', () => location.reload());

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
    renderAgentUi(); publishFollowData();
  }, 1000);

  // =========================================================================
  // Main Render Loop (Adaptive GPU Budget)
  // =========================================================================
  const isStaticCapture = false;
  let renderedFrames = 0, lastFrameMs = 0, simTime = 16.0, autoRotatePhase = 0.0, fpsCount = 0, fpsTimer = 0;
  const lerp = (a, b, k) => a + (b - a) * k;

  const plate=document.getElementById('atlasPlate'), ink=plate.getContext('2d');
  const atlas={camX:0,camY:0,zoom:0,caption:'',surveyTime:0,idleWeight:1};
  const sideBySide = matchMedia('(min-width: 1024px)');
  function onLayoutModeChange() {
    if (!sideBySide.matches && document.body.classList.contains('data-panel-open')) clearFocus();
  }
  sideBySide.addEventListener('change', onLayoutModeChange);
  function resetRenderClock() { lastFrameMs = 0; }
  document.addEventListener('visibilitychange', resetRenderClock);
  document.addEventListener('visibilitychange', syncRecent);
  window.addEventListener('pagehide', invalidateRecent);
  // Shared projected orientation for nebula dust and clock streams; retain label spacing.
  function localDisk(a,k,scale) {
    const idx=AGENTS.indexOf(a), phase=atlas.surveyTime*(.088+idx*.008)+a.phaseOffset;
    const rock=reducedMotion.matches?0:.12*Math.sin(phase)*atlas.idleWeight;
    const angle=a.angle-atlas.zoom*.11+rock;
    const span=k*.174*scale;
    const tilt=.27+.047*Math.cos(phase*.83)*atlas.idleWeight;
    return {phase,span,angle,c:Math.cos(angle),s:Math.sin(angle),
      tilt,weeklyTilt:window.STELLAR_EVENTS.weeklyOrbitTilt(tilt),
      inner:span*1.096,outer:span*1.288};
  }
  function clockShapeParams(a,plane){
    const rock=reducedMotion.matches?0:Math.sin(atlas.surveyTime*.15+a.phaseOffset)*.12*atlas.idleWeight;
    const rotX=clampPitch(config.rotX+a.localRotX+rock);
    return {pitch:Math.sin(rotX),angle:plane.angle,radiusScale:.88+.12*Math.sqrt(a.curWeekly)};
  }


  const weekTints=['#cbe2f7','#cbe2f7','#cbe2f7'];
  function mixRgb(a,b,t){return [a[0]+(b[0]-a[0])*t,a[1]+(b[1]-a[1])*t,a[2]+(b[2]-a[2])*t];}
  function rgbaStr(rgb,a){return 'rgba('+Math.round(rgb[0]*255)+','+Math.round(rgb[1]*255)+','+Math.round(rgb[2]*255)+','+a.toFixed(4)+')';}
  function drawClockTrack(){}

  // Optical Eyepiece Reticle Arcs (shown ONLY in Focus view; zero obstruction of nebula).
  // Precision astronomical viewfinder brackets in the dark-space margin:
  // Left bracket = 5h remaining (5 hourly ticks), Right bracket = Weekly remaining (7 daily ticks).
  function drawEyepieceReticle(c,a,x,y,R,z){
    if(z<0.01 || a.id==='qoder') return;
    const fade=z*z*(3-2*z);
    const gap=20*Math.PI/180;
    const span=Math.PI-2*gap;
    const pal=a.palette||{core:[0.86,0.98,1],mid:[0.2,0.75,1],outer:[0.05,0.28,0.72]};
    const ivory=[0.85,0.88,0.84];
    const col5h=mixRgb(pal.mid,pal.core,0.48);
    const colWk=mixRgb(pal.mid,ivory,0.36);

    const sides=[
      {
        isWeek:false, label:'5H', ticks:5,
        known:a.curFiveHOrbKnown,
        rem:Math.max(0,Math.min(1,1-(a.curFiveHProg??0))),
        start:Math.PI/2+gap, end:Math.PI*1.5-gap, ccw:false,
        col:col5h, hover:(config.curHoverPart===5 ? (config.curHoverAmt??0) : 0)
      },
      {
        isWeek:true, label:'7D', ticks:7,
        known:a.curWeeklyOrbKnown,
        rem:Math.max(0,Math.min(1,1-(a.curWeeklyProg??0))),
        start:Math.PI/2-gap, end:-Math.PI/2+gap, ccw:true,
        col:colWk, hover:(config.curHoverPart===6 ? (config.curHoverAmt??0) : 0)
      }
    ];

    c.save();
    for(const s of sides){
      if(s.known<0.01) continue;
      const vis=fade*Math.min(1,s.known);
      const lift=1+0.25*s.hover;
      const dir=s.ccw ? -1 : 1;

      // 1. Etched optical glass base track
      c.globalCompositeOperation='source-over';
      c.strokeStyle=rgbaStr(ivory,0.13*vis);
      c.lineWidth=0.75;
      c.lineCap='butt';
      c.beginPath();
      c.arc(x,y,R,s.start,s.end,s.ccw);
      c.stroke();

      // 2. Precision outward vernier micro-ticks (5h = 5 intervals, Weekly = 7 intervals)
      for(let i=0;i<=s.ticks;i++){
        const f=i/s.ticks;
        const ang=s.start+dir*f*span;
        const major=(i===0||i===s.ticks);
        const cos=Math.cos(ang), sin=Math.sin(ang);
        const rIn=major ? R-1.8 : R+0.4;
        const rOut=major ? R+4.8 : R+2.8;
        c.strokeStyle=rgbaStr(ivory,(major ? 0.34 : 0.16)*vis);
        c.lineWidth=major ? 0.85 : 0.65;
        c.beginPath();
        c.moveTo(x+cos*rIn, y+sin*rIn);
        c.lineTo(x+cos*rOut, y+sin*rOut);
        c.stroke();
      }

      // 3. Whisper-subtle polar micro-index ('5H' / '7D') tucked cleanly at bottom aperture
      const lblAng=s.start-dir*0.04;
      const lx=x+Math.cos(lblAng)*(R+15);
      const ly=y+Math.sin(lblAng)*(R+15);
      c.font='500 9px Consolas, monospace';
      c.fillStyle=rgbaStr(ivory,0.40*vis);
      c.textAlign=s.isWeek ? 'left' : 'right';
      c.textBaseline='middle';
      c.fillText(s.label,lx,ly);

      // 4. Luminous etched active remaining arc (tail-to-tip gradient + optical bloom)
      if(s.rem>0.004){
        const tipAng=s.start+dir*s.rem*span;
        const sx=x+Math.cos(s.start)*R, sy=y+Math.sin(s.start)*R;
        const tx=x+Math.cos(tipAng)*R, ty=y+Math.sin(tipAng)*R;

        const bloomGrad=c.createLinearGradient(sx,sy,tx,ty);
        bloomGrad.addColorStop(0, rgbaStr(s.col, 0.04*vis*lift));
        bloomGrad.addColorStop(0.65, rgbaStr(s.col, 0.13*vis*lift));
        bloomGrad.addColorStop(1, rgbaStr(s.col, 0.24*vis*lift));
        c.globalCompositeOperation='lighter';
        c.strokeStyle=bloomGrad;
        c.lineWidth=4.6;
        c.lineCap='round';
        c.beginPath();
        c.arc(x,y,R,s.start,tipAng,s.ccw);
        c.stroke();

        const coreGrad=c.createLinearGradient(sx,sy,tx,ty);
        coreGrad.addColorStop(0, rgbaStr(s.col, 0.26*vis*lift));
        coreGrad.addColorStop(0.65, rgbaStr(s.col, 0.64*vis*lift));
        coreGrad.addColorStop(1, rgbaStr(mixRgb(s.col,[1,1,1],0.35), 0.92*vis*lift));
        c.globalCompositeOperation='source-over';
        c.strokeStyle=coreGrad;
        c.lineWidth=1.35;
        c.lineCap='round';
        c.beginPath();
        c.arc(x,y,R,s.start,tipAng,s.ccw);
        c.stroke();

        // 5. Leading starlight vernier cursor (diffraction halo + micro needle + star point)
        const halo=c.createRadialGradient(tx,ty,0,tx,ty,9.5);
        halo.addColorStop(0, rgbaStr(mixRgb(s.col,[1,1,1],0.5), 0.55*vis*lift));
        halo.addColorStop(0.38, rgbaStr(s.col, 0.22*vis*lift));
        halo.addColorStop(1, rgbaStr(s.col, 0));
        c.globalCompositeOperation='lighter';
        c.fillStyle=halo;
        c.beginPath();
        c.arc(tx,ty,9.5,0,Math.PI*2);
        c.fill();

        const tCos=Math.cos(tipAng), tSin=Math.sin(tipAng);
        c.globalCompositeOperation='source-over';
        c.strokeStyle=rgbaStr(mixRgb(s.col,[1,1,1],0.55), 0.72*vis*lift);
        c.lineWidth=0.9;
        c.beginPath();
        c.moveTo(x+tCos*(R-2.0), y+tSin*(R-2.0));
        c.lineTo(x+tCos*(R+6.0), y+tSin*(R+6.0));
        c.stroke();

        c.fillStyle=rgbaStr(mixRgb(s.col,[1,1,1],0.82), 0.95*vis*lift);
        c.beginPath();
        c.arc(tx,ty,1.75,0,Math.PI*2);
        c.fill();
      }
    }
    c.restore();
  }

  function drawAtlasPlate(agents,w,h,dt){
    const selected=agents.find(a=>a.id===config.focusedId);
    const ease=reducedMotion.matches ? 1 : 1-Math.exp(-dt*5.2);
    atlas.zoom=lerp(atlas.zoom,selected?1:0,ease);
    atlas.camX=lerp(atlas.camX,selected?(selected.posX*.19-.055):0,ease);
    atlas.camY=lerp(atlas.camY,selected?selected.posY*.22+.05:0,ease);
    const caption=selected?'SPECTRAL STUDY  /  '+selected.name.toUpperCase():
      agents.length?'FIELD SURVEY   /   '+String(agents.length).padStart(2,'0')+(agents.length===1?' OBJECT':' OBJECTS'):'FIELD SURVEY   /   NO ACTIVE SLOTS';
    if(caption!==atlas.caption){atlas.caption=caption;document.getElementById('atlasCaption').textContent=caption;}
    if(!ink)return;
    const dpr=Math.min(devicePixelRatio||1,1.5);
    if(plate.width!==Math.round(w*dpr)||plate.height!==Math.round(h*dpr)){plate.width=Math.round(w*dpr);plate.height=Math.round(h*dpr);}
    const c=ink;c.setTransform(dpr,0,0,dpr,0,0);c.clearRect(0,0,w,h);
    const k=Math.min(w,h),z=atlas.zoom;
    const objects=agents.map(a=>({a,x:(1+a.curPosX)*w/2,y:(1-a.curPosY)*h/2}));
    const tracked=objects.find(v=>v.a===selected);
    c.globalAlpha=1;
    for(const {a,x,y} of objects){
      const plane=localDisk(a,k,a.layoutScale??1);
      a.atlasPlane=plane;
      a.clockPathParams=clockShapeParams(a,plane);
      const uvPx=k*Math.max(a.layoutScale,.18);
      drawClockTrack(c,a,x,y,uvPx,a.clockPathParams,false,selected);
      drawClockTrack(c,a,x,y,uvPx,a.clockPathParams,true,selected);
      const {tilt,angle,inner,outer,weeklyTilt}=plane;
      const tag=document.querySelector('[data-star="'+a.id+'"]');
      if(tag) {
        const height=outer*Math.hypot(Math.sin(angle),weeklyTilt*Math.cos(angle));
        let dustBottom=0;
        if(a.id!=='qoder' && (a.curFiveHOrbKnown>.001 || a.curWeeklyOrbKnown>.001)) {
          const week=a.curWeeklyOrbKnown>.001;
          for(let i=0;i<32;i++) {
            const q=window.STELLAR_EVENTS.clockStreamPoint(a.shape,week,i/32,a.clockPathParams);
            dustBottom=Math.max(dustBottom,-q[1]*uvPx);
          }
        }
        tag.style.setProperty('--label-gap',Math.round(Math.max(30,height+8,dustBottom+10,
          outer*(a.id === 'antigravity' ? .76 : .68)))+'px');
      }
    }
    if(tracked){
      const a=tracked.a, uvPx=k*Math.max(a.layoutScale??1,.18);
      const ctxEl=document.getElementById('agentContext');
      const rect=(w>560 && ctxEl) ? ctxEl.getBoundingClientRect() : null;
      const nebPx=(0.087+0.091*Math.sqrt(Math.max(0,a.curWeekly??0)))*uvPx;
      const maxRightR=(rect && rect.width>0 && rect.left>tracked.x+90) ? (rect.left-tracked.x-44) : (k*0.33);
      const reticleR=Math.max(92,Math.min(Math.max(nebPx*1.44+16,uvPx*0.205),k*0.33,maxRightR));
      drawEyepieceReticle(c,a,tracked.x,tracked.y,reticleR,z);
      if(rect && rect.width>0){
        const anchorAng=-0.28;
        const ax=tracked.x+Math.cos(anchorAng)*(reticleR+7);
        const ay=tracked.y+Math.sin(anchorAng)*(reticleR+7);
        const tip=rect.left-12;
        if(tip>ax){
          c.strokeStyle='rgba(215,218,199,'+(.32*z)+')';
          c.lineWidth=0.85;
          c.beginPath();
          c.moveTo(ax,ay);
          c.lineTo(tip,rect.top+9);
          c.stroke();
          c.fillStyle='rgba(215,218,199,'+(.52*z)+')';
          c.beginPath();
          c.arc(ax,ay,1.6,0,Math.PI*2);
          c.fill();
        }
      }
    }
  }

  function frame(now) {
    if (!isStaticCapture || renderedFrames < 1) requestAnimationFrame(frame);
    renderedFrames++;
    if (config.paused || document.hidden) { resetRenderClock(); return; }

    const cw = canvas.clientWidth || window.innerWidth, ch = canvas.clientHeight || window.innerHeight;
    if (cw > 0 && ch > 0 && (cw !== lastClientW || ch !== lastClientH)) resize();

    // Low quality keeps a calmer draw budget even if the slider is high.
    const drawFps = config.quality === 'low' ? Math.min(config.fpsLimit, 30) : config.fpsLimit;
    const minDelta = drawFps > 0 ? (1000 / drawFps) : 0;
    const dtMs = lastFrameMs === 0 ? 1000/60 : Math.max(0, now-lastFrameMs);
    if (lastFrameMs !== 0 && renderedFrames > 2 && minDelta > 0 && dtMs < minDelta - 1.5) return;
    lastFrameMs = now;

    const dt = Math.min(dtMs / 1000, 0.05) || 0.016;
    const still = reducedMotion.matches;
    if (!still) {
      const ambient = config.focusedId ? .35 : 1;
      atlas.idleWeight = lerp(atlas.idleWeight,ambient,1-Math.exp(-dt*2.0));
      atlas.surveyTime += dt * config.animSpeed * atlas.idleWeight;
    }
    if (!reducedMotion.matches) simTime += dt * config.animSpeed;
    // Scene spin uses its own rate so animSpeed only drives volume/particle flow.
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
    const dataDock = document.body.classList.contains('data-panel-open') && sideBySide.matches;
    const dockRatio = dataDock ? (cw - 380)/cw : 1;
    const aspect = cw*dockRatio/ch;
    const preset = window.STELLAR_TELEMETRY.fitConstellation(nVis, aspect);
    const baseScale = config.starScale * preset.scale * Math.min(1, cw*dockRatio/Math.min(cw,ch));
    const mouseSign = (reducedMotion.matches || dragDeformMute || config.mouseMode === 'off') ? 0.0
      : (config.mouseMode === 'attract' ? 1.0 : (config.mouseMode === 'repel' ? -1.0 : 0.0));

    // Share the particle budget across active slots.
    const q = QUALITY_PRESETS[config.quality] || QUALITY_PRESETS.high;
    const starParticles = Math.max(700, Math.round((q.particles * config.particleDensity * 1.15) / Math.pow(Math.max(1,nVis), 0.38)));

    if (config.hoverPart > 0) config.curHoverPart = config.hoverPart;
    config.curHoverAmt = lerp(config.curHoverAmt, config.hoverPart > 0 ? 1.0 : 0.0, k * 1.4);
    if (config.curHoverAmt < 0.01 && config.hoverPart === 0) config.curHoverPart = 0;
    const drawerOpen = document.body.classList.contains('settings-open');
    const drawerShiftX = drawerOpen ? 0.14 : 0.0;
    const focusIdx = config.focusedId ? visible.findIndex(x => x.id === config.focusedId) : -1;
    config.targetStageAngle = focusIdx < 0 ? 0.0 : ((focusIdx - (nVis - 1) * 0.5) * -0.22);
    config.stageAngle = reducedMotion.matches ? 0 : lerp(config.stageAngle, config.targetStageAngle, k * 0.85);
    const layoutDt = Math.max(0, Math.min(dtMs / 1000, 0.10));
    if (reducedMotion.matches) leavingStars.clear();
    for (const [id, leaving] of leavingStars) {
      leaving.alpha = Math.max(0, leaving.alpha - layoutDt / layoutMotionSeconds);
      if (leaving.alpha <= 0) leavingStars.delete(id);
    }
    visible.forEach((a, idx) => {
      const pt = preset.pts[idx] || [0, 0];
      let tgtX = pt[0] + drawerShiftX * 0.65, tgtY = pt[1] + config.offsetY, tgtScale = drawerOpen ? 0.92 : 1.0, tgtDim = 1.0;
      if (focusIdx >= 0) {
        const compact = cw <= 560;
        const rank = idx < focusIdx ? idx : idx-1;
        if (idx === focusIdx) {
          tgtX = (compact ? 0 : -.26) + drawerShiftX*.65;
          tgtY = (compact ? .33 : .03) + config.offsetY;
          tgtScale = (compact ? 1.34 : Math.min(1.84, 1.08*aspect)) / preset.scale;
          if(a.id!=='qoder'){
            // Reserve the detail column (below on portrait) for the countdown.
            // Bound the entire focused system, never deform the time paths.
            const room=compact ? .24*ch : Math.min((dataDock?.22:.27)*cw*dockRatio,.48*ch);
            const maxScale=Math.max(.4,(room-18)/(.225*Math.min(cw,ch)));
            tgtScale=Math.min(tgtScale,maxScale/baseScale);
          }
          tgtDim = 1.08;
        } else {
          // Park the remaining clusters clear of both the detail column and the target.
          const rail = compact ? [[-.68,.62],[.68,.62],[-.68,.01]] :
            [[-.79,.50],[-.79,-.49],[.62,.61]];
          tgtX = rail[rank][0] + drawerShiftX*.65;
          tgtY = rail[rank][1] + config.offsetY;
          tgtScale = .36/preset.scale;
          tgtDim = a.id === hoveredAgentId ? .74 : .26;
        }
      } else {
        tgtScale *= preset.weights?.[idx] ?? 1;
        if (a.id === hoveredAgentId || document.activeElement?.dataset.star === a.id) tgtDim = 1.12;
        // Leave room for both lines of the label, even with the vertical offset at its limit.
        const size = Math.min(cw,ch)*baseScale*tgtScale;
        const bottom = Math.min(.90*ch, ch-(cw<=560 ? 68 : 28));
        const clearance = .18*size + (cw<=560 ? 88 : Math.min(125,102+ch*.012));
        tgtY = Math.max(tgtY, 1-2*(bottom-clearance)/ch);
      }
      if (dataDock) tgtX = (tgtX + 1)*dockRatio - 1;
      a.posX = tgtX; a.posY = tgtY;
      advanceLayout(a, tgtX, tgtY, baseScale * tgtScale, layoutDt);
      // Same projected center is consumed by the WebGL draws, canvas tracks,
      // DOM labels and real pointer picking. Keep layout tween's base separate.
      const phase=atlas.surveyTime*(.107+AGENTS.indexOf(a)*.013)+a.phaseOffset;
      const sway=still?0:atlas.idleWeight*(.55 + .45 * (a.layoutAlpha??1));
      const unit=2*Math.min(cw,ch);
      const centerX=a.basePosX + Math.sin(phase)*sway*.008*unit/cw;
      const centerY=a.basePosY + Math.cos(phase*.81+a.phaseOffset)*sway*.006*unit/ch;
      const [mx,my]=window.STELLAR_EVENTS.pointerAnchorOffset(centerX,centerY,
        config.mouseNDC[0],config.mouseNDC[1],cw,ch,a.layoutScale,mouseSign,config.mouseActive);
      const pullEase=still ? 1 : Math.min(1,k*1.5);
      a.mouseOffsetX=lerp(a.mouseOffsetX??0,mx,pullEase);
      a.mouseOffsetY=lerp(a.mouseOffsetY??0,my,pullEase);
      a.curPosX=centerX+a.mouseOffsetX;
      a.curPosY=centerY+a.mouseOffsetY;
      if(idx===focusIdx && a.id!=='qoder'){
        const edge=.225*a.layoutScale*Math.min(cw,ch)+10;
        const bottom=cw<=560 ? .59*ch : ch;
        const limit=(cw<=560 ? cw : (dataDock?.59:.64)*cw*dockRatio)-edge;
        const blend=a.layoutProgress;
        a.curPosX=lerp(a.curPosX,Math.min(a.curPosX,2*limit/cw-1),blend);
        a.curPosY=lerp(a.curPosY,Math.max(1-2*(bottom-edge)/ch,Math.min(a.curPosY,1-2*edge/ch)),blend);
      }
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
      const quotaUnknown = a.id === 'qoder' ? accountEnergy === null :
        a.weeklyRemainingPct === null && a.fiveHourRemainingPct === null;
      a.curUnknown = lerp(a.curUnknown, quotaUnknown ? 1.0 : 0.0, k);
      // Camera drift slows down in focus. The selected gas retains its
      // own velocity, including while idle or waiting for the next task.
      const background = config.focusedId && config.focusedId !== a.id;
      const velocity = (.48 + .58 * actLook.flow) * (background ? .45 : 1);
      a.curFlowSpeed = lerp(a.curFlowSpeed, velocity, k);
      // Integrate velocity. Multiplying elapsed time by a new activity rate
      // would jump the whole pattern when a long-running session goes idle.
      if (!still) a.flowTime += dt * config.animSpeed * a.curFlowSpeed;
      a.curVeil = lerp(a.curVeil ?? 1, actLook.veil, k);
      a.curActivityDim = lerp(a.curActivityDim ?? 1, actLook.dimPulse, k);

      const fKnown = a.fiveHourRemainingMin > 0, wKnown = a.weeklyRemainingHours > 0;
      // The two clocks use wall time alone, even in focus, after pause or
      // with reduced motion. Don't animate through a reset or cap the last 0.1%.
      if (fKnown) a.curFiveHProg = Math.max(0, 1 - a.fiveHourRemainingMin / 300);
      if (wKnown) a.curWeeklyProg = Math.max(0, 1 - a.weeklyRemainingHours / 168);
      a.curFiveHOrbKnown = fKnown && a.id!=='qoder' ? lerp(a.curFiveHOrbKnown, 1, k) : 0;
      a.curWeeklyOrbKnown = wKnown && a.id!=='qoder' ? lerp(a.curWeeklyOrbKnown, 1, k) : 0;

      if (a.igniteTimer >= 0) { a.igniteTimer += dt; if (a.igniteTimer >= 2.2) a.igniteTimer = -1; }
      if (a.rebirthTimer >= 0) { a.rebirthTimer += dt; if (a.rebirthTimer >= 3.2) a.rebirthTimer = -1; }
      if (a.dailyDissipateTimer >= 0) { a.dailyDissipateTimer += dt; if (a.dailyDissipateTimer >= 3.5) a.dailyDissipateTimer = -1; }
      if(a.clockFiveTimer>=0) { a.clockFiveTimer+=dt;if(a.clockFiveTimer>=1.4)a.clockFiveTimer=-1; }
      if(a.clockWeekTimer>=0) { a.clockWeekTimer+=dt;if(a.clockWeekTimer>=1.8)a.clockWeekTimer=-1; }
    });

    document.body.dataset.showIcons = config.showIcons ? 'true' : 'false';
    for (const a of AGENTS) {
      const el = emblemEls[a.id];
      if (visible.includes(a) && config.showIcons) {
        el.style.left = ((a.curPosX * 0.5 + 0.5) * 100) + '%';
        el.style.top  = ((0.5 - a.curPosY * 0.5) * 100) + '%';
        el.style.opacity = (!config.focusedId || config.focusedId === a.id) ? '0.86' : '0.28';
        el.style.transform = `translate(-50%, -50%) scale(${(0.72 + 0.28 * (a.layoutScale / config.starScale)).toFixed(2)})`;
      } else {
        el.style.opacity = '0';
      }
    }

    const tagHost = document.getElementById('starTags');
    if (tagHost) {
      for (const a of visible) {
        const tag = tagHost.querySelector(`[data-star="${a.id}"]`);
        if (!tag) continue;
        tag.style.left = 'clamp(82px,' + ((a.curPosX * 0.5 + 0.5) * 100) + '%,calc(100% - 82px))';
        tag.style.setProperty('--arrival', still ? 1 : Math.min(1, Math.max(0, (a.layoutProgress-.45)*2)));
        tag.style.top = ((0.5 - a.curPosY * 0.5) * 100) + '%';
        const hot = hoveredAgentId === a.id || config.focusedId === a.id;
        tag.classList.toggle('is-hot', hot);
        tag.classList.toggle('is-focused', config.focusedId === a.id);

      }
    }

    drawAtlasPlate(visible, cw, ch, dt);
    // PASS 1A: Background
    gl.bindFramebuffer(gl.FRAMEBUFFER, fboScene.fbo);
    gl.viewport(0, 0, fboScene.w, fboScene.h);
    gl.disable(gl.BLEND);
    gl.useProgram(progBg);
    gl.uniform2f(uBg.uRes, fboScene.w, fboScene.h);
    gl.uniform1f(uBg.uTime, simTime);
    gl.uniform3f(uBg.uViewCam, atlas.camX,atlas.camY,atlas.zoom);
    gl.uniform1f(uBg.uDustPhase,atlas.surveyTime);
    const quietNebula = [0.10, 0.14, 0.26];
    const lPal = visible[0]?.palette.mid ?? visible[0]?.palette.outer ?? quietNebula;
    const rPal = visible[Math.min(1, nVis - 1)]?.palette.mid ?? visible[Math.min(1, nVis - 1)]?.palette.outer ?? quietNebula;
    const bPal = nVis >= 3
      ? (visible[2]?.palette.mid ?? visible[2]?.palette.outer ?? quietNebula)
      : [ (lPal[0]+rPal[0])*0.5, (lPal[1]+rPal[1])*0.5, (lPal[2]+rPal[2])*0.5 ];
    const nebMul = 0.55, nebBotMul = 0.48;
    gl.uniform3f(uBg.uNebLeft, lPal[0] * nebMul, lPal[1] * nebMul, lPal[2] * nebMul);
    gl.uniform3f(uBg.uNebRight, rPal[0] * nebMul, rPal[1] * nebMul, rPal[2] * nebMul);
    gl.uniform3f(uBg.uNebBottom, bPal[0] * nebBotMul, bPal[1] * nebBotMul, bPal[2] * nebBotMul);
    const clusterEnergy = nVis
      ? visible.reduce((sum, a) => sum + Math.max(a.curWeekly || 0, 0.12) * (0.65 + 0.35 * (a.curFiveH || 0)), 0) / nVis
      : 0.35;
    gl.uniform1f(uBg.uClusterEnergy, clusterEnergy);
    gl.uniform1f(uBg.uPreDither, useHalfFloatFBO ? 0.0 : 1.0);
    gl.bindVertexArray(emptyVao);
    gl.drawArrays(gl.TRIANGLES, 0, 3);

    // PASS 1B: every visible agent uses the same star path.
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE);
    let maxIgnite = 0;

    const renderStars = [
      ...visible.map(a => ({a, alpha:a.layoutAlpha, scale:a.layoutScale})),
      ...leavingStars.values()
    ];
    for (const {a, scale: sScale, alpha} of renderStars) {
      const rock = reducedMotion.matches ? 0 : Math.sin(atlas.surveyTime*.15+a.phaseOffset)*.12*atlas.idleWeight;
      const rotX = clampPitch(config.rotX + a.localRotX + rock);
      const stageYaw = window.STELLAR_EVENTS?.stageViewYaw(config.stageAngle) || 0;
      const rotY = config.rotY + a.localRotY + a.phaseOffset * 0.4 + stageYaw;
      const highlighted = hoveredAgentId === a.id && config.showDetails && !config.isDragging;
      const dim = (a.curDim ?? 1.0) * (a.curActivityDim ?? 1.0) * (highlighted ? 1.16 : 1) * alpha;
      const isF = config.focusedId === a.id; const hPart = isF ? config.curHoverPart : 0; const hAmt = isF ? config.curHoverAmt : 0;
      const igniteNorm  = !still && a.igniteTimer >= 0 ? Math.min(1, a.igniteTimer / 2.2) : 0;
      const rebirthNorm = !still && a.rebirthTimer >= 0 ? Math.min(1, a.rebirthTimer / 3.2) : 0;
      const dailyNorm   = !still && a.dailyDissipateTimer >= 0 ? Math.min(1, a.dailyDissipateTimer / 3.5) : 0;
      maxIgnite = Math.max(maxIgnite, igniteNorm > 0 ? Math.sin(igniteNorm * 3.14) : 0);
      const tStar = a.flowTime + a.phaseOffset;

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
      gl.uniform1f(uStar.uFlowSpeed, config.volumeFlow * config.ribbonFlow);
      gl.uniform1f(uStar.uUnknown, a.curUnknown);
      const plane=a.atlasPlane??localDisk(a,Math.min(cw,ch),sScale);
      const uvPx=Math.min(cw,ch)*Math.max(sScale,.18);
      gl.uniform4f(uStar.uResetPlane,plane.c,plane.s,plane.tilt,plane.weeklyTilt);
      const shapeParams=a.clockPathParams ?? clockShapeParams(a,plane);
      const events=window.STELLAR_EVENTS;
      const streams=a.clockStreams;
      streams.fill(0);
      const fiveFlash=!still && a.clockFiveTimer>=0 ? a.clockFiveTimer/1.4 : 0;
      const weekFlash=!still && a.clockWeekTimer>=0 ? a.clockWeekTimer/1.8 : 0;
      const ends=[0,0,0,0];
      if(a.id!=='qoder') {
        if(a.curFiveHOrbKnown>.001)streams.set(events.clockStreamSamples(a.shape,false,a.curFiveHProg,shapeParams,uvPx),0);
        if(a.curWeeklyOrbKnown>.001)streams.set(events.clockStreamSamples(a.shape,true,a.curWeeklyProg,shapeParams,uvPx),18);
        if(fiveFlash>0 && streams[2]>0)ends.splice(0,2,streams[0],streams[1]);
        if(weekFlash>0 && streams[20]>0)ends.splice(2,2,streams[18],streams[19]);
      }
      gl.uniform3fv(uStar['uClockPoints[0]'],streams);
      gl.uniform4f(uStar.uClockEnds,...ends);
      gl.uniform2f(uStar.uClockFlash,fiveFlash,weekFlash);
      gl.uniform1f(uStar.uFiveHProg, a.curFiveHProg);
      gl.uniform1f(uStar.uWeeklyProg, a.curWeeklyProg);
      gl.uniform1f(uStar.uFiveHKnown, a.curFiveHOrbKnown);
      gl.uniform1f(uStar.uWeeklyKnown, a.curWeeklyOrbKnown);

      gl.uniform1i(uStar.uHoverPart, hPart);
      gl.uniform1f(uStar.uHoverAmt, hAmt);
      gl.uniform1f(uStar.uShape, a.shape);
      gl.uniform1f(uStar.uIgnite, igniteNorm);
      gl.uniform1f(uStar.uRebirth, rebirthNorm);
      gl.uniform2f(uStar.uRot, rotX, rotY);
      gl.uniform3fv(uStar.uColCore, a.palette.core);
      gl.uniform3fv(uStar.uColMid, a.palette.mid);
      gl.uniform3fv(uStar.uColOut, a.palette.outer);
      gl.bindVertexArray(emptyVao);
      gl.drawArrays(gl.TRIANGLES, 0, 3);

      gl.useProgram(progPart);
      gl.uniform2f(uPart.uRes, fboScene.w, fboScene.h);
      gl.uniform1f(uPart.uShape, a.shape);
      gl.uniform2f(uPart.uPlane,plane.c,plane.s);
      gl.uniform1f(uPart.uTime, tStar);
      gl.uniform2f(uPart.uStarOffset, a.curPosX, a.curPosY);
      gl.uniform1f(uPart.uStarScale, sScale);
      gl.uniform1f(uPart.uDimFactor, dim);
      gl.uniform1f(uPart.uWeekly, a.curWeekly);
      gl.uniform1f(uPart.uFiveH, a.curFiveH);
      gl.uniform1f(uPart.uTokens, a.curTokens);
      gl.uniform1f(uPart.uWeekTokens, a.curWeekTokens);
      gl.uniform1f(uPart.uRate, a.curRate);
      gl.uniform1f(uPart.uFlowSpeed, config.particleFlow);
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
    gl.uniform1f(uComp.uBloomStrength, (nVis > 1 ? 0.27 : 0.40) + 0.18 * maxIgnite);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }

  // Data control panel: preview-only manual overrides, separate from visual drawer.
  dataPanel = window.STELLAR_DATA_PANEL?.initDataPanel(window.STELLAR_BRIDGE);
  recentUsage = window.STELLAR_DATA_PANEL?.initRecentUsage((provider,signal) => recentReader(provider,signal), syncRecent);

  requestAnimationFrame(frame);
})();
