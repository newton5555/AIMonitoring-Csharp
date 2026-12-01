# STELLAR — Agent Constellation

Production entry: `index.html` (also Wallpaper Engine project entry). Default: clean canvas, two stars, no dock or configuration panel, no simulated usage. With no telemetry, stars use neutral unknown-state rendering. Optional compact summary and click-to-inspect details. No launch capability. The agy original is retained in Git at e735910a6c3ad3899349d0a5d6422727ccb17f14.

## Configuration
Use Wallpaper Engine properties (project.json) for star count (1–2), scale, offset, density, speed, quality, interaction, icon visibility, summary, details and pure art. `wallpaper-config.js` holds public offline defaults for ordinary browser preview and token scale; no secret or executable path. WE property callbacks override these settings. 30 FPS default; quality caps 1920×1080, 2560×1440, 3840×2160. Native hardware performance and WE integration still need validation.

Developer preview: open `index.html#preview=1` in a browser for original control panel, six-star layout and simulated lifecycle buttons. Preview launch only shows a deferred message. Production does not expose launch handlers. No real quota mutation.

## Backend
P8 protocol v1 adapter: `window.STELLAR_BRIDGE.applyMonitoringFrame(frame)` accepts the complete authenticated P8 frame. A trusted host must supply frames; there is deliberately no automatic unauthenticated fetch, CORS bypass, token in JavaScript or launch endpoint. No live transport yet: Wallpaper Engine file-origin permissions and secure host bridge need integration testing. `applySnapshot` is a normalized full-snapshot contract, not a partial patch. Both require generatedAt. Expired or missing data becomes unknown; no countdown-triggered reset. No event replay or fabricated reset events. Account/limit-bucket selection must be explicit where ambiguous; optional settings.quotaSelection maps provider to {sourceId,limitId} supplied privately by a host. Passive Claude quota not used unless explicitly accepted. Local usage remains independent from quota accounts. Daily Token intensity uses logarithmic mapping. Only preview buttons change simulated quota. See ../../../docs/p8-service.md.

Run adapter tests: `node --test telemetry-adapter.test.cjs`. Browser/WE rendering tests are separate. Brand icons remain original illustrative artwork, not approved official brand assets.
