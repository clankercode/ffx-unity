ready 011ff903

# B130 log-exceptions

## Census (x-boss hidden, log-scan): exception lines, before 68da3000 → after 0fb0368c
| run | before | after |
|---|---|---|
| smoke, walk, cameras, menu-open (Esc), f7-field | 0 each | 0 each |
| battle 3,0,0 / overdrive 6,0,0 | 294 / 289 | 0 / 0 |
| F7 in battle 8,0,4 / boss Garuda 8,0,4 | 277 / 296 | 0 / 0 |
| multipart Echuilles 9,1,0 / Geneaux 11,0,0 | 285 / 304 | 0 / 0 |

One kind: `ArgumentNullException (material)` at `CommandBuffer.DrawRenderer` in `BattlePortraits.DrawCell`, from the
first fiend fade on. Release 079 overdrive.log: 305. Older 12-04 kinds (stale-plug-in EntryPointNotFound, UsefulMounts NRE,
"No rain lines") are gone from this tree. Self-test verdicts unchanged. Garuda portraits times out in
phase 1 on both builds (scripted battle, already in BACKLOG).

## Fix (9e323433)
ActorFader destroys fade clones while the avatar list kept them for 2 s. The rule, `CachedDraws`: a draw list kept across frames
is checked where it is drawn. A destroyed renderer or material rebuilds the list at once, and the rebuild is counted (≤3 log
lines a run). Applied to BattlePortraits and LoadingView. All other `DrawRenderer` sites were audited: they check at draw time,
re-read materials each frame, or own their materials. No catch was added.

## Scan (59244a65)
`tools/log-scan.py` keys an exception by type, message (numbers blanked) and first FFXU frame. N=10 per log: allowed native
lines reach at most 3 in 47 logs, while the fault printed 120-308. release.sh FAILS on a repeat, because this one shipped twice
unseen. xleft.sh warns (`FFXU_LOG_SCAN=fail|off`), since a run may probe a fault on purpose. Allowed, with reasons: VIRTUOS
probe, `[Fmod Error]`, SteamAPI_Init, GTK headless, UnityPlayer.so probe. Takes 0.04 s. The xleft/release hooks touch B105's
scripts, as the brief asks.

## B124 leftovers (761a21b6)
`--ao` is on/off; low/high are refused with a warning. SsaoSelfTest says "tune grid skipped: <why>"; link.xml keeps URP's SSAO
types for IL2CPP.

## Portrait cost (x-left --exclusive, RX 5700 XT, battle 3,0,0), ms mean/p95/p99, avatars on
| | before | after |
|---|---|---|
| main work | 1.93/2.94/3.25 | 1.94/2.95/3.27 |
| render thread | 0.89/1.20/1.30 | 0.89/1.20/1.33 |
| GPU | 2.19/3.37/3.40 | 2.19/3.38/3.40 |
Flat within noise; avatars-off flat too. Pictures (cost/compare-avatars.png) match; the fish differ only by pose.

## Checks
- `unity.sh check`: ok after merging ffxu-dev 011ff903.
- EditMode (CachedDraws, AmbientOcclusion, PortraitOutline, WeaponGroup, BattleUi): 129/129.
- log-scan tests: 8/8.
- Sweep 7 15 27: 3/3 exact.

## Left in .scratch/log-exceptions
census/, cost/, sweep and build logs, census scripts.
