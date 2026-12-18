'use strict';
(function (root) {
  /** Pure helpers for STELLAR motion events and activity look (no DOM / WebGL). */

  const EVENT_COOLDOWN_MS = 8000;

  function markEvent(guard, key, now) {
    if (!key) return { fired: false, guard: guard || Object.create(null) };
    const g = guard || Object.create(null);
    if (g[key] != null && now - g[key] < EVENT_COOLDOWN_MS) return { fired: false, guard: g };
    g[key] = now;
    return { fired: true, guard: g };
  }

  /**
   * prev/next: { fiveHourRemainingPct, weeklyRemainingPct, fiveHourResetsAt, weeklyResetsAt,
   *              activity, creditRemainingPercent, telemetrySeen }
   * Returns { igniteKey, rebirthKey } — null keys mean do not fire.
   */
  function detectStarEvents(prev, next) {
    if (!prev || !next || prev.telemetrySeen !== true) {
      return { igniteKey: null, rebirthKey: null };
    }
    let igniteKey = null;
    let rebirthKey = null;

    const fivePrev = prev.fiveHourRemainingPct;
    const fiveNext = next.fiveHourRemainingPct;
    const weekPrev = prev.weeklyRemainingPct;
    const weekNext = next.weeklyRemainingPct;

    if (fivePrev === 0 && fiveNext != null && fiveNext > 5) igniteKey = 'five-recover';
    if (weekPrev === 0 && weekNext != null && weekNext > 5) rebirthKey = 'weekly-recover';

    const creditPrev = prev.creditRemainingPercent;
    const creditNext = next.creditRemainingPercent;
    if (creditPrev === 0 && creditNext != null && creditNext > 5) {
      rebirthKey = rebirthKey || 'credit-recover';
    }

    if (prev.fiveHourResetsAt && next.fiveHourResetsAt &&
        prev.fiveHourResetsAt !== next.fiveHourResetsAt &&
        Date.parse(next.fiveHourResetsAt) > Date.now() + 60000) {
      igniteKey = igniteKey || ('five-reset:' + next.fiveHourResetsAt);
    }
    if (prev.weeklyResetsAt && next.weeklyResetsAt &&
        prev.weeklyResetsAt !== next.weeklyResetsAt &&
        Date.parse(next.weeklyResetsAt) > Date.now() + 3600000) {
      rebirthKey = rebirthKey || ('weekly-reset:' + next.weeklyResetsAt);
    }

    // Only idle/waiting → working. Unknown→working is first-connect noise.
    if ((prev.activity === 'idle' || prev.activity === 'waiting') && next.activity === 'working') {
      igniteKey = igniteKey || 'work-enter';
    }

    return { igniteKey, rebirthKey };
  }

  function detectResetCrossing(prevStamp, nowMs, kind) {
    if (!prevStamp) return null;
    const t = Date.parse(prevStamp);
    if (!Number.isFinite(t) || t > nowMs) return null;
    return (kind === 'weekly' ? 'weekly-cross:' : 'five-cross:') + prevStamp;
  }

  /**
   * Multi-channel activity look targets (distinct from quota size / unknown dormant).
   * Returns { rate, flow, veil, dimPulse } in 0..~1.85 ranges.
   */
  function activityVisual(activity, recentRateNorm, simTime, phaseOffset, opts) {
    const unknown = opts?.unknown === true;
    const collapsed = opts?.collapsed === true;
    if (collapsed) return { rate: 0, flow: 0.18, veil: 0.35, dimPulse: 1 };
    if (unknown) return { rate: 0, flow: 0.22, veil: 0.4, dimPulse: 1 };

    const base = typeof recentRateNorm === 'number' && Number.isFinite(recentRateNorm)
      ? Math.max(0, Math.min(1, recentRateNorm)) : 0;
    const phase = (simTime || 0) + (phaseOffset || 0);

    if (activity === 'working') {
      return {
        rate: Math.max(base, 0.32),
        flow: 1.0,
        veil: 1.05,
        dimPulse: 1
      };
    }
    if (activity === 'idle') {
      return {
        rate: Math.max(base * 0.35, 0.04),
        flow: 0.40,
        veil: 0.48,
        dimPulse: 1
      };
    }
    if (activity === 'waiting') {
      const pulse = 0.5 + 0.5 * Math.sin(phase * 1.55);
      return {
        rate: Math.max(base, 0.10) * (0.55 + 0.45 * pulse) + 0.08 * pulse,
        flow: 0.28,
        veil: 0.78 + 0.12 * pulse,
        dimPulse: 0.86 + 0.18 * pulse
      };
    }
    // unknown activity with known quota: calm mid
    return {
      rate: Math.max(base, 0.08),
      flow: 0.32,
      veil: 0.7,
      dimPulse: 1
    };
  }

  /** Synthesize demo reset stamps far from nearReset flash. */
  function demoResetTimes(nowMs, phaseOffset) {
    const now = Number.isFinite(nowMs) ? nowMs : Date.now();
    const skew = (phaseOffset || 0) * 0.12;
    // ~2.1–2.8 h left on 5h window (prog ≈ 0.44–0.58); ~70–95 h on weekly (prog ≈ 0.43–0.58)
    const fiveMs = (2.1 + (skew % 0.7)) * 3600 * 1000;
    const weekMs = (70 + (skew % 1.4) * 18) * 3600 * 1000;
    return {
      fiveHourResetsAt: new Date(now + fiveMs).toISOString(),
      weeklyResetsAt: new Date(now + weekMs).toISOString()
    };
  }

  /**
   * Focus stage turn is view yaw only. Do not translate layout positions — that
   * shifted the focused star off-center and made pick/hover feel broken.
   */
  function stageViewYaw(stageAngle) {
    return Number.isFinite(stageAngle) ? stageAngle : 0;
  }

  // Orthographic ellipse height / radius = cos(inclination to the view).
  // Hinge the weekly orbit 14 degrees toward the viewer around the dust disk’s
  // major axis. An additive height offset would not preserve the angle as the disk rocks.
  function weeklyOrbitTilt(innerTilt) {
    return Math.cos(Math.max(0, Math.acos(Math.max(0,Math.min(1,innerTilt))) - 14*Math.PI/180));
  }

  // Pick the closest projected track in CSS pixels (including narrow, tilted disks).
  function orbitHoverPartFromPointer(dx,dy,plane,fiveKnown,weeklyKnown) {
    if (!plane) return 0;
    const x=dx*plane.c+dy*plane.s, y=-dx*plane.s+dy*plane.c;
    let best=0, bestSq=16; // 4 CSS px; select the closest if halos overlap.
    for (const [r,part,known] of [[plane.inner,5,fiveKnown],[plane.outer,6,weeklyKnown]]) {
      if (!(known>.15) || !(r>0)) continue;
      const h=r*(part===6 ? plane.weeklyTilt : plane.tilt), X=Math.abs(x), Y=Math.abs(y);
      // Reflect into one quadrant. Measure distance to short ellipse segments;
      // normalized-radius tests give distorted hit boxes on nearly edge-on disks.
      let x0=r,y0=0;
      for(let i=1;i<=32;i++){
        const t=Math.PI/2*i/32,x1=r*Math.cos(t),y1=h*Math.sin(t),sx=x1-x0,sy=y1-y0;
        const u=Math.max(0,Math.min(1,((X-x0)*sx+(Y-y0)*sy)/(sx*sx+sy*sy)));
        const d=(X-x0-sx*u)**2+(Y-y0-sy*u)**2;
        if(d<bestSq){bestSq=d;best=part;}
        x0=x1;y0=y1;
      }
    }
    return best;
  }

  const api = {
    EVENT_COOLDOWN_MS, markEvent, detectStarEvents, detectResetCrossing,
    activityVisual, demoResetTimes, stageViewYaw, weeklyOrbitTilt, orbitHoverPartFromPointer
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_EVENTS = api;
})(typeof window === 'undefined' ? globalThis : window);
