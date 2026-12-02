# STARRY NIGHT — Pure-Frontend Agent Wallpaper

Uses a public-domain scan of Vincent van Gogh's *The Starry Night* (1889) as the authentic oil-painting backdrop (`starry-night-bg.jpg`), inspired by Workshop item `863123048`. Maps 3 real star clusters in the painting to interactive AI Agent slots (`Codex`, `Claude Code`, `Antigravity`) while preserving the original brushwork, swirling sky currents, cypress tree, moon, and village steeple.

## Structure Preservation & Agent Mapping

- **Slot 1 (`柏树侧上星`)**: Star cluster above the cypress flame (`Codex` default)
- **Slot 2 (`金星主耀星`)**: Bright Morning Star (Venus) beside the cypress (`Claude Code` default)
- **Slot 3 (`右月伴亮星`)**: Radiant star to the left of the crescent moon (`Antigravity` default)
- Setting any slot to `不显示` leaves the original Van Gogh painted star untouched.

### How Telemetry Appears in Paint & Motion
- **周剩余额度**: Expands/contracts the concentric painted oil-impasto halo rings around the star.
- **5h 剩余额度**: Controls the active proportion of sparkling Van Gogh stardust particles around the star (and highlights active sparks vs dim depleted skeleton when hovering `5h 剩余额度`).
- **活跃度 / 速率**: Controls oil halo swirl speed and drifting golden/cyan firefly emission.
- **重置周期**: Subtle painted companion starlet orbiting the outer brushstroke ring.

## Usage

- **Browser preview**: Open [index.html](index.html) directly in a modern browser. Use the subtle top-right gear button to switch Agent slots, test quota levels live, or toggle details.
- **Wallpaper Engine**: Open Wallpaper Engine → Create / Open Wallpaper → select [project.json](project.json) or [index.html](index.html).
