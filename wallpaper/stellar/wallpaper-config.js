/* Public visual defaults only. No access tokens, executable paths or personal account IDs.
 * Wallpaper Engine custom properties override the corresponding visual defaults.
 * Connection is managed by the local service. Never put credentials in distributed assets. */
window.STELLAR_SETTINGS = Object.freeze({
  visibleCount: 2,
  starScale: 1.0,
  offsetY: 0,
  particleDensity: 0.8,
  animSpeed: 1.0,
  mouseMode: 'attract',
  quality: 'high',
  fps: 30,
  showSummary: false,
  showDetails: true,
  showIcons: false,
  dailyTokenCeiling: 1000000000,
  recentTokensPerSecondCeiling: 100000,
  // Passive Claude quota is unbound; opt in explicitly if appropriate for your device.
  acceptUnboundClaudeQuota: false
});
