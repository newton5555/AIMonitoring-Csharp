(() => {
  'use strict';

  const canvas = document.getElementById('sky');
  const ctx = canvas.getContext('2d', { alpha: false });
  if (!ctx) return;

  const settings = window.STARRY_SETTINGS || {};
  const telemetry = window.STELLAR_TELEMETRY;
  const finite = (v, fb, min, max) => typeof v === 'number' && Number.isFinite(v) ? Math.max(min, Math.min(max, v)) : fb;
  const oneOf = (v, list, fb) => list.includes(v) ? v : fb;
  const clamp = (v, min, max) => Math.max(min, Math.min(max, v));
  const lerp = (a, b, k) => a + (b - a) * k;

  // Measured pixel centroids of the 3 hero star clusters in Van Gogh's 1889 Starry Night (2560x1975):
  // Seat 0: bright star beside the upper cypress flame; Seat 1: radiant Morning Star (Venus); Seat 2: bright star left of the moon.
  const STAR_SEATS = [
    { index: 0, label: '柏树侧上星', nx: 0.2236, ny: 0.1599, baseR: 0.056 },
    { index: 1, label: '金星主耀星', nx: 0.3305, ny: 0.5631, baseR: 0.088 },
    { index: 2, label: '右月伴亮星', nx: 0.7150, ny: 0.2277, baseR: 0.064 }
  ];

  const PALETTES = {
    codex: {
      name: 'Codex', shortName: 'Codex', dotHex: '#54e6ff',
      core: [222, 252, 255], mid: [52, 222, 255], outer: [20, 108, 226], spark: [130, 246, 255]
    },
    claude: {
      name: 'Claude Code', shortName: 'Claude', dotHex: '#ffe052',
      core: [255, 250, 206], mid: [255, 224, 62], outer: [242, 138, 28], spark: [255, 242, 110]
    },
    antigravity: {
      name: 'Antigravity', shortName: 'Antigravity', dotHex: '#a7aeff',
      core: [244, 246, 255], mid: [142, 156, 255], outer: [68, 76, 210], spark: [184, 194, 255],
      prismatic: [[255, 108, 92], [255, 214, 64], [84, 218, 138], [92, 168, 255]]
    }
  };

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
    antigravity: `<defs>
      <clipPath id="agyStarClipSn"><path d="M32 5 C34.8 21.2 42.8 29.2 59 32 C42.8 34.8 34.8 42.8 32 59 C29.2 42.8 21.2 34.8 5 32 C21.2 29.2 29.2 21.2 32 5 Z"/></clipPath>
      <radialGradient id="agyRedSn" cx="50%" cy="8%" r="58%"><stop offset="0%" stop-color="#EA4335"/><stop offset="65%" stop-color="#EA4335" stop-opacity="0.72"/><stop offset="100%" stop-color="#EA4335" stop-opacity="0"/></radialGradient>
      <radialGradient id="agyYelSn" cx="8%" cy="50%" r="58%"><stop offset="0%" stop-color="#FBBC04"/><stop offset="62%" stop-color="#FBBC04" stop-opacity="0.78"/><stop offset="100%" stop-color="#FBBC04" stop-opacity="0"/></radialGradient>
      <radialGradient id="agyGrnSn" cx="50%" cy="92%" r="58%"><stop offset="0%" stop-color="#34A853"/><stop offset="62%" stop-color="#34A853" stop-opacity="0.78"/><stop offset="100%" stop-color="#34A853" stop-opacity="0"/></radialGradient>
      <radialGradient id="agyBluSn" cx="90%" cy="50%" r="66%"><stop offset="0%" stop-color="#4285F4"/><stop offset="65%" stop-color="#4285F4" stop-opacity="0.88"/><stop offset="100%" stop-color="#4285F4" stop-opacity="0"/></radialGradient>
    </defs>
    <g clip-path="url(#agyStarClipSn)">
      <rect x="0" y="0" width="64" height="64" fill="#4285F4"/>
      <rect x="0" y="0" width="64" height="64" fill="url(#agyRedSn)"/>
      <rect x="0" y="0" width="64" height="64" fill="url(#agyYelSn)"/>
      <rect x="0" y="0" width="64" height="64" fill="url(#agyGrnSn)"/>
      <rect x="0" y="0" width="64" height="64" fill="url(#agyBluSn)"/>
    </g>`
  };

  function makeAgentState(id, phaseOffset) {
    const p = PALETTES[id];
    return {
      id, name: p.name, shortName: p.shortName, dotHex: p.dotHex, palette: p,
      weeklyRemainingPct: null, fiveHourRemainingPct: null,
      todayTotalTokens: null, weeklyTotalTokens: null,
      recentRateNorm: null, activity: 'unknown',
      fiveHourResetsAt: null, weeklyResetsAt: null,
      fiveHourRemainingMin: null, weeklyRemainingHours: null,
      quotaSource: null, quotaPlan: null, quotaAccountVerified: null,
      curWeekly: 0.65, curFiveH: 0.55, curTokens: 0.3, curWeekTokens: 0.3,
      curUnknown: 0, curFlowSpeed: 1.0,
      curFiveHProg: 0.35, curWeeklyProg: 0.45,
      curFiveHKnown: 1.0, curWeeklyKnown: 1.0,
      curDim: 1.0, curFocusBoost: 0.0,
      phaseOffset, spinAngle: phaseOffset
    };
  }

  const AGENTS = {
    codex: makeAgentState('codex', 0.2),
    claude: makeAgentState('claude', 2.4),
    antigravity: makeAgentState('antigravity', 4.6)
  };

  const PRESETS = {
    balanced: {
      codex: { weeklyRemainingPct: 78, fiveHourRemainingPct: 66, todayTotalTokens: 4200000, weeklyTotalTokens: 25100000, recentRateNorm: 0.52, activity: 'working', fiveMin: 112, weekHr: 84 },
      claude: { weeklyRemainingPct: 64, fiveHourRemainingPct: 42, todayTotalTokens: 2600000, weeklyTotalTokens: 16400000, recentRateNorm: 0.30, activity: 'waiting', fiveMin: 168, weekHr: 102 },
      antigravity: { weeklyRemainingPct: 91, fiveHourRemainingPct: 86, todayTotalTokens: 1850000, weeklyTotalTokens: 11200000, recentRateNorm: 0.44, activity: 'working', fiveMin: 74, weekHr: 52 }
    },
    burst: {
      codex: { weeklyRemainingPct: 94, fiveHourRemainingPct: 92, todayTotalTokens: 14500000, weeklyTotalTokens: 64000000, recentRateNorm: 0.94, activity: 'working', fiveMin: 38, weekHr: 42 },
      claude: { weeklyRemainingPct: 82, fiveHourRemainingPct: 76, todayTotalTokens: 9800000, weeklyTotalTokens: 42000000, recentRateNorm: 0.85, activity: 'working', fiveMin: 85, weekHr: 60 },
      antigravity: { weeklyRemainingPct: 88, fiveHourRemainingPct: 89, todayTotalTokens: 11200000, weeklyTotalTokens: 49500000, recentRateNorm: 0.90, activity: 'working', fiveMin: 55, weekHr: 30 }
    },
    low: {
      codex: { weeklyRemainingPct: 36, fiveHourRemainingPct: 14, todayTotalTokens: 19200000, weeklyTotalTokens: 92000000, recentRateNorm: 0.16, activity: 'waiting', fiveMin: 18, weekHr: 140 },
      claude: { weeklyRemainingPct: 24, fiveHourRemainingPct: 8, todayTotalTokens: 11400000, weeklyTotalTokens: 58000000, recentRateNorm: 0.08, activity: 'idle', fiveMin: 11, weekHr: 155 },
      antigravity: { weeklyRemainingPct: 52, fiveHourRemainingPct: 28, todayTotalTokens: 7300000, weeklyTotalTokens: 34000000, recentRateNorm: 0.22, activity: 'working', fiveMin: 44, weekHr: 118 }
    },
    unknown: {
      codex: { weeklyRemainingPct: null, fiveHourRemainingPct: null, todayTotalTokens: null, weeklyTotalTokens: null, recentRateNorm: null, activity: 'unknown', fiveMin: null, weekHr: null },
      claude: { weeklyRemainingPct: null, fiveHourRemainingPct: null, todayTotalTokens: null, weeklyTotalTokens: null, recentRateNorm: null, activity: 'unknown', fiveMin: null, weekHr: null },
      antigravity: { weeklyRemainingPct: null, fiveHourRemainingPct: null, todayTotalTokens: null, weeklyTotalTokens: null, recentRateNorm: null, activity: 'unknown', fiveMin: null, weekHr: null }
    }
  };

  const config = {
    agentSlots: telemetry.normalizeAgentSlots(settings.agentSlots),
    starScale: finite(settings.starScale, 1.0, 0.7, 1.35),
    offsetY: finite(settings.offsetY, 0.28, 0.0, 0.65),
    nightRichness: finite(settings.nightRichness, 0.45, 0.0, 1.0),
    particleDensity: finite(settings.particleDensity, 0.85, 0.25, 1.2),
    animSpeed: finite(settings.animSpeed, 1.0, 0.3, 2.0),
    mouseMode: oneOf(settings.mouseMode, ['attract', 'repel', 'off'], 'attract'),
    quality: oneOf(settings.quality, ['low', 'high', 'ultra'], 'high'),
    fpsLimit: finite(settings.fps, 30, 1, 60),
    showSummary: settings.showSummary !== false,
    showDetails: settings.showDetails !== false,
    showIcons: settings.showIcons !== false,
    preset: oneOf(settings.preset, ['balanced', 'burst', 'low', 'unknown'], 'balanced'),
    focusedId: null,
    hoverPart: 0,
    curHoverPart: 0,
    curHoverAmt: 0,
    mouseX: 0.5,
    mouseY: 0.5,
    mouseActive: 0,
    mouseTargetActive: 0,
    modeLabel: '示例演示'
  };

  function mulberry32(seed) {
    let a = seed >>> 0;
    return () => {
      a = (a + 0x6D2B79F5) >>> 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  const rgb = (c, alpha = 1) => `rgba(${c[0] | 0},${c[1] | 0},${c[2] | 0},${alpha.toFixed(3)})`;
  const mixCol = (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
  const smoothstep = (e0, e1, x) => {
    const t = clamp((x - e0) / (e1 - e0), 0, 1);
    return t * t * (3 - 2 * t);
  };

  const QUALITY_PRESETS = {
    low: { maxDpr: 1.0, maxW: 1920, maxH: 1080, sparksPerStar: 150, motes: 70 },
    high: { maxDpr: 1.5, maxW: 2560, maxH: 1440, sparksPerStar: 210, motes: 105 },
    ultra: { maxDpr: 2.0, maxW: 3840, maxH: 2160, sparksPerStar: 280, motes: 140 }
  };

  let viewW = 1, viewH = 1, renderDpr = 1;
  let coverRect = { x: 0, y: 0, w: 1920, h: 1080 };
  let backdropCanvas = null;
  let starSparks = [];
  let driftingMotes = [];

  const bgImg = new Image();
  let bgLoaded = false;

  function computeCoverRect(imgW, imgH, w, h) {
    const scale = Math.max(w / imgW, h / imgH);
    const drawW = imgW * scale;
    const drawH = imgH * scale;
    const x = (w - drawW) * 0.5;
    const y = (h - drawH) * clamp(config.offsetY, 0, 1);
    return { x, y, w: drawW, h: drawH };
  }

  function imgNormToCanvas(nx, ny) {
    return {
      x: coverRect.x + nx * coverRect.w,
      y: coverRect.y + ny * coverRect.h
    };
  }

  function bakeBackdrop() {
    const c = document.createElement('canvas');
    c.width = viewW;
    c.height = viewH;
    const g = c.getContext('2d', { alpha: false });

    if (bgLoaded && bgImg.naturalWidth > 0) {
      coverRect = computeCoverRect(bgImg.naturalWidth, bgImg.naturalHeight, viewW, viewH);
      const rich = config.nightRichness;
      const bright = 1.0 - rich * 0.14;
      const contrast = 1.0 + rich * 0.24;
      const saturate = 1.0 + rich * 0.34;
      g.filter = `brightness(${bright.toFixed(2)}) contrast(${contrast.toFixed(2)}) saturate(${saturate.toFixed(2)})`;
      g.drawImage(bgImg, coverRect.x, coverRect.y, coverRect.w, coverRect.h);
      g.filter = 'none';

      // Subtle cool midnight depth + soft framing vignette
      if (rich > 0.02) {
        g.fillStyle = `rgba(4, 14, 46, ${(rich * 0.16).toFixed(3)})`;
        g.fillRect(0, 0, viewW, viewH);
      }
      const vig = g.createRadialGradient(
        viewW * 0.50, viewH * 0.45, Math.min(viewW, viewH) * 0.28,
        viewW * 0.50, viewH * 0.48, Math.hypot(viewW, viewH) * 0.58
      );
      vig.addColorStop(0, 'rgba(0,0,0,0)');
      vig.addColorStop(0.75, `rgba(2,6,22,${(0.10 + rich * 0.14).toFixed(3)})`);
      vig.addColorStop(1, `rgba(1,4,14,${(0.24 + rich * 0.26).toFixed(3)})`);
      g.fillStyle = vig;
      g.fillRect(0, 0, viewW, viewH);
    } else {
      coverRect = computeCoverRect(2560, 1975, viewW, viewH);
      const grad = g.createLinearGradient(0, 0, 0, viewH);
      grad.addColorStop(0, '#040c29');
      grad.addColorStop(1, '#0d3484');
      g.fillStyle = grad;
      g.fillRect(0, 0, viewW, viewH);
    }
    backdropCanvas = c;
  }

  function initDynamicParticles(q) {
    const rng = mulberry32(188906);
    starSparks = [];
    for (let i = 0; i < q.sparksPerStar; i++) {
      // Golden-ratio rank guarantees uniform 0..1 distribution across active 5h quota %
      const rank = (i * 0.61803398875) % 1;
      starSparks.push({
        rank,
        angle: rng() * Math.PI * 2,
        radial: 0.14 + Math.pow(rng(), 0.72) * 0.96,
        speed: (0.22 + rng() * 0.44) * (rng() > 0.16 ? 1 : -0.6),
        size: 0.9 + rng() * 2.1,
        twinklePhase: rng() * Math.PI * 2,
        warmShift: rng()
      });
    }

    driftingMotes = [];
    for (let i = 0; i < q.motes; i++) {
      driftingMotes.push({
        x: rng(),
        y: rng(),
        vx: 0.005 + rng() * 0.012,
        vy: (rng() - 0.5) * 0.006,
        ox: 0,
        oy: 0,
        size: 1.2 + rng() * 2.4,
        isGold: rng() > 0.34,
        phase: rng() * Math.PI * 2
      });
    }
  }

  function resize(force = false) {
    const cw = Math.max(1, canvas.clientWidth || window.innerWidth || 1280);
    const ch = Math.max(1, canvas.clientHeight || window.innerHeight || 720);
    const q = QUALITY_PRESETS[config.quality] || QUALITY_PRESETS.high;
    renderDpr = Math.min(window.devicePixelRatio || 1, q.maxDpr, q.maxW / cw, q.maxH / ch);
    const nextW = Math.max(320, Math.floor(cw * renderDpr));
    const nextH = Math.max(240, Math.floor(ch * renderDpr));
    if (!force && nextW === viewW && nextH === viewH && backdropCanvas) return;
    viewW = nextW;
    viewH = nextH;
    canvas.width = viewW;
    canvas.height = viewH;
    bakeBackdrop();
    initDynamicParticles(q);
    document.getElementById('resReadout').textContent = `Canvas: ${viewW}×${viewH}`;
    renderFrame(0);
  }

  // Natural flow tangent following the real painting's central swirl & wind waves
  function skyFlowAngle(nx, ny) {
    let vx = 1.0;
    let vy = 0.20 * Math.cos(nx * 6.4) - 0.12 * Math.sin(ny * 7.0);
    const dx = nx - 0.495;
    const dy = (ny - 0.370) * 1.15;
    const d = Math.hypot(dx, dy);
    const w = Math.exp(-d * d * 24.0);
    const sx = -dy - dx * 0.25;
    const sy = dx - dy * 0.25;
    const sl = Math.hypot(sx, sy) || 1;
    vx = lerp(vx, sx / sl, w * 0.92);
    vy = lerp(vy, sy / sl, w * 0.92);
    return Math.atan2(vy, vx);
  }

  function drawAgentStarCluster(seat, a, simTime) {
    const pos = imgNormToCanvas(seat.nx, seat.ny);
    const cx = pos.x;
    const cy = pos.y;
    const unit = Math.min(coverRect.w, coverRect.h);

    const hPart = config.focusedId === a.id ? config.curHoverPart : 0;
    const hAmt = config.focusedId === a.id ? config.curHoverAmt : 0;
    const weekHi = hPart === 1 ? hAmt : 0;
    const fiveHi = hPart === 2 ? hAmt : 0;
    const tokInHi = hPart === 3 ? hAmt : 0;
    const tokOutHi = hPart === 4 ? hAmt : 0;
    const fResetHi = hPart === 5 ? hAmt : 0;
    const wResetHi = hPart === 6 ? hAmt : 0;

    // Weekly quota scales the painted starlight halo & brushstroke shimmer radius smoothly
    const weekScale = 0.72 + 0.42 * Math.pow(clamp(a.curWeekly, 0, 1), 0.7);
    const focusBoost = 1 + 0.10 * a.curFocusBoost + 0.08 * weekHi;
    const starR = seat.baseR * unit * config.starScale * weekScale * focusBoost;
    const dim = a.curDim * (1 - 0.32 * a.curUnknown);

    const desat = [155, 178, 216];
    const cCore = mixCol(a.palette.core, [224, 232, 246], a.curUnknown * 0.45);
    const cMid = mixCol(a.palette.mid, desat, a.curUnknown * 0.52);
    const cOut = mixCol(a.palette.outer, [78, 102, 152], a.curUnknown * 0.55);
    const cSpark = mixCol(a.palette.spark, [190, 210, 240], a.curUnknown * 0.48);

    ctx.save();
    ctx.globalCompositeOperation = 'lighter';

    // 1. Soft atmospheric star tint blended directly over Van Gogh's painted star (preserving underlying strokes!)
    const lum = (0.30 + 0.45 * Math.pow(clamp(a.curFiveH, 0, 1), 0.8)) * dim;
    const aura = ctx.createRadialGradient(cx, cy, 0, cx, cy, starR * 1.45);
    aura.addColorStop(0.0, rgb(cCore, clamp(0.42 * lum + 0.14 * weekHi, 0, 0.85)));
    aura.addColorStop(0.28, rgb(cMid, clamp(0.28 * lum + 0.16 * weekHi, 0, 0.75)));
    aura.addColorStop(0.65, rgb(cOut, clamp(0.14 * lum + 0.10 * weekHi, 0, 0.55)));
    aura.addColorStop(1.0, rgb(cOut, 0));
    ctx.fillStyle = aura;
    ctx.beginPath();
    ctx.arc(cx, cy, starR * 1.45, 0, Math.PI * 2);
    ctx.fill();

    // 2. Subtle rotating luminous brushstroke arcs aligned with the painting's circular star halo (weekly quota)
    ctx.lineCap = 'round';
    const arcCount = 26;
    for (let i = 0; i < arcCount; i++) {
      const band = (i * 0.61803398875) % 1;
      const rr = starR * (0.44 + band * 0.72);
      const dir = i % 2 === 0 ? 1 : -1;
      const ang = i * 2.39996 + a.spinAngle * (0.95 - 0.35 * band) * dir;
      const span = 0.24 + 0.10 * Math.sin(i * 1.7);
      let strokeCol = band < 0.35 ? cCore : cMid;
      if (a.palette.prismatic && i % 3 === 0 && a.curUnknown < 0.7) {
        const pCol = a.palette.prismatic[i % a.palette.prismatic.length];
        strokeCol = mixCol(strokeCol, pCol, 0.55);
      }
      const shimmer = 0.65 + 0.35 * Math.sin(simTime * 1.5 + i);
      const alpha = clamp((0.14 + 0.24 * clamp(a.curWeekly, 0.1, 1) + weekHi * 0.36) * shimmer * dim, 0, 0.72);
      ctx.strokeStyle = rgb(strokeCol, alpha);
      ctx.lineWidth = Math.max(1.5, starR * (0.042 - 0.015 * band) * (1 + 0.35 * weekHi));
      ctx.beginPath();
      ctx.arc(cx, cy, rr, ang - span * 0.5, ang + span * 0.5);
      ctx.stroke();
    }

    // 3. Swirling 863123048-style Starry Night Sparkle Swarm (visualizes 5h remaining quota!)
    const activeThreshold = clamp(a.curFiveH, 0, 1);
    const sparkCount = Math.max(60, Math.round(starSparks.length * clamp(config.particleDensity, 0.25, 1.2)));
    for (let i = 0; i < sparkCount; i++) {
      const sp = starSparks[i];
      const active = activeThreshold <= 0.005 ? 0 : smoothstep(activeThreshold * 1.08, activeThreshold * 1.08 - 0.10, sp.rank);
      const tokenPulse = sp.radial < 0.62 ? tokInHi : tokOutHi;
      const orbAng = sp.angle + a.spinAngle * sp.speed * (1 + 0.70 * fiveHi * active);
      const dist = starR * (0.18 + sp.radial * (0.96 + 0.18 * a.curTokens + 0.12 * weekHi));
      const sx = cx + Math.cos(orbAng) * dist;
      const sy = cy + Math.sin(orbAng) * dist;
      const twinkle = 0.60 + 0.40 * Math.sin(simTime * (2.2 + sp.speed * 2) + sp.twinklePhase);

      const dotAlpha = active > 0.05
        ? clamp((0.46 + 0.52 * active + 0.45 * fiveHi + 0.42 * tokenPulse) * twinkle * dim, 0, 1)
        : clamp((0.06 + 0.05 * fiveHi) * twinkle * dim, 0, 0.16);
      const dotSize = sp.size * renderDpr * (0.52 + 0.68 * active + 0.54 * fiveHi * active + 0.42 * tokenPulse);
      const dotCol = active > 0.5
        ? mixCol(cSpark, [255, 252, 224], 0.32 * sp.warmShift + 0.45 * fiveHi)
        : cOut;

      ctx.fillStyle = rgb(dotCol, dotAlpha);
      ctx.beginPath();
      ctx.arc(sx, sy, dotSize, 0, Math.PI * 2);
      ctx.fill();
    }

    // 4. Orbiting Companion Starlets (5h & Weekly reset progression when known)
    const orbits = [
      { known: a.curFiveHKnown, prog: a.curFiveHProg, mult: 1.04, col: [255, 246, 178], hi: fResetHi },
      { known: a.curWeeklyKnown, prog: a.curWeeklyProg, mult: 1.24, col: cMid, hi: wResetHi }
    ];
    for (const orb of orbits) {
      if (orb.known < 0.05) continue;
      const rr = starR * orb.mult;
      if (orb.hi > 0.02) {
        ctx.strokeStyle = rgb(orb.col, 0.36 * orb.hi * orb.known);
        ctx.lineWidth = Math.max(1.2, 1.5 * renderDpr);
        ctx.setLineDash([4 * renderDpr, 6 * renderDpr]);
        ctx.beginPath();
        ctx.arc(cx, cy, rr, 0, Math.PI * 2);
        ctx.stroke();
        ctx.setLineDash([]);
      }
      const oAng = -Math.PI * 0.5 + orb.prog * Math.PI * 2;
      const ox = cx + Math.cos(oAng) * rr;
      const oy = cy + Math.sin(oAng) * rr;
      const pR = Math.max(2.6, 3.6 * renderDpr * (1 + 0.45 * orb.hi));
      ctx.fillStyle = rgb(orb.col, clamp((0.72 + 0.28 * orb.hi) * orb.known * dim, 0, 1));
      ctx.beginPath();
      ctx.arc(ox, oy, pR, 0, Math.PI * 2);
      ctx.fill();
    }

    ctx.restore();
  }

  function drawDriftingMotes(simTime, dt) {
    const mMode = config.mouseMode;
    const mDir = mMode === 'attract' ? 1 : mMode === 'repel' ? -1 : 0;
    const total = Math.max(15, Math.round(driftingMotes.length * clamp(config.particleDensity, 0.25, 1.2)));
    ctx.save();
    ctx.globalCompositeOperation = 'lighter';
    for (let i = 0; i < total; i++) {
      const m = driftingMotes[i];
      const flow = skyFlowAngle(clamp(m.x, 0, 1), clamp(m.y, 0, 1));
      const speed = config.animSpeed * dt;
      m.x += (Math.cos(flow) * m.vx + m.ox) * speed;
      m.y += (Math.sin(flow) * 0.008 + m.vy + m.oy) * speed;
      m.ox *= 0.94;
      m.oy *= 0.94;

      if (mDir !== 0 && config.mouseActive > 0.02) {
        const dx = config.mouseX - m.x;
        const dy = config.mouseY - m.y;
        const d2 = dx * dx + dy * dy;
        if (d2 < 0.032 && d2 > 1e-6) {
          const push = (1 - d2 / 0.032) * 0.08 * config.mouseActive * mDir;
          m.ox += dx * push;
          m.oy += dy * push;
        }
      }

      if (m.x > 1.03) m.x = -0.02;
      if (m.x < -0.03) m.x = 1.02;
      if (m.y > 1.03) m.y = -0.02;
      if (m.y < -0.03) m.y = 1.02;

      const glow = 0.45 + 0.55 * Math.sin(simTime * 2.0 + m.phase);
      const px = m.x * viewW;
      const py = m.y * viewH;
      const r = m.size * renderDpr * (0.75 + 0.35 * glow);
      const col = m.isGold ? [255, 240, 74] : [86, 232, 255];

      const g = ctx.createRadialGradient(px, py, 0, px, py, r * 2.8);
      g.addColorStop(0, rgb(col, 0.82 * glow));
      g.addColorStop(0.45, rgb(col, 0.28 * glow));
      g.addColorStop(1, rgb(col, 0));
      ctx.fillStyle = g;
      ctx.beginPath();
      ctx.arc(px, py, r * 2.8, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }

  function applyPreset(name) {
    const p = PRESETS[name] || PRESETS.balanced;
    config.preset = name;
    const now = Date.now();
    for (const id of Object.keys(AGENTS)) {
      const s = p[id];
      const a = AGENTS[id];
      a.weeklyRemainingPct = s.weeklyRemainingPct;
      a.fiveHourRemainingPct = s.fiveHourRemainingPct;
      a.todayTotalTokens = s.todayTotalTokens;
      a.weeklyTotalTokens = s.weeklyTotalTokens;
      a.recentRateNorm = s.recentRateNorm;
      a.activity = s.activity;
      a.fiveHourResetsAt = s.fiveMin === null ? null : new Date(now + s.fiveMin * 60000).toISOString();
      a.weeklyResetsAt = s.weekHr === null ? null : new Date(now + s.weekHr * 3600000).toISOString();
      a.fiveHourRemainingMin = s.fiveMin;
      a.weeklyRemainingHours = s.weekHr;
      a.quotaSource = name === 'unknown' ? null : 'demo-preview';
    }
    config.modeLabel = name === 'unknown' ? '待机未知（演示）' : '原画星夜 · 纯前端演示';
    renderHud();
  }

  function applyBackendSnapshot(snapshot) {
    if (!snapshot || !snapshot.agents) return false;
    const now = Date.now();
    for (const id of Object.keys(AGENTS)) {
      const d = snapshot.agents[id];
      if (!d) continue;
      const a = AGENTS[id];
      a.weeklyRemainingPct = typeof d.weeklyRemainingPct === 'number' ? d.weeklyRemainingPct : null;
      a.fiveHourRemainingPct = typeof d.fiveHourRemainingPct === 'number' ? d.fiveHourRemainingPct : null;
      a.todayTotalTokens = d.todayTotalTokens ?? null;
      a.weeklyTotalTokens = d.weeklyTotalTokens ?? null;
      a.recentRateNorm = typeof d.recentRateNorm === 'number' ? d.recentRateNorm : null;
      a.activity = d.activity || 'unknown';
      a.fiveHourResetsAt = d.fiveHourResetsAt || null;
      a.weeklyResetsAt = d.weeklyResetsAt || null;
      a.fiveHourRemainingMin = a.fiveHourResetsAt ? (Date.parse(a.fiveHourResetsAt) - now) / 60000 : null;
      a.weeklyRemainingHours = a.weeklyResetsAt ? (Date.parse(a.weeklyResetsAt) - now) / 3600000 : null;
      a.quotaSource = d.quotaSource || null;
      a.quotaPlan = d.quotaPlan || null;
      a.quotaAccountVerified = d.quotaAccountVerified ?? null;
    }
    config.modeLabel = '外部遥测帧';
    renderHud();
    return true;
  }

  const emblemRoot = document.getElementById('emblems');
  const emblemEls = {};
  for (const id of Object.keys(AGENTS)) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 64 64');
    svg.classList.add('star-emblem');
    if (id === 'antigravity') svg.classList.add('emblem-multicolor');
    svg.style.color = AGENTS[id].dotHex;
    svg.innerHTML = BRAND_SVGS[id];
    emblemRoot.appendChild(svg);
    emblemEls[id] = svg;
  }

  function formatRemainMinutes(min) {
    if (typeof min !== 'number' || !Number.isFinite(min)) return '未知';
    const m = Math.max(0, Math.round(min));
    if (m < 60) return `${m} 分钟`;
    return `${Math.floor(m / 60)}h ${m % 60}m`;
  }
  function formatRemainHours(hr) {
    if (typeof hr !== 'number' || !Number.isFinite(hr)) return '未知';
    const h = Math.max(0, hr);
    if (h < 24) return `${Math.round(h)} 小时`;
    const d = Math.floor(h / 24);
    const rem = Math.round(h % 24);
    return `${d} 天 ${rem} 小时`;
  }
  const formatActivity = act => ({ working: '工作中', idle: '空闲中', waiting: '等待中', unknown: '未知' })[act] || '未知';

  function visiblePairs() {
    const out = [];
    for (let i = 0; i < STAR_SEATS.length; i++) {
      const id = config.agentSlots[i];
      if (id && id !== 'none' && AGENTS[id]) out.push({ seat: STAR_SEATS[i], agent: AGENTS[id] });
    }
    return out;
  }

  function renderHud() {
    const rowsEl = document.getElementById('agentSummaryRows');
    const pairs = visiblePairs();
    rowsEl.innerHTML = '';
    for (const { agent: a } of pairs) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'agent-line' + (config.focusedId === a.id ? ' focused' : '');
      const wTxt = a.weeklyRemainingPct === null ? '未知' : `${Math.round(a.weeklyRemainingPct)}%`;
      const fTxt = a.fiveHourRemainingPct === null ? '未知' : `${Math.round(a.fiveHourRemainingPct)}%`;
      const tTxt = telemetry.formatTokens(a.todayTotalTokens);
      btn.innerHTML = `
        <span class="name"><span class="dot" style="background:${a.dotHex};box-shadow:0 0 6px ${a.dotHex}"></span>${a.shortName}</span>
        <strong class="${a.weeklyRemainingPct === null ? 'muted' : ''}">${wTxt}</strong>
        <strong class="${a.fiveHourRemainingPct === null ? 'muted' : ''}">${fTxt}</strong>
        <strong class="${a.todayTotalTokens === null ? 'muted' : ''}">${tTxt}</strong>`;
      btn.addEventListener('click', () => {
        if (!config.showDetails) return;
        config.focusedId = (config.focusedId === a.id) ? null : a.id;
        config.hoverPart = 0;
        renderHud();
      });
      rowsEl.appendChild(btn);
    }
    updatePopover();
    syncSimSliders();
  }

  function updatePopover() {
    const pop = document.getElementById('starPopover');
    const visibleIds = visiblePairs().map(p => p.agent.id);
    if (!config.showDetails || !config.focusedId || !visibleIds.includes(config.focusedId)) {
      pop.classList.remove('visible');
      return;
    }
    const a = AGENTS[config.focusedId];
    pop.classList.add('visible');
    document.getElementById('popTitle').innerHTML = `<span class="dot" style="background:${a.dotHex};box-shadow:0 0 7px ${a.dotHex}"></span>${a.name}`;
    document.getElementById('popNote').textContent = `${config.modeLabel} · 点击天空空白处收起卡片`;
    document.getElementById('pWeekly').textContent = a.weeklyRemainingPct === null ? '未知' : `${Math.round(a.weeklyRemainingPct)}%`;
    document.getElementById('pFiveH').textContent = a.fiveHourRemainingPct === null ? '未知' : `${Math.round(a.fiveHourRemainingPct)}%`;
    document.getElementById('pTokens').textContent = telemetry.formatTokens(a.todayTotalTokens);
    document.getElementById('pWeekTokens').textContent = telemetry.formatTokens(a.weeklyTotalTokens);
    document.getElementById('pFiveHReset').textContent = formatRemainMinutes(a.fiveHourRemainingMin);
    document.getElementById('pWeeklyReset').textContent = formatRemainHours(a.weeklyRemainingHours);
    document.getElementById('pState').textContent = formatActivity(a.activity);
  }

  function activeEditTarget() {
    if (config.focusedId && AGENTS[config.focusedId]) return AGENTS[config.focusedId];
    const first = visiblePairs()[0];
    return first ? first.agent : AGENTS.codex;
  }

  function syncSimSliders() {
    const target = activeEditTarget();
    const fVal = target.fiveHourRemainingPct === null ? 0 : Math.round(target.fiveHourRemainingPct);
    const wVal = target.weeklyRemainingPct === null ? 0 : Math.round(target.weeklyRemainingPct);
    document.getElementById('simQuotaLabel').textContent = `微调 ${target.shortName} 5h 额度`;
    document.getElementById('uiSimFiveH').value = String(fVal);
    document.getElementById('vSimFiveH').textContent = `${fVal}%`;
    document.getElementById('uiSimWeekly').value = String(wVal);
    document.getElementById('vSimWeekly').textContent = `${wVal}%`;
  }

  function syncDrawerUI() {
    document.body.classList.toggle('show-summary', config.showSummary);
    document.getElementById('uiSlot1').value = config.agentSlots[0];
    document.getElementById('uiSlot2').value = config.agentSlots[1];
    document.getElementById('uiSlot3').value = config.agentSlots[2];
    document.getElementById('uiShowSummary').checked = config.showSummary;
    document.getElementById('uiShowIcons').checked = config.showIcons;
    document.getElementById('uiShowDetails').checked = config.showDetails;
    document.getElementById('uiNightRichness').value = String(Math.round(config.nightRichness * 100));
    document.getElementById('vNightRichness').textContent = `${Math.round(config.nightRichness * 100)}%`;
    document.getElementById('uiOffsetY').value = String(Math.round(config.offsetY * 100));
    document.getElementById('vOffsetY').textContent = `${Math.round(config.offsetY * 100)}%`;
    document.getElementById('uiStarScale').value = String(Math.round(config.starScale * 100));
    document.getElementById('vStarScale').textContent = `${Math.round(config.starScale * 100)}%`;
    document.getElementById('uiDensity').value = String(Math.round(config.particleDensity * 100));
    document.getElementById('vDensity').textContent = `${Math.round(config.particleDensity * 100)}%`;
    document.getElementById('uiSpeed').value = config.animSpeed.toFixed(1);
    document.getElementById('vSpeed').textContent = `${config.animSpeed.toFixed(1)}x`;
    document.getElementById('uiMouse').value = config.mouseMode;
    document.getElementById('uiQuality').value = config.quality;
    document.querySelectorAll('#presetGrid .chip-btn').forEach(btn => {
      btn.classList.toggle('active', btn.dataset.preset === config.preset);
    });
    syncSimSliders();
  }

  document.getElementById('popClose').addEventListener('click', () => {
    config.focusedId = null;
    config.hoverPart = 0;
    renderHud();
  });

  document.querySelectorAll('#popGrid .pop-cell').forEach(cell => {
    cell.addEventListener('pointerenter', () => {
      config.hoverPart = Number(cell.dataset.part) || 0;
      document.querySelectorAll('#popGrid .pop-cell').forEach(c => c.classList.toggle('active', c === cell));
    });
    cell.addEventListener('pointerleave', () => {
      config.hoverPart = 0;
      cell.classList.remove('active');
    });
  });

  document.getElementById('drawerToggle').addEventListener('click', () => {
    document.body.classList.toggle('drawer-open');
  });

  [0, 1, 2].forEach(idx => {
    document.getElementById(`uiSlot${idx + 1}`).addEventListener('change', e => {
      config.agentSlots = telemetry.changeAgentSlot(config.agentSlots, idx, e.target.value);
      syncDrawerUI();
      renderHud();
    });
  });

  document.querySelectorAll('#presetGrid .chip-btn').forEach(btn => {
    btn.addEventListener('click', () => {
      applyPreset(btn.dataset.preset);
      syncDrawerUI();
    });
  });

  document.getElementById('uiSimFiveH').addEventListener('input', e => {
    const val = Number(e.target.value);
    const t = activeEditTarget();
    t.fiveHourRemainingPct = val;
    if (t.weeklyRemainingPct === null) t.weeklyRemainingPct = 70;
    if (t.activity === 'unknown') t.activity = 'working';
    config.modeLabel = '手动模拟调控';
    document.getElementById('vSimFiveH').textContent = `${val}%`;
    renderHud();
  });

  document.getElementById('uiSimWeekly').addEventListener('input', e => {
    const val = Number(e.target.value);
    const t = activeEditTarget();
    t.weeklyRemainingPct = val;
    if (t.fiveHourRemainingPct === null) t.fiveHourRemainingPct = 60;
    if (t.activity === 'unknown') t.activity = 'working';
    config.modeLabel = '手动模拟调控';
    document.getElementById('vSimWeekly').textContent = `${val}%`;
    renderHud();
  });

  document.getElementById('uiShowSummary').addEventListener('change', e => {
    config.showSummary = e.target.checked;
    document.body.classList.toggle('show-summary', config.showSummary);
  });
  document.getElementById('uiShowIcons').addEventListener('change', e => { config.showIcons = e.target.checked; });
  document.getElementById('uiShowDetails').addEventListener('change', e => {
    config.showDetails = e.target.checked;
    if (!config.showDetails) config.focusedId = null;
    renderHud();
  });
  document.getElementById('uiNightRichness').addEventListener('input', e => {
    config.nightRichness = Number(e.target.value) / 100;
    document.getElementById('vNightRichness').textContent = `${e.target.value}%`;
    bakeBackdrop();
    renderFrame(0);
  });
  document.getElementById('uiOffsetY').addEventListener('input', e => {
    config.offsetY = Number(e.target.value) / 100;
    document.getElementById('vOffsetY').textContent = `${e.target.value}%`;
    bakeBackdrop();
    renderFrame(0);
  });
  document.getElementById('uiStarScale').addEventListener('input', e => {
    config.starScale = Number(e.target.value) / 100;
    document.getElementById('vStarScale').textContent = `${e.target.value}%`;
  });
  document.getElementById('uiDensity').addEventListener('input', e => {
    config.particleDensity = Number(e.target.value) / 100;
    document.getElementById('vDensity').textContent = `${e.target.value}%`;
  });
  document.getElementById('uiSpeed').addEventListener('input', e => {
    config.animSpeed = Number(e.target.value);
    document.getElementById('vSpeed').textContent = `${config.animSpeed.toFixed(1)}x`;
  });
  document.getElementById('uiMouse').addEventListener('change', e => { config.mouseMode = e.target.value; });
  document.getElementById('uiQuality').addEventListener('change', e => {
    config.quality = e.target.value;
    resize(true);
  });

  function hitTestAgent(clientX, clientY) {
    if (!config.showDetails) return null;
    const rect = canvas.getBoundingClientRect();
    const scaleX = viewW / Math.max(1, rect.width);
    const scaleY = viewH / Math.max(1, rect.height);
    const cx = (clientX - rect.left) * scaleX;
    const cy = (clientY - rect.top) * scaleY;
    const unit = Math.min(coverRect.w, coverRect.h);
    for (const { seat, agent } of visiblePairs()) {
      const pos = imgNormToCanvas(seat.nx, seat.ny);
      if (Math.hypot(cx - pos.x, cy - pos.y) < seat.baseR * unit * config.starScale * 1.25) {
        return agent.id;
      }
    }
    return null;
  }

  canvas.addEventListener('pointermove', e => {
    const rect = canvas.getBoundingClientRect();
    config.mouseX = (e.clientX - rect.left) / Math.max(1, rect.width);
    config.mouseY = (e.clientY - rect.top) / Math.max(1, rect.height);
    config.mouseTargetActive = 1.0;
    canvas.style.cursor = hitTestAgent(e.clientX, e.clientY) ? 'pointer' : 'default';
  });

  canvas.addEventListener('pointerleave', () => { config.mouseTargetActive = 0; });

  canvas.addEventListener('click', e => {
    if (!config.showDetails) return;
    const hit = hitTestAgent(e.clientX, e.clientY);
    config.focusedId = (hit && config.focusedId !== hit) ? hit : null;
    config.hoverPart = 0;
    renderHud();
  });

  window.wallpaperPropertyListener = {
    applyUserProperties(props) {
      const val = k => props[k]?.value;
      if (props.showsummary) config.showSummary = val('showsummary') === true;
      if (props.showicons) config.showIcons = val('showicons') === true;
      if (props.showdetails) config.showDetails = val('showdetails') === true;
      if (props.slot1 || props.slot2 || props.slot3) {
        config.agentSlots = telemetry.normalizeAgentSlots(
          ['slot1', 'slot2', 'slot3'].map((k, i) => val(k) ?? config.agentSlots[i])
        );
      }
      if (props.preset) applyPreset(val('preset'));
      if (props.nightrichness) { config.nightRichness = finite(Number(val('nightrichness')), 0.45, 0, 1); bakeBackdrop(); renderFrame(0); }
      if (props.offsety) { config.offsetY = finite(Number(val('offsety')), 0.28, 0, 0.65); bakeBackdrop(); renderFrame(0); }
      if (props.starscale) config.starScale = finite(Number(val('starscale')), 1.0, 0.7, 1.35);
      if (props.particledensity) config.particleDensity = finite(Number(val('particledensity')), 0.85, 0.25, 1.2);
      if (props.animspeed) config.animSpeed = finite(Number(val('animspeed')), 1.0, 0.3, 2.0);
      if (props.mousemode) config.mouseMode = oneOf(val('mousemode'), ['attract', 'repel', 'off'], 'attract');
      if (props.quality && val('quality') !== config.quality) {
        config.quality = oneOf(val('quality'), ['low', 'high', 'ultra'], 'high');
        resize(true);
      }
      syncDrawerUI();
      renderHud();
    },
    applyGeneralProperties(props) {
      if (props.fps) config.fpsLimit = finite(Number(props.fps.value), 30, 1, 60);
    }
  };

  window.STARRY_AGENT_BRIDGE = {
    applySnapshot: applyBackendSnapshot,
    applyMonitoringFrame(frame) {
      const adapted = telemetry.adapt(frame, settings);
      return adapted ? applyBackendSnapshot(adapted) : false;
    },
    setPreset: applyPreset,
    setSlot(idx, provider) {
      config.agentSlots = telemetry.changeAgentSlot(config.agentSlots, idx, provider);
      syncDrawerUI();
      renderHud();
    }
  };

  let lastMs = 0;
  let simTime = 8.0;
  let frames = 0;
  let fpsCount = 0;
  let fpsAccum = 0;

  function renderFrame(dt) {
    simTime += dt * config.animSpeed;

    const k = 1 - Math.exp(-dt * 4.5);
    config.mouseActive = lerp(config.mouseActive, config.mouseTargetActive, k);
    if (config.hoverPart > 0) config.curHoverPart = config.hoverPart;
    config.curHoverAmt = lerp(config.curHoverAmt, config.hoverPart > 0 ? 1 : 0, k * 1.4);
    if (config.curHoverAmt < 0.01 && config.hoverPart === 0) config.curHoverPart = 0;

    const visible = visiblePairs();
    for (const id of Object.keys(AGENTS)) {
      const a = AGENTS[id];
      const isUnknown = a.weeklyRemainingPct === null && a.fiveHourRemainingPct === null && a.todayTotalTokens === null;
      const weeklyCollapsed = a.weeklyRemainingPct === 0;
      const tgtWeekly = a.weeklyRemainingPct === null ? 0.58 : a.weeklyRemainingPct / 100;
      const tgtFiveH = weeklyCollapsed ? 0.04 : (a.fiveHourRemainingPct === null ? 0.46 : a.fiveHourRemainingPct / 100);
      const tgtTok = a.todayTotalTokens === null ? 0 : Math.min(1, Math.log1p(a.todayTotalTokens / 120000) / Math.log1p(30000000 / 120000));
      const tgtWeekTok = a.weeklyTotalTokens === null ? 0 : Math.min(1, Math.log1p(a.weeklyTotalTokens / 800000) / Math.log1p(150000000 / 800000));
      const tgtSpeed = isUnknown ? 0.42 : (a.activity === 'working' ? 1.15 + 0.85 * (a.recentRateNorm ?? 0) : a.activity === 'waiting' ? 0.65 : 0.45);
      const tgtDim = (!config.focusedId || config.focusedId === id) ? 1.0 : 0.52;
      const tgtFocus = config.focusedId === id ? 1.0 : 0.0;

      a.curWeekly = lerp(a.curWeekly, tgtWeekly, k);
      a.curFiveH = lerp(a.curFiveH, tgtFiveH, k);
      a.curTokens = lerp(a.curTokens, tgtTok, k);
      a.curWeekTokens = lerp(a.curWeekTokens, tgtWeekTok, k);
      a.curUnknown = lerp(a.curUnknown, isUnknown ? 1 : 0, k);
      a.curFlowSpeed = lerp(a.curFlowSpeed, tgtSpeed, k);
      a.curDim = lerp(a.curDim, tgtDim, k);
      a.curFocusBoost = lerp(a.curFocusBoost, tgtFocus, k);
      a.spinAngle += dt * config.animSpeed * 0.24 * a.curFlowSpeed;

      const fKnown = typeof a.fiveHourRemainingMin === 'number';
      const wKnown = typeof a.weeklyRemainingHours === 'number';
      a.curFiveHKnown = lerp(a.curFiveHKnown, fKnown ? 1 : 0, k);
      a.curWeeklyKnown = lerp(a.curWeeklyKnown, wKnown ? 1 : 0, k);
      if (fKnown) a.curFiveHProg = lerp(a.curFiveHProg, clamp(1 - a.fiveHourRemainingMin / 300, 0, 0.999), k);
      if (wKnown) a.curWeeklyProg = lerp(a.curWeeklyProg, clamp(1 - a.weeklyRemainingHours / 168, 0, 0.999), k);
    }

    // Lock SVG brand emblems to the exact pixel-projected star centroids
    const visibleById = new Map(visible.map(v => [v.agent.id, v.seat]));
    for (const id of Object.keys(AGENTS)) {
      const el = emblemEls[id];
      const seat = visibleById.get(id);
      if (seat && config.showIcons) {
        const pos = imgNormToCanvas(seat.nx, seat.ny);
        el.style.left = `${(pos.x / viewW) * 100}%`;
        el.style.top = `${(pos.y / viewH) * 100}%`;
        el.style.opacity = (!config.focusedId || config.focusedId === id) ? '0.82' : '0.32';
        el.style.transform = `translate(-50%, -50%) scale(${(0.84 + 0.16 * AGENTS[id].curFocusBoost).toFixed(2)})`;
      } else {
        el.style.opacity = '0';
      }
    }

    if (backdropCanvas) ctx.drawImage(backdropCanvas, 0, 0);
    for (const { seat, agent } of visible) {
      drawAgentStarCluster(seat, agent, simTime);
    }
    drawDriftingMotes(simTime, dt);
  }

  function tick(now) {
    requestAnimationFrame(tick);
    frames++;
    const minDelta = config.fpsLimit > 0 ? (1000 / config.fpsLimit) : 0;
    const dtMs = now - lastMs;
    if (frames > 2 && minDelta > 0 && dtMs < minDelta - 1.5) return;
    lastMs = now;

    const dt = Math.min(dtMs / 1000, 0.05) || 0.016;
    fpsCount++;
    fpsAccum += Math.max(0, dtMs / 1000);
    if (fpsAccum >= 0.5) {
      document.getElementById('fpsReadout').textContent = `FPS: ${Math.round(fpsCount / fpsAccum)}`;
      fpsCount = 0;
      fpsAccum = 0;
    }

    renderFrame(dt);
  }

  bgImg.onload = () => {
    bgLoaded = true;
    bakeBackdrop();
    renderFrame(0.016);
  };
  bgImg.src = 'starry-night-bg.jpg';
  if (bgImg.complete && bgImg.naturalWidth > 0) {
    bgLoaded = true;
  }

  window.addEventListener('resize', () => resize(false));
  if (typeof ResizeObserver !== 'undefined') new ResizeObserver(() => resize(false)).observe(canvas);
  applyPreset(config.preset);
  syncDrawerUI();
  resize(true);
  requestAnimationFrame(tick);
})();
