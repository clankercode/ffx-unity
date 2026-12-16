land 1248c03bf (lead review, Opus; glm paused by Max 2026-12-16 14:3x)

- CameraModes.PitchLimits(mode): Free (-89, 89), First/Third keep (-35, 75); Third's own boom clamp unchanged.
- Look(dt, limits) at all three call sites; no other behaviour change. Euler(pitch, yaw, 0) at ±89 does not flip.
- Fails-first run recorded; final filter 90/90. Nit: new .cs.meta lacks a trailing newline (harmless, Unity writes it so).
