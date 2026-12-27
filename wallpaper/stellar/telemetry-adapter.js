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
  const qoderQuotaMaxAgeMs = 10 * 60 * 1000;
  const credit = v => typeof v === 'number' && Number.isFinite(v) && v >= 0 ? v : null;
  const formatCredits = v => credit(v) === null ? '未知' : v.toLocaleString('en-US', {maximumFractionDigits: 2}) + ' Cr';
  // A slot can be explicitly empty. Missing configuration alone gets defaults;
  // never silently refill an explicitly hidden slot or duplicate an agent.
  const emptySlot = 'none';
  function normalizeAgentSlots(input, legacyCount) {
    const ids = Array.isArray(input) ? input : ['codex','claude','antigravity','none'];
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
  function normalizeCreditAccountQuota(q, expectedEdition = null) {
    if (!q || !['global','cn'].includes(q.edition) || (expectedEdition && q.edition !== expectedEdition)) return null;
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
    return {edition:q.edition,plan:typeof q.plan === 'string' && q.plan !== 'invalid' ? q.plan.slice(0,100) : null,
      included,addOn,organization,overallUsedPercent,remainingPercent,quotaExceeded,
      expiresAt:expires !== null && new Date(expires).getUTCFullYear() < 9999 ? new Date(expires).toISOString() : null,
      prorated:typeof q.prorated === 'boolean' ? q.prorated : null};
  }
  function creditDetails(quota) {
    const lines = [];
    for (const [label,b] of [['套餐',quota?.included],['附加',quota?.addOn],['组织',quota?.organization]]) {
      if (!b || b.unit !== 'credits' || (label === '组织' && b.available !== true)) continue;
      const total = credit(b.total), used = credit(b.used);
      if (total === 0) continue;
      const left = credit(b.remaining) ?? (total !== null && used !== null && total >= used ? total - used : null);
      if (left !== null) lines.push(label + '剩余 ' + formatCredits(left) + (total !== null ? ' / ' + formatCredits(total) : ''));
      else if (used !== null) lines.push(label + '已用 ' + formatCredits(used));
      else if (pct(b.usedPercent) !== null) lines.push(label + '已用 ' + b.usedPercent + '%');
      else if (total !== null) lines.push(label + '总量 ' + formatCredits(total));
    }
    return lines;
  }

  // Only the present, same-edition CLI UsageInfo snapshot has a documented
  // plan expiry. The desktop log, old observations and demo credits cannot stand in.
  // Quota exhaustion is independent: a depleted balance can still have a valid plan.
  function formatQoderPlanExpiry(agent, now = Date.now()) {
    if (agent?.quotaSource !== 'current-cli' || agent.creditQuotaStatus !== 'fresh' ||
        agent.quotaFailure || !Number.isFinite(now) || !['global','cn'].includes(agent.qoderEdition)) return '';
    const quota = agent.creditQuota;
    const plan = typeof quota?.plan === 'string' ? quota.plan.trim().toLowerCase() : '';
    if (quota?.edition !== agent.qoderEdition ||
        !plan || ['invalid','unknown','none','inactive','expired','free'].includes(plan)) return '';
    const observed = time(agent.creditQuotaObservedAt);
    const expires = time(quota.expiresAt);
    if (observed === null || observed > now || now - observed > qoderQuotaMaxAgeMs ||
        expires === null || expires <= now || new Date(expires).getUTCFullYear() >= 9999) return '';
    const days = Math.floor((expires - now) / 86400000);
    return days === 0 ? '套餐距到期不到 1 天' : `套餐距到期 ${days} 天`;
  }

  function adapt(frame, settings = {}, now = Date.now()) {
    if (!frame || frame.protocolVersion !== 1 || !Array.isArray(frame.agents) || !Array.isArray(frame.quotas)) return null;
    const generated = time(frame.generatedAt);
    const maxAge = typeof settings.maxFrameAgeMs === 'number' && settings.maxFrameAgeMs > 0 ? Math.min(75000, Math.max(1000, settings.maxFrameAgeMs)) : 20000;
    if (generated === null || generated > now + 30000 || generated < now - maxAge) return null;
    const agents = Object.create(null);
    const agyIssue = ['paused','authorization-required','verification-required','cli-version-unsupported','cli-not-installed',
      'query-timeout','format-incompatible','preflight-unconfirmed','query-failed','no-quota'].includes(frame.antigravityRefresh?.status)
      ? frame.antigravityRefresh.status : null;
    for (const provider of providerIds) {
      const matches = frame.agents.filter(a => a && a.provider === provider);
      const a = matches.length === 1 ? matches[0] : null;
      const fresh = a?.consumption?.state === 'fresh';
      const stats = provider !== 'qoder' && fresh && !a.statisticsError ? a.statistics : null;
      const qoderEdition = provider === 'qoder' ? (a?.qoderEdition === 'cn' ? 'cn' : 'global') : null;
      const desktopSource = 'desktop-' + qoderEdition;
      const credits = provider === 'qoder' && fresh && a?.creditUsage?.complete === true && a.creditUsage.edition === qoderEdition ? a.creditUsage : null;
      const rate = stats?.recentTokensPerSecond;
      const ceiling = typeof settings.recentTokensPerSecondCeiling === 'number' && settings.recentTokensPerSecondCeiling > 0 ? settings.recentTokensPerSecondCeiling : 100000;
      const selected = settings.quotaSelection?.[provider];
      // Never choose arbitrarily between multiple accounts or quota buckets.
      let sources = frame.quotas.filter(q => q && q.provider === provider && q.health?.state === 'fresh' &&
        (q.accountVerified === true || (provider === 'codex' && q.sourceId === 'current-cli') || (provider === 'claude' && settings.acceptUnboundClaudeQuota === true) || (provider === 'qoder' && (q.sourceId === 'current-cli' || (settings.acceptUnboundQoderQuota === true && q.sourceId === desktopSource))) || (provider === 'antigravity' && settings.acceptUnboundAntigravityQuota === true && ['headless','current-cli','statusline','island-cache'].includes(q.sourceId))) &&
        (!selected?.sourceId || q.sourceId === selected.sourceId));
      // The cache is only a recent fallback, never a second account or a
      // substitute for a valid live reply (including a live empty pool).
      if (provider === 'antigravity') {
        const timed = sources.map(q=>time(q.health?.observedAt)).filter(t=>t!==null && t<=now);
        if (timed.length && timed.length === sources.length) {
          const latest = Math.max(...timed);
          sources = sources.filter(q=>time(q.health?.observedAt)===latest);
        }
        if (sources.some(q=>q.sourceId==='headless')) sources = sources.filter(q=>q.sourceId==='headless');
        else if (sources.some(q=>q.sourceId==='statusline')) sources = sources.filter(q=>q.sourceId==='statusline');
        else if (sources.some(q=>q.sourceId==='current-cli')) sources = sources.filter(q=>q.sourceId==='current-cli');
      }
      const qoderCandidates = provider === 'qoder' ? frame.quotas.filter(q => q?.provider === 'qoder' &&
        (q.sourceId === 'current-cli' || (q.sourceId === desktopSource && settings.acceptUnboundQoderQuota === true)) &&
        (!q.creditQuota || q.creditQuota.edition === qoderEdition) && (!q.lastCreditQuota || q.lastCreditQuota.edition === qoderEdition) &&
        (!selected?.sourceId || q.sourceId === selected.sourceId)) : [];
      const cliCandidates = qoderCandidates.filter(q => q.sourceId === 'current-cli');
      const desktopCandidates = qoderCandidates.filter(q => q.sourceId === desktopSource);
      if (provider === 'qoder') {
        sources = sources.filter(q => qoderCandidates.includes(q) && normalizeCreditAccountQuota(q.creditQuota, qoderEdition) !== null &&
          time(q.health?.observedAt) !== null && time(q.health?.observedAt) <= now && time(q.health?.observedAt) >= now - qoderQuotaMaxAgeMs);
        if (sources.some(q=>q.sourceId==='current-cli')) sources = sources.filter(q=>q.sourceId==='current-cli');
        else sources = sources.filter(q=>q.sourceId===desktopSource);
      }
      const creditQuota = provider === 'qoder' && sources.length === 1 ? normalizeCreditAccountQuota(sources[0].creditQuota, qoderEdition) : null;
      // A stale balance may be displayed as history, but must never drive live star energy.
      const historical = provider === 'qoder' && !creditQuota && sources.length < 2
        ? qoderCandidates.filter(q => (q.sourceId === 'current-cli' ? cliCandidates : desktopCandidates).length === 1 &&
          time(q.health?.observedAt) !== null && time(q.health?.observedAt) <= now &&
          normalizeCreditAccountQuota(q.lastCreditQuota ?? q.creditQuota, qoderEdition) !== null)
          .sort((a,b)=>time(b.health.observedAt)-time(a.health.observedAt))[0] : null;
      const creditHealth = creditQuota ? sources[0].health :
        historical?.health ?? (cliCandidates.length === 1 ? cliCandidates[0].health : null) ??
        (desktopCandidates.length === 1 ? desktopCandidates[0].health : null);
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
      // Historical values are detached unverified observations, never live quota or an account join.
      const agySources = ['headless','statusline','current-cli','island-cache'];
      const expectedLimit = provider === 'antigravity' ? 'gemini' : 'claude';
      const sourceAllowed = id => (provider === 'antigravity' && settings.acceptUnboundAntigravityQuota === true && agySources.includes(id) ||
        provider === 'claude' && settings.acceptUnboundClaudeQuota === true && id === 'statusline/local') &&
        (!selected?.sourceId || selected.sourceId === id) && (!selected?.limitId || selected.limitId === expectedLimit);
      const saved = frame.antigravityLastQuota, savedAt = time(saved?.health?.observedAt);
      const current = sources.length === 1 ? sources[0] : null;
      const legacy = provider === 'antigravity' && saved?.provider === 'antigravity' && Array.isArray(saved.windows) &&
        (sources.length === 0 || (current?.sourceId === saved.sourceId && time(current.health?.observedAt) === savedAt))
        ? saved.windows.map(window => ({provider, sourceId:saved.sourceId, observedAt:saved.health.observedAt, window})) : [];
      const history = Array.isArray(frame.historicalQuotaWindows) ? frame.historicalQuotaWindows : legacy;
      function previous(duration, live) {
        if (live !== null) return null;
        let latest = null;
        for (const row of history) {
          if (row?.provider !== provider || !sourceAllowed(row.sourceId) || row.window?.limitId !== expectedLimit ||
              row.window.durationSeconds !== duration) continue;
          const at = time(row.observedAt), remaining = pct(row.window.remainingPercent);
          if (at === null || at > now || remaining === null || (latest && latest.at >= at)) continue;
          latest = {at, remaining, source:row.sourceId};
        }
        return latest;
      }
      const historicalWeekly = previous(604800, weeklyRemainingPct);
      const historicalFiveHour = previous(18000, fiveHourRemainingPct);
      const historicalWeeklyRemainingPct = historicalWeekly?.remaining ?? null;
      const historicalFiveHourRemainingPct = historicalFiveHour?.remaining ?? null;
      const historicalWeeklyObservedAt = historicalWeekly ? new Date(historicalWeekly.at).toISOString() : null;
      const historicalFiveHourObservedAt = historicalFiveHour ? new Date(historicalFiveHour.at).toISOString() : null;
      const historicalQuotaObservedAt = historicalWeekly && historicalFiveHour
        ? (historicalWeekly.at === historicalFiveHour.at ? historicalWeeklyObservedAt : null)
        : historicalWeeklyObservedAt ?? historicalFiveHourObservedAt;
      const claudeFailure = provider === 'claude' && settings.acceptUnboundClaudeQuota === true &&
        weeklyRemainingPct === null && fiveHourRemainingPct === null ? frame.quotas.find(q=>q?.provider === 'claude' && q.sourceId === 'statusline/local' &&
          (!selected?.sourceId || selected.sourceId === q.sourceId))?.failureCode ?? null : null;
      const accountUsage = provider === 'codex'  && sources.length === 1 && sources[0].accountVerified === true
        ? sources[0].accountTokenUsage : null;
      const localToday = nonnegative(stats?.today?.totalTokens);
      const completeCoverage = a?.coverage?.failedFiles === 0 && a.coverage.deferredFiles === 0 && stats?.consistentRead !== false;
      const localTotal = raw => {
        const value = nonnegative(raw);
        return value === 0 && !completeCoverage ? null : value;
      };
      const accountToday = nonnegative(accountUsage?.todayTokens);
      // Never add account and local values: they may overlap. A missing account date
      // is not zero. Prefer nonzero local telemetry; otherwise use an explicit account bucket.
      const useAccountToday = !(localToday > 0) && accountToday !== null;
      const displayToday = useAccountToday ? accountToday : (provider === 'codex' && localToday === 0 ? null : localToday);
      agents[provider] = {weeklyRemainingPct, weeklyResetsAt, fiveHourRemainingPct, fiveHourResetsAt,
        historicalWeeklyRemainingPct, historicalFiveHourRemainingPct, historicalQuotaObservedAt,
        historicalWeeklyObservedAt, historicalFiveHourObservedAt,
        historicalWeeklySource: historicalWeekly?.source ?? null,
        historicalFiveHourSource: historicalFiveHour?.source ?? null,
        qoderEdition,
        creditQuota,
        historicalCreditQuota:historical ? normalizeCreditAccountQuota(historical.lastCreditQuota ?? historical.creditQuota, qoderEdition) : null,
        historicalCreditSource:historical?.sourceId ?? null,
        creditQuotaStatus:provider === 'qoder' ? creditQuota ? 'fresh' : sources.length > 1 ||
          cliCandidates.length > 1 || desktopCandidates.length > 1 ? 'ambiguous' :
          historical || creditHealth?.state === 'stale' ||
          (time(creditHealth?.observedAt) !== null && time(creditHealth?.observedAt) < now - qoderQuotaMaxAgeMs) ? 'stale' :
          creditHealth?.state === 'failed' ? 'failed' : 'unknown' : null,
        creditQuotaObservedAt:time(creditHealth?.observedAt) !== null ? creditHealth.observedAt : null,
        quotaFailure: provider === 'qoder' ? (cliCandidates.length === 1 ? cliCandidates[0].failureCode ?? null : null) :
          provider === 'antigravity' && sources.length === 0
          ? agyIssue ?? ((frame.quotas.find(q=>q?.provider==='antigravity' && q.sourceId==='headless') ?? frame.quotas.find(q=>q?.provider==='antigravity' && q.sourceId==='current-cli'))?.failureCode ?? null) : claudeFailure,
        quotaPlan: sources.length === 1 && typeof sources[0].plan === 'string' ? sources[0].plan.slice(0,100) : null,
        quotaSource: sources.length === 1 ? sources[0].sourceId : null,
        quotaObservedAt: sources.length === 1 && time(sources[0].health?.observedAt) !== null ? sources[0].health.observedAt : null,
        quotaAccountVerified:sources.length === 1 && (windows.length > 0 || creditQuota !== null) ? sources[0].accountVerified === true : null,
        localDate:typeof (credits?.localDate ?? stats?.localDate) === 'string' ? (credits?.localDate ?? stats?.localDate) : null,
        // History must never inherit the display fallback to the global edition.
        recentContext:recentContext(provider, credits ?? stats, a?.qoderEdition),
        creditUsageIncomplete:provider === 'qoder' && fresh && a.creditUsage?.edition === qoderEdition && a.creditUsage.complete === false,
        agyCachesFailed:provider === 'antigravity' && !sources.length &&
          ['statusline','island-cache'].every(id=>frame.quotas.some(q=>q?.provider===provider && q.sourceId===id && q.health?.state==='failed')),
        todayCredits:credit(credits?.today?.billableCredits),
        sevenDayCredits:credit(credits?.lastSevenDays?.billableCredits),
        yesterdayCredits:credit(credits?.yesterday?.billableCredits),
        monthToDateCredits:credit(credits?.monthToDate?.billableCredits),
        yearToDateCredits:credit(credits?.yearToDate?.billableCredits),
        todayNonBillableCredits:credit(credits?.today?.nonBillableCredits),
        sevenDayNonBillableCredits:credit(credits?.lastSevenDays?.nonBillableCredits),
        todayTotalTokens:displayToday,
        todayTokenScope:useAccountToday ? 'account' : 'local',
        accountRecentSevenTokens:nonnegative(accountUsage?.recentSevenTokens),
        accountLastReportedDate:typeof accountUsage?.lastReportedDate === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(accountUsage.lastReportedDate) ? accountUsage.lastReportedDate : null,
        weeklyTotalTokens:nonnegative(stats?.week?.totalTokens ?? stats?.weekly?.totalTokens),
        yesterdayTokens:localTotal(stats?.yesterday?.totalTokens),
        monthToDateTokens:localTotal(stats?.month?.totalTokens),
        yearToDateTokens:localTotal(stats?.year?.totalTokens),
        recentRateNorm:typeof rate === 'number' && Number.isFinite(rate) && rate >= 0 ? Math.min(1,Math.log1p(rate)/Math.log1p(ceiling)) : null,
        activity:a?.sessions?.state === 'fresh' ? ({Working:'working',Idle:'idle',NeedsUser:'waiting',Unknown:'unknown'})[a.activity] || 'unknown' : 'unknown'};
    }
    // Token statistics are calculated at publication. Qoder's last complete scan
    // can still refer to yesterday for one scan interval after Host midnight.
    const qoder = agents.qoder.recentContext;
    if (qoder && Object.values(agents).some(({recentContext:other}) =>
        other?.timeZoneId === qoder.timeZoneId && other.localDate > qoder.localDate)) {
      agents.qoder.recentContext = null;
    }
    return {generatedAt:frame.generatedAt,agents};
  }
  function recentContext(provider, source, edition) {
    const {localDate, timeZoneId} = source ?? {};
    if (typeof timeZoneId !== 'string' || !timeZoneId.trim() || typeof localDate !== 'string' ||
        !/^\d{4}-\d{2}-\d{2}$/.test(localDate) || time(localDate) === null ||
        new Date(localDate).toISOString().slice(0,10) !== localDate) return null;
    if (provider === 'qoder' && (!['global','cn'].includes(edition) || source.edition !== edition)) return null;
    return {provider,localDate,timeZoneId,edition:provider === 'qoder' ? edition : null};
  }

  function adaptRecentDays(days, context) {
    if (!Array.isArray(days) || days.length !== 15 || !providerIds.includes(context?.provider) ||
        !recentContext(context.provider,context,context.edition)) return [];
    const credits = context.provider === 'qoder';
    const key = credits ? 'totalCredits' : 'totalTokens';
    // Host DateOnly labels, never instants in the browser's time zone.
    const last = time(context.localDate);
    const result = [];
    for (const [i, day] of days.entries()) {
      if (day?.date !== new Date(last - (14-i)*86400000).toISOString().slice(0,10)) return [];
      if (credits ? day.edition !== context.edition || 'totalTokens' in day :
          'edition' in day || 'totalCredits' in day) return [];
      const value = day[key];
      if (value !== null && ((credits ? credit(value) : nonnegative(value)) === null ||
          value > Number.MAX_SAFE_INTEGER)) return [];
      result.push(credits ? {date:day.date,totalCredits:value,edition:day.edition} :
        {date:day.date,totalTokens:value});
    }
    return result;
  }

  // Add the decimal representations received from JSON without binary sum noise
  // or rounding each day to the two places used by the compact credit badge.
  function recentAmount(values) {
    const known = values.filter(v => v !== null);
    if (!known.length) return '未知';
    const parts = known.map(v => {
      const [digits, exponent = 0] = String(v).split('e');
      const [whole,fraction = ''] = digits.split('.');
      return {integer:BigInt(whole + fraction), scale:fraction.length - Number(exponent)};
    });
    const scale = Math.max(0, ...parts.map(p => p.scale));
    const total = parts.reduce((n,p) => n + p.integer * 10n ** BigInt(scale-p.scale),0n);
    const raw = String(total).padStart(scale+1,'0');
    const split = raw.length-scale;
    const fraction = raw.slice(split).replace(/0+$/,'');
    return BigInt(raw.slice(0,split)).toLocaleString('en-US') + (fraction ? '.'+fraction : '');
  }
  // Index by visible count; render in slot order after dropping empty slots.
  const constellationLayouts = Object.freeze({
    0: { scale:1.0, pts:[] },
    1: { scale:1.54, pts:[[0,0.06]] },
    2: { scale:1.10, weights:[1.12,.94], pts:[[-.35,-.08],[.36,.26]] },
    3: { scale:.95, weights:[1.04,.91,1], pts:[[-.54,-.10],[.01,.40],[.54,-.08]] },
    4: { scale:.78, weights:[1.13,.91,1.02,.93], pts:[[-.61,-.11],[-.22,.42],[.18,-.21],[.61,.25]] },
    5: { scale:0.58, pts:[[0.00,0.07],[0.075,0.02],[0.05,-0.06],[-0.055,-0.055],[-0.075,0.025]] },
    6: { scale:0.54, pts:[[-0.02,0.075],[0.065,0.045],[0.075,-0.02],[0.02,-0.07],[-0.07,-0.04],[-0.075,0.02]] }
  });
  function fitConstellation(count, aspect) {
    const preset = constellationLayouts[count] || constellationLayouts[0];
    if (count < 2 || count > activeSlotCount || !Number.isFinite(aspect) || aspect <= 0) return preset;
    if (aspect < 1) {
      const pts = [[],[[0,0.06]], [[-.28,.24],[.28,-.31]],
        [[-.38,.27],[.34,.02],[-.17,-.42]],
        [[-.43,.46],[.43,.33],[-.43,-.16],[.43,-.29]]][count];
      return {scale:preset.scale*.84,pts};
    }
    // Keep the cluster compact on ultrawide displays and avoid a stretched column on portrait screens.
    const xf = Math.max(0.75, Math.min(1.04, (16 / 9) / aspect));
    const yf = Math.max(0.60, Math.min(1, 0.90 * aspect));
    if (aspect >= 16 / 9 && xf === 1) return preset;
    return {...preset, scale:preset.scale*Math.min(1,aspect/1.48), pts:preset.pts.map(([x,y])=>[x * xf,y * yf])};
  }
  function focusedSatellite(count, otherIndex, drawerOpen) {
    if (!Number.isInteger(count) || count < 4 || count > 6 || otherIndex < 0 || otherIndex >= count-1) return null;
    // Keep satellites clear of the focused core while staying near the cluster.
    const angle = 2*Math.PI*otherIndex/(count-1) + Math.PI/2;
    const radius = drawerOpen ? 0.46 : 0.54;
    return [Math.cos(angle)*radius+(drawerOpen?0.14:0), Math.sin(angle)*0.48];
  }
  const cliNames = Object.freeze({ antigravity:'Antigravity CLI', qoder:'Qoder CLI' });
  const sharedQuotaFailures = Object.freeze({
    'verification-required':'Google 要求账号验证，请在终端运行 agy usage',
    'paused':'自动查询暂停，请完成验证后手动刷新', 'no-quota':'当前账号未返回额度窗口',
    'headless-query-failed':'CLI 查询失败', 'authorization-required':'需要重新授权或登录',
    'authorization-expired':'登录已失效', 'no-listener':'未发现本地监听服务',
    'endpoint-unavailable':'本地额度接口不可读', 'cache-stale':'缓存已过期',
    'ambiguous':'有多个额度来源', 'cli-query-capability-unavailable':'CLI 不支持额度查询',
    'cli-query-failed':'CLI 查询失败', 'preflight-unconfirmed':'无法确认查询能力',
    'query-timeout':'额度查询超时', 'format-incompatible':'额度格式不兼容'
  });
  const claudeQuotaFailures = Object.freeze({
    'statusline-not-configured':'尚未配置 Claude Statusline', 'statusline-waiting':'等待 Claude Statusline 数据',
    'statusline-no-quota':'Claude Statusline 没有订阅额度', 'statusline-stale':'Claude Statusline 已过期',
    'statusline-invalid':'Claude Statusline 格式不兼容'
  });
  function formatQuotaFailure(provider, code) {
    const cli = Object.hasOwn(cliNames, provider) ? cliNames[provider] : 'CLI';
    if (code === 'cli-not-installed') return '未找到 ' + cli;
    if (code === 'cli-version-unsupported') return cli + ' 版本不兼容';
    if (provider === 'qoder' && code === 'desktop-cache-unavailable') return 'Qoder 桌面端额度不可用';
    if (provider === 'claude' && Object.hasOwn(claudeQuotaFailures, code)) return claudeQuotaFailures[code];
    return Object.hasOwn(sharedQuotaFailures, code) ? sharedQuotaFailures[code] : '额度查询失败';
  }
  const api = Object.freeze({constellationLayouts,fitConstellation,focusedSatellite,adapt,adaptRecentDays,recentAmount,formatQuotaFailure,formatQoderPlanExpiry,formatTokens,exactTokens,formatCredits,creditDetails,normalizeCreditAccountQuota,providerIds,maxAgentSlots,activeSlotCount,normalizeAgentSlots,changeAgentSlot});
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.STELLAR_TELEMETRY = api;
})(typeof window === 'undefined' ? globalThis : window);
