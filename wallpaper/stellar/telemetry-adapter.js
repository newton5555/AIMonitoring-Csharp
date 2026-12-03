/* P8 read-only frame adapter. Does not fetch, store credentials, infer resets or execute programs. */
(function(root){
  'use strict';
  const nonnegative = v => typeof v === 'number' && Number.isSafeInteger(v) && v >= 0 ? v : null;
  // Compact decimal SI display; original integer values stay in telemetry.
  function formatTokens(value) {
    const n = nonnegative(value);
    if (n === null) return '未知';
    if (n < 1000) return String(n);
    const units = ['K','M','B','T','P'];
    let scaled = n / 1000, unit = 0;
    while (unit < units.length - 1 && (scaled >= 1000 || Math.round(scaled * 100) >= 100000)) {
      scaled /= 1000;
      unit++;
    }
    return String(Math.round(scaled * 100) / 100) + units[unit];
  }
  const exactTokens = v => nonnegative(v) === null ? '' : v.toLocaleString('en-US') + ' Tokens';
  const pct = v => typeof v === 'number' && Number.isFinite(v) && v >= 0 && v <= 100 ? v : null;
  const time = v => typeof v === 'string' && Number.isFinite(Date.parse(v)) ? Date.parse(v) : null;
  const providerIds = Object.freeze(['codex','claude','antigravity','qoder']);
  const maxAgentSlots = 6;
  const activeSlotCount = Math.min(maxAgentSlots, providerIds.length);
  const credit = v => typeof v === 'number' && Number.isFinite(v) && v >= 0 ? v : null;
  const formatCredits = v => credit(v) === null ? '未知' : v.toLocaleString('en-US', {maximumFractionDigits: 2}) + ' Cr';
  // A slot can be explicitly empty. Missing configuration alone gets defaults;
  // never silently refill an explicitly hidden slot or duplicate an agent.
  const emptySlot = 'none';
  function normalizeAgentSlots(input, legacyCount) {
    const ids = Array.isArray(input) ? input : providerIds;
    const chosen = new Set();
    const count = Number.isInteger(legacyCount) ? Math.max(0,Math.min(activeSlotCount,legacyCount)) : activeSlotCount;
    return Array.from({length:activeSlotCount},(_,i) => {
      const id = ids[i];
      if (i >= count || !providerIds.includes(id) || chosen.has(id)) return emptySlot;
      chosen.add(id); return id;
    });
  }
  function changeAgentSlot(slots, index, provider) {
    const next = normalizeAgentSlots(slots);
    if (!Number.isInteger(index) || index < 0 || index >= next.length) return next;
    if (provider === emptySlot) { next[index] = emptySlot; return next; }
    if (!providerIds.includes(provider)) return next;
    const other = next.indexOf(provider);
    if (other >= 0 && other !== index) next[other] = next[index];
    next[index] = provider;
    return next;
  }
  function normalizeCreditAccountQuota(q) {
    if (!q || q.edition !== 'global') return null;
    function bucket(b) {
      if (!b || b.unit !== 'credits') return null;
      const total = credit(b.total), used = credit(b.used), remaining = credit(b.remaining), usedPercent = pct(b.usedPercent);
      if (total === null && used === null && remaining === null && usedPercent === null) return null;
      return {unit:'credits',total,used,remaining,usedPercent,available:typeof b.available === 'boolean' ? b.available : null};
    }
    const included = bucket(q.included), addOn = bucket(q.addOn), organization = bucket(q.organization);
    const overallUsedPercent = pct(q.overallUsedPercent);
    if (!included && !addOn && !organization && overallUsedPercent === null) return null;
    const quotaExceeded = typeof q.quotaExceeded === 'boolean' ? q.quotaExceeded : null;
    const positiveCapacity = [included,addOn,organization?.available === true ? organization : null].some(b=>b?.total > 0);
    // Exhausted is explicit. A zero-capacity pool with a zero usage ratio is NOT a full balance.
    const remainingPercent = quotaExceeded === true ? 0 : overallUsedPercent !== null && (positiveCapacity || overallUsedPercent > 0)
      ? 100 - overallUsedPercent : null;
    const expires = time(q.expiresAt);
    return {edition:'global',plan:typeof q.plan === 'string' && q.plan !== 'invalid' ? q.plan.slice(0,100) : null,
      included,addOn,organization,overallUsedPercent,remainingPercent,quotaExceeded,
      expiresAt:expires !== null && new Date(expires).getUTCFullYear() < 9999 ? new Date(expires).toISOString() : null,
      prorated:typeof q.prorated === 'boolean' ? q.prorated : null};
  }
  function adapt(frame, settings = {}, now = Date.now()) {
    if (!frame || frame.protocolVersion !== 1 || !Array.isArray(frame.agents) || !Array.isArray(frame.quotas)) return null;
    const generated = time(frame.generatedAt);
    const maxAge = typeof settings.maxFrameAgeMs === 'number' && settings.maxFrameAgeMs > 0 ? Math.min(75000, Math.max(1000, settings.maxFrameAgeMs)) : 20000;
    if (generated === null || generated > now + 30000 || generated < now - maxAge) return null;
    const agents = Object.create(null);
    for (const provider of providerIds) {
      const matches = frame.agents.filter(a => a && a.provider === provider);
      const a = matches.length === 1 ? matches[0] : null;
      const fresh = a?.consumption?.state === 'fresh';
      const stats = provider !== 'qoder' && fresh && !a.statisticsError ? a.statistics : null;
      const credits = provider === 'qoder' && fresh && a?.creditUsage?.complete === true && a.creditUsage.edition === 'global' ? a.creditUsage : null;
      const rate = stats?.recentTokensPerSecond;
      const ceiling = typeof settings.recentTokensPerSecondCeiling === 'number' && settings.recentTokensPerSecondCeiling > 0 ? settings.recentTokensPerSecondCeiling : 100000;
      const selected = settings.quotaSelection?.[provider];
      // Never choose arbitrarily between multiple accounts or quota buckets.
      let sources = frame.quotas.filter(q => q && q.provider === provider && q.health?.state === 'fresh' &&
        (q.accountVerified === true || (provider === 'codex' && q.sourceId === 'current-cli') || (provider === 'claude' && settings.acceptUnboundClaudeQuota === true) || (provider === 'qoder' && settings.acceptUnboundQoderQuota === true && q.sourceId === 'desktop-global') || (provider === 'antigravity' && settings.acceptUnboundAntigravityQuota === true && ['headless','current-cli','statusline','island-cache'].includes(q.sourceId))) &&
        (!selected?.sourceId || q.sourceId === selected.sourceId));
      // The cache is only a recent fallback, never a second account or a
      // substitute for a valid live reply (including a live empty pool).
      if (provider === 'antigravity') {
        if (sources.some(q=>q.sourceId==='headless')) sources = sources.filter(q=>q.sourceId==='headless');
        else if (sources.some(q=>q.sourceId==='statusline')) sources = sources.filter(q=>q.sourceId==='statusline');
        else if (sources.some(q=>q.sourceId==='current-cli')) sources = sources.filter(q=>q.sourceId==='current-cli');
      }
      if (provider === 'qoder') sources = sources.filter(q => q.sourceId === 'desktop-global' &&
        time(q.health?.observedAt) !== null && time(q.health?.observedAt) <= now && time(q.health?.observedAt) >= now - 600000);
      const desktopQuota = provider === 'qoder' && sources.length === 1 ? normalizeCreditAccountQuota(sources[0].creditQuota) : null;
      const desktopCandidates = provider === 'qoder' ? frame.quotas.filter(q=>q?.provider==='qoder' && q.sourceId==='desktop-global') : [];
      const desktopHealth = desktopCandidates.length === 1 ? desktopCandidates[0].health : null;
      const windows = sources.length === 1 && Array.isArray(sources[0].windows) ? sources[0].windows : [];
      function choose(duration) {
        const same = windows.filter(w => w && w.durationSeconds === duration &&
          (provider === 'antigravity' ? w.limitId === 'gemini' : (!selected?.limitId || w.limitId === selected.limitId)));
        if (same.length !== 1) return [null,null];
        const w = same[0], reset = time(w.resetsAt);
        if (reset !== null && reset <= now) return [null,null];
        return [pct(w.remainingPercent), reset === null ? null : new Date(reset).toISOString()];
      }
      const [weeklyRemainingPct, weeklyResetsAt] = provider === 'qoder' ? [null,null] : choose(604800);
      const [fiveHourRemainingPct, fiveHourResetsAt] = provider === 'qoder' ? [null,null] : choose(18000);
      const accountUsage = provider === 'codex' && sources.length === 1 && sources[0].accountVerified === true
        ? sources[0].accountTokenUsage : null;
      const localToday = nonnegative(stats?.today?.totalTokens);
      const accountToday = nonnegative(accountUsage?.todayTokens);
      // Never add account and local values: they may overlap. A missing account date
      // is not zero. Prefer nonzero local telemetry; otherwise use an explicit account bucket.
      const useAccountToday = !(localToday > 0) && accountToday !== null;
      const displayToday = useAccountToday ? accountToday : (provider === 'codex' && localToday === 0 ? null : localToday);
      agents[provider] = {weeklyRemainingPct, weeklyResetsAt, fiveHourRemainingPct, fiveHourResetsAt,
        creditQuota:desktopQuota,
        creditQuotaStatus:provider === 'qoder' ? desktopQuota ? 'fresh' : desktopCandidates.length > 1 ? 'ambiguous' :
          desktopHealth?.state === 'stale' || (time(desktopHealth?.observedAt) !== null && time(desktopHealth?.observedAt) < now-600000) ? 'stale' :
          desktopHealth?.state === 'failed' ? 'failed' : 'unknown' : null,
        creditQuotaObservedAt:time(desktopHealth?.observedAt) !== null ? desktopHealth.observedAt : null,
        quotaFailure: provider === 'antigravity' && sources.length === 0
          ? ((frame.quotas.find(q=>q?.provider==='antigravity' && q.sourceId==='headless') ?? frame.quotas.find(q=>q?.provider==='antigravity' && q.sourceId==='current-cli'))?.failureCode ?? null) : null,
        quotaPlan: sources.length === 1 && typeof sources[0].plan === 'string' ? sources[0].plan.slice(0,100) : null,
        quotaSource: sources.length === 1 ? sources[0].sourceId : null,
        quotaObservedAt: sources.length === 1 && time(sources[0].health?.observedAt) !== null ? sources[0].health.observedAt : null,
        quotaAccountVerified:sources.length === 1 && (windows.length > 0 || desktopQuota !== null) ? sources[0].accountVerified === true : null,
        localDate:typeof (credits?.localDate ?? stats?.localDate) === 'string' ? (credits?.localDate ?? stats?.localDate) : null,
        todayCredits:credit(credits?.today?.billableCredits),
        sevenDayCredits:credit(credits?.lastSevenDays?.billableCredits),
        todayNonBillableCredits:credit(credits?.today?.nonBillableCredits),
        sevenDayNonBillableCredits:credit(credits?.lastSevenDays?.nonBillableCredits),
        todayTotalTokens:displayToday,
        todayTokenScope:useAccountToday ? 'account' : 'local',
        accountRecentSevenTokens:nonnegative(accountUsage?.recentSevenTokens),
        accountLastReportedDate:typeof accountUsage?.lastReportedDate === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(accountUsage.lastReportedDate) ? accountUsage.lastReportedDate : null,
        weeklyTotalTokens:nonnegative(stats?.week?.totalTokens ?? stats?.weekly?.totalTokens),
        recentRateNorm:typeof rate === 'number' && Number.isFinite(rate) && rate >= 0 ? Math.min(1,Math.log1p(rate)/Math.log1p(ceiling)) : null,
        activity:a?.sessions?.state === 'fresh' ? ({Working:'working',Idle:'idle',NeedsUser:'waiting',Unknown:'unknown'})[a.activity] || 'unknown' : 'unknown'};
    }
    return {generatedAt:frame.generatedAt,agents};
  }
  const api = Object.freeze({adapt,formatTokens,exactTokens,formatCredits,normalizeCreditAccountQuota,providerIds,maxAgentSlots,activeSlotCount,normalizeAgentSlots,changeAgentSlot});
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_TELEMETRY = api;
})(typeof window === 'undefined' ? globalThis : window);
