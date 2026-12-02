/* Public visual defaults only. No access tokens, executable paths or personal account IDs.
 * Wallpaper Engine custom properties override the corresponding visual defaults. */
window.STARRY_SETTINGS = Object.freeze({
  agentSlots: ['codex', 'claude', 'antigravity'],
  starScale: 1.0,
  offsetY: 0.28,
  nightRichness: 0.45,
  particleDensity: 0.85,
  animSpeed: 1.0,
  mouseMode: 'attract',
  quality: 'high',
  fps: 30,
  showSummary: true,
  showDetails: true,
  showIcons: true,
  preset: 'balanced',
  dailyTokenCeiling: 30000000,
  weeklyTokenCeiling: 150000000,
  recentTokensPerSecondCeiling: 100000,
  maxFrameAgeMs: 75000,
  acceptUnboundClaudeQuota: true,
  acceptUnboundAntigravityQuota: true
});
