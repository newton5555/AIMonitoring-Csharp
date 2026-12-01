/* P8 read-only frame adapter. Does not fetch, store credentials, infer resets or execute programs. */
(function(root){
  'use strict';
  const nonnegative = v => typeof v === 'number' && Number.isSafeInteger(v) && v >= 0 ? v : null;
  const pct = v => typeof v === 'number' && Number.isFinite(v) && v >= 0 && v <= 100 ? v : null;
  const time = v => typeof v === 'string' && Number.isFinite(Date.parse(v)) ? Date.parse(v) : null;
  function adapt(frame, settings = {}, now = Date.now()) {
    if (!frame || frame.protocolVersion !== 1 || !Array.isArray(frame.agents) || !Array.isArray(frame.quotas)) return null;
    const generated = time(frame.generatedAt);
    const maxAge = typeof settings.maxFrameAgeMs === 'number' && settings.maxFrameAgeMs > 0 ? Math.min(75000, Math.max(1000, settings.maxFrameAgeMs)) : 20000;
    if (generated === null || generated > now + 30000 || generated < now - maxAge) return null;
    const agents = Object.create(null);
    for (const provider of ['codex','claude']) {
      const matches = frame.agents.filter(a => a && a.provider === provider);
      const a = matches.length === 1 ? matches[0] : null;
      const fresh = a?.consumption?.state === 'fresh';
      const stats = fresh && !a.statisticsError ? a.statistics : null;
      const rate = stats?.recentTokensPerSecond;
      const ceiling = typeof settings.recentTokensPerSecondCeiling === 'number' && settings.recentTokensPerSecondCeiling > 0 ? settings.recentTokensPerSecondCeiling : 100000;
      const selected = settings.quotaSelection?.[provider];
      // Never choose arbitrarily between multiple accounts or quota buckets.
      const sources = frame.quotas.filter(q => q && q.provider === provider && q.health?.state === 'fresh' &&
        (q.accountVerified === true || (provider === 'codex' && q.sourceId === 'current-cli') || (provider === 'claude' && settings.acceptUnboundClaudeQuota === true)) &&
        (!selected?.sourceId || q.sourceId === selected.sourceId));
      const windows = sources.length === 1 && Array.isArray(sources[0].windows) ? sources[0].windows : [];
      function choose(duration) {
        const same = windows.filter(w => w && w.durationSeconds === duration &&
          (!selected?.limitId || w.limitId === selected.limitId));
        if (same.length !== 1) return [null,null];
        const w = same[0], reset = time(w.resetsAt);
        if (reset !== null && reset <= now) return [null,null];
        return [pct(w.remainingPercent), reset === null ? null : new Date(reset).toISOString()];
      }
      const [weeklyRemainingPct, weeklyResetsAt] = choose(604800);
      const [fiveHourRemainingPct, fiveHourResetsAt] = choose(18000);
      agents[provider] = {weeklyRemainingPct, weeklyResetsAt, fiveHourRemainingPct, fiveHourResetsAt,
        quotaAccountVerified:sources.length === 1 && windows.length > 0 ? sources[0].accountVerified === true : null,
        localDate:typeof stats?.localDate === 'string' ? stats.localDate : null,
        todayTotalTokens:nonnegative(stats?.today?.totalTokens),
        weeklyTotalTokens:nonnegative(stats?.week?.totalTokens ?? stats?.weekly?.totalTokens),
        recentRateNorm:typeof rate === 'number' && Number.isFinite(rate) && rate >= 0 ? Math.min(1,Math.log1p(rate)/Math.log1p(ceiling)) : null,
        activity:a?.sessions?.state === 'fresh' ? ({Working:'working',Idle:'idle',NeedsUser:'waiting',Unknown:'unknown'})[a.activity] || 'unknown' : 'unknown'};
    }
    return {generatedAt:frame.generatedAt,agents};
  }
  const api = Object.freeze({adapt});
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_TELEMETRY = api;
})(typeof window === 'undefined' ? globalThis : window);
