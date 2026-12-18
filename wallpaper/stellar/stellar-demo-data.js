'use strict';
(function (root) {
  /** Instance/preview fake telemetry only. Never used once live Host data is applied. */

  function creditBucket(total, used) {
    const remaining = Math.max(0, total - used);
    const usedPercent = total > 0 ? Math.round((used / total) * 1000) / 10 : 0;
    return { unit: 'credits', total, used, remaining, usedPercent, available: true };
  }

  // Deliberately invented start and end dates, not inferred from account credits,
  // renewal metadata or the calendar month. No billing window enters the Host model.
  function exampleMonthlyCycle(now) {
    return {
      startsAt: new Date(now - 12 * 86400000).toISOString(),
      endsAt: new Date(now + 19 * 86400000).toISOString()
    };
  }

  function monthlyCycleState(cycle, now) {
    if (!cycle || typeof cycle.startsAt !== 'string' || typeof cycle.endsAt !== 'string' ||
        !Number.isFinite(now)) return null;
    const start = Date.parse(cycle.startsAt), end = Date.parse(cycle.endsAt);
    if (!Number.isFinite(start) || !Number.isFinite(end) || start >= end || now < start || now >= end) return null;
    const progress = (now - start) / (end - start);
    return { progress, percent: Math.floor(progress * 100), startsAt: cycle.startsAt, endsAt: cycle.endsAt };
  }

  function buildInstanceDemoSnapshot(nowMs, resetTimesFn) {
    const now = Number.isFinite(nowMs) ? nowMs : Date.now();
    const resets = typeof resetTimesFn === 'function'
      ? resetTimesFn
      : (phase) => {
          const fiveMs = (2.1 + ((phase || 0) * 0.12) % 0.7) * 3600 * 1000;
          const weekMs = (70 + (((phase || 0) * 0.12) % 1.4) * 18) * 3600 * 1000;
          return {
            fiveHourResetsAt: new Date(now + fiveMs).toISOString(),
            weeklyResetsAt: new Date(now + weekMs).toISOString()
          };
        };

    const codexOrbit = resets(0.0);
    const claudeOrbit = resets(2.3);
    const agyOrbit = resets(4.6);
    const qoderExpiry = new Date(now + 45 * 86400000).toISOString();

    return {
      generatedAt: new Date(now).toISOString(),
      agentSlots: ['codex', 'none', 'none', 'none'],
      agents: {
        codex: {
          weeklyRemainingPct: 78,
          fiveHourRemainingPct: 66,
          todayTotalTokens: 4200000,
          weeklyTotalTokens: 25100000,
          yesterdayTokens: 3800000,
          monthToDateTokens: 78000000,
          yearToDateTokens: 842000000,
          recentRateNorm: 0.68,
          activity: 'working',
          fiveHourResetsAt: codexOrbit.fiveHourResetsAt,
          weeklyResetsAt: codexOrbit.weeklyResetsAt,
          quotaAccountVerified: true,
          quotaPlan: 'Plus · Demo',
          quotaSource: 'current-cli',
          quotaObservedAt: new Date(now - 12000).toISOString()
        },
        claude: {
          weeklyRemainingPct: 62,
          fiveHourRemainingPct: 43,
          todayTotalTokens: 2600000,
          weeklyTotalTokens: 16400000,
          yesterdayTokens: 2200000,
          monthToDateTokens: 52000000,
          yearToDateTokens: 628000000,
          recentRateNorm: 0.28,
          activity: 'waiting',
          fiveHourResetsAt: claudeOrbit.fiveHourResetsAt,
          weeklyResetsAt: claudeOrbit.weeklyResetsAt,
          quotaAccountVerified: true,
          quotaPlan: 'Max · Demo',
          quotaSource: 'current-cli',
          quotaObservedAt: new Date(now - 18000).toISOString()
        },
        antigravity: {
          weeklyRemainingPct: 91,
          fiveHourRemainingPct: 82,
          todayTotalTokens: 1700000,
          weeklyTotalTokens: 10900000,
          yesterdayTokens: 1300000,
          monthToDateTokens: 36000000,
          yearToDateTokens: 296000000,
          recentRateNorm: 0.42,
          activity: 'working',
          fiveHourResetsAt: agyOrbit.fiveHourResetsAt,
          weeklyResetsAt: agyOrbit.weeklyResetsAt,
          quotaAccountVerified: true,
          quotaPlan: 'Gemini pool · Demo',
          quotaSource: 'headless',
          quotaObservedAt: new Date(now - 9000).toISOString()
        },
        qoder: {
          qoderEdition: 'global',
          creditQuotaStatus: 'fresh',
          creditQuotaObservedAt: new Date(now - 15000).toISOString(),
          creditQuota: {
            edition: 'global',
            plan: 'Pro · Demo',
            overallUsedPercent: 28,
            quotaExceeded: false,
            expiresAt: qoderExpiry,
            included: creditBucket(2000, 560),
            addOn: creditBucket(500, 50)
          },
          todayCredits: 42.5,
          sevenDayCredits: 318.25,
          yesterdayCredits: 55,
          monthToDateCredits: 890.5,
          yearToDateCredits: 4200,
          todayNonBillableCredits: 2,
          sevenDayNonBillableCredits: 11.5,
          recentRateNorm: 0.22,
          activity: 'idle'
          // Qoder has no 5h/weekly reset orbits by product rules.
        }
      }
    };
  }

  function shouldUseInstanceDemo(locationLike, bodyDataset) {
    const loc = locationLike || (typeof location !== 'undefined' ? location : null);
    const ds = bodyDataset || (typeof document !== 'undefined' ? document.body?.dataset : null) || {};
    if (!loc) return false;
    if (loc.protocol === 'file:') return true;
    if (ds.localPack === 'true') return true;
    if (typeof loc.hostname === 'string' && /\.localhost$/i.test(loc.hostname)) return true;
    if (loc.hostname === '127.0.0.1' || loc.hostname === 'localhost') return true;
    return false;
  }

  const api = { buildInstanceDemoSnapshot, shouldUseInstanceDemo, creditBucket, exampleMonthlyCycle, monthlyCycleState };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_DEMO_DATA = api;
})(typeof window === 'undefined' ? globalThis : window);
