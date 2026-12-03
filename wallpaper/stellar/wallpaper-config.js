/* Public visual defaults only. No access tokens, executable paths or personal account IDs.
 * Wallpaper Engine custom properties override the corresponding visual defaults.
 * Connection is managed by the local service. Never put credentials in distributed assets. */
window.STELLAR_SETTINGS = Object.freeze({
  agentSlots: ['codex','claude','antigravity','qoder'],
  dailyCreditCeiling: 500,
  weeklyCreditCeiling: 3500,
  starScale: 1.0,
  offsetY: 0,
  particleDensity: 0.8,
  animSpeed: 1.0,
  mouseMode: 'attract',
  quality: 'high',
  fps: 30,
  showSummary: true,
  showDetails: true,
  showIcons: true,
  dailyTokenCeiling: 30000000,
  weeklyTokenCeiling: 150000000,
  maxFrameAgeMs: 75000,
  recentTokensPerSecondCeiling: 100000,
  // A configured local Claude statusline is opt-in; display live-only data with an unverified-account label.
  acceptUnboundClaudeQuota: true,
  // AGY Gemini pool only; native current CLI or recent Island cache, live-only, unbound.
  acceptUnboundAntigravityQuota: true,
  // Qoder desktop account usage is a timestamped, unbound local snapshot, not an active query.
  acceptUnboundQoderQuota: true
});
