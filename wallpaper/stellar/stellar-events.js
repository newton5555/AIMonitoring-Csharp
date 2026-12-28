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
      igniteKey = 'five-reset:' + next.fiveHourResetsAt; // explicit timestamp wins over an amount-only recovery
    }
    if (prev.weeklyResetsAt && next.weeklyResetsAt &&
        prev.weeklyResetsAt !== next.weeklyResetsAt &&
        Date.parse(next.weeklyResetsAt) > Date.now() + 3600000) {
      rebirthKey = 'weekly-reset:' + next.weeklyResetsAt; // same real event, not a second flash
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

  // Unit-isotropic pointer pull, evaluated from the layout anchor (not the
  // displaced position). The short screen dimension is our common scene unit.
  // Returning NDC offsets lets every draw, label and pointer test share one center.
  function pointerAnchorOffset(x,y,mx,my,width,height,scale,sign,active) {
    const w=Math.max(1,width),h=Math.max(1,height),unit=Math.min(w,h);
    const dx=(mx-x)*w/unit,dy=(my-y)*h/unit;
    const radius=.36*Math.max(.18,scale);
    const strength=.42*sign*Math.max(0,Math.min(1,active))*Math.exp(-Math.hypot(dx,dy)/radius);
    return [dx*strength*unit/w,dy*strength*unit/h];
  }

  // Actual three-dimensional orbit planes share the nebula's origin. Rotate
  // its orthonormal basis about two different axes lying in the disk, not two
  // unrelated screen ellipses. This preserves the orbital phase when it rocks.
  function clockOrbitGeometry(shape,weekly,{pitch=0,c=1,s=0,angle,radiusScale=1}) {
    if(shape<0 || shape>2)return null;
    const a=angle??Math.atan2(s,c),ca=Math.cos(a),sa=Math.sin(a);
    const ci=Math.max(.2,Math.min(.96,.61+.19*pitch)),si=Math.sqrt(1-ci*ci);
    const u=[ca,-sa,0],v=[sa*ci,ca*ci,si],n=[-sa*si,-ca*si,ci];
    const hinge=(weekly?-58:-45)*Math.PI/180;
    const tilt=(weekly?-28:18)*Math.PI/180;
    const axis=u.map((x,i)=>x*Math.cos(hinge)+v[i]*Math.sin(hinge));
    const rotate=w=>{
      const dot=axis.reduce((sum,x,i)=>sum+x*w[i],0);
      const cross=[axis[1]*w[2]-axis[2]*w[1],axis[2]*w[0]-axis[0]*w[2],axis[0]*w[1]-axis[1]*w[0]];
      return w.map((x,i)=>x*Math.cos(tilt)+cross[i]*Math.sin(tilt)+axis[i]*dot*(1-Math.cos(tilt)));
    };
    const basisU=rotate(u),basisV=rotate(v),normal=rotate(n);
    const major=(weekly?[.199,.191,.205]:[.141,.135,.148])[shape]*radiusScale;
    const axisAngle=Math.atan2(-normal[0],-normal[1]);
    return {major,minor:major*Math.abs(normal[2]),axis:axisAngle,normal,diskNormal:n,basisU,basisV};
  }
  // True phase on the circular 3D orbit. Project only after advancing time;
  // the visual speed therefore foreshortens naturally. First tick is just the
  // reset position of the same moving star, not a separate luminous anchor.
  function clockStreamPoint(shape,weekly,progress,params,out=[0,0]) {
    const o=clockOrbitGeometry(shape,weekly,params);
    if(!o)return null;
    const t=Math.max(0,Math.min(1,progress))*Math.PI*2,st=Math.sin(t),ct=Math.cos(t);
    out[0]=o.major*(o.basisU[0]*st+o.basisV[0]*ct);
    out[1]=o.major*(o.basisU[1]*st+o.basisV[1]*ct);
    return out;
  }

  // Reference stars are exact time divisions, not elapsed/used quota indicators:
  // five hours = 12 intervals of 25 minutes; week = 7 intervals of one day.
  function clockOrbitTicks(shape,weekly,params) {
    if(!clockOrbitGeometry(shape,weekly,params))return [];
    const count=weekly?7:12;
    return Array.from({length:count},(_,i)=>clockStreamPoint(shape,weekly,i/count,params));
  }

  // Keep the existing uniform contract, but show only one data point per ring.
  // There is no wake or elapsed arc, even after a nearly complete cycle.
  function clockStreamSamples(shape,weekly,progress,params,uvPx) {
    const head=clockStreamPoint(shape,weekly,progress,params);
    const points=new Float32Array(18);
    if(head)points.set([head[0],head[1],1]);
    return points;
  }

  function clockStreamHoverPart(dx,dy,streams,uvPx,fiveKnown,weeklyKnown,shape,params) {
    let best=0,bestSq=11*11;
    for(const [offset,part,known] of [[0,5,fiveKnown],[18,6,weeklyKnown]]) {
      if(!streams || !(known>.15) || !(streams[offset+2]>0))continue;
      const x=streams[offset]*uvPx,y=-streams[offset+1]*uvPx;
      const d=(dx-x)**2+(dy-y)**2;
      if(d<bestSq){bestSq=d;best=part;}
    }
    if(best || !params || shape===3)return best;
    // Check the actual projected path, independent of the current data point.
    bestSq=7*7;
    for(const [weekly,part,known] of [[false,5,fiveKnown],[true,6,weeklyKnown]]) {
      if(!(known>.15))continue;
      let last=clockStreamPoint(shape,weekly,0,params);
      for(let i=1;i<=96;i++){
        const q=clockStreamPoint(shape,weekly,i/96,params);
        const x=last[0]*uvPx,y=-last[1]*uvPx,ax=q[0]*uvPx-x,ay=-q[1]*uvPx-y;
        const t=Math.max(0,Math.min(1,((dx-x)*ax+(dy-y)*ay)/Math.max(ax*ax+ay*ay,1e-9)));
        const d=(dx-x-t*ax)**2+(dy-y-t*ay)**2;
        if(d<bestSq){bestSq=d;best=part;}
        last=q;
      }
    }
    return best;
  }

  // Quota usage and clock completion describe two entirely different values.
  // Preserve unknowns independently; never use remaining quota as elapsed time.
  function quotaProgressValues(remainingPct,resetsAt,durationMs,now=Date.now()) {
    const used=typeof remainingPct==='number' && Number.isFinite(remainingPct)
      && remainingPct>=0 && remainingPct<=100 ? 100-remainingPct : null;
    const at=Date.parse(resetsAt);
    const time=Number.isFinite(at) && at>now ? 100*Math.max(0,Math.min(1,1-(at-now)/durationMs)) : null;
    return {used,time};
  }

  // Use duration rather than calendar boundaries. Round long waits to the
  // nearest hour, and short waits to the next minute without showing zero.
  function resetCountdown(ms) {
    if(!Number.isFinite(ms) || ms<=0)return null;
    if(ms<60000)return '不到 1 分钟';
    if(ms>=86400000){
      const hours=Math.round(ms/3600000);
      const days=Math.floor(hours/24);
      const approximate=Math.abs(ms-hours*3600000)>=60000;
      return (approximate?'约 ':'')+days+' 天'+(hours%24 ? ' '+(hours%24)+' 小时' : '');
    }
    const minutes=Math.ceil(ms/60000);
    const hours=Math.floor(minutes/60);
    if(hours) return hours+' 小时'+(minutes%60 ? ' '+(minutes%60)+' 分' : '');
    return minutes+' 分钟';
  }

  // Only existing confirmed live time-stamp/crossing events are clock flashes.
  // Work-enter and recovery of an amount by themselves do not establish a reset.
  function clockResetEventKind(key) {
    if(typeof key!=='string')return 0;
    if(key.startsWith('five-reset:') || key.startsWith('five-cross:'))return 5;
    if(key.startsWith('weekly-reset:') || key.startsWith('weekly-cross:'))return 6;
    return 0;
  }

  const api = {
    EVENT_COOLDOWN_MS, markEvent, detectStarEvents, detectResetCrossing,
    activityVisual, demoResetTimes, stageViewYaw, weeklyOrbitTilt, pointerAnchorOffset,
    clockOrbitGeometry, clockOrbitTicks, clockStreamPoint, clockStreamSamples, clockStreamHoverPart, clockResetEventKind, quotaProgressValues, resetCountdown
  };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_EVENTS = api;
})(typeof window === 'undefined' ? globalThis : window);
