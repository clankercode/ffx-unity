ready d378bfdfe

B365 primer-scan (glm-5.4), worktree `/data/projects/ffx-unity-wt/primer-scan`, branch `lane/primer-scan`.
Code 184742cad; owner check 332 d378bfdfe.

**Cause.** The compilation sphere lists slots 1..199 only (the game's own list, left alone). The 26 primer bits are
the u32 at save +0x3d50 = `g_SaveData + 0x3d10` (bit n = Primer n+1), confirmed read-only: live, the game's own
packed save holds the word `ffxu_primers_known` returns (0x7f); the pickup `TkMsImportantSet(0xa004 + bit)` sets it.

**Fix.**
- Native `ffxu_primers_known`, `ffxu_learn_primers`, `ffxu_learn_primers_result`: learns on the game thread as a
  pickup does; refused with no game, a mask outside the 26 letters, in battle, in the sphere grid, a room change, a
  save or load.
- `PrimerScanner`: 4 bytes a save, off the main thread, every save of both books whatever the slot, both autosaves
  and the quick saves; union, fullest save, who holds each primer.
- Mod API 18 (Lua first): `ffxu.primers.{known,list,scan,last}`, `ffxu.state.compilation_sphere`, `show = "sphere"`,
  events `primers_scanned`/`primers_changed`, `ffxu.cheats.learn_primers("scanned"|"all"|n|{...})`: `false, reason`
  and one toast when cheat mods are off, no game is loaded, or in battle.
- Bundled **Primer Helper** (off by default, `cheats = true`): known and missing primers by numeral, one row a save
  holding a missing one, what it holds, three buttons; on the sphere's screen (layer `mod-windows-sphere`) and from
  Esc › Mods.

**Scan time**, 110 developer saves: first scan 7-9 ms (22 ms while the machine was also building), second 7 ms;
440 bytes read.

**Tests.** Native +8, green (core 729 passed, 2 ignored; clippy clean). EditMode `PrimerScan|Api18` 16/16 after
failing first (compile, then 7 assertions: one real bug, `list()` cached on `known()`'s mask). The brief's filter
`Modding|Cheat|Primer|AlBhed|SaveLoad`: 180/180 on the final code. `unity.sh check` ok; player build ok.

**Live** (x-left, developer save 32, 0x7f; 16:9 and 21:9, both PASS): window "Al Bhed Primers (7/26)", rows
"Save 250 (18)" and "Autosave (2)"; cheat mods off: one refusal toast, letters unchanged; learned 18 from the saves
(25/26), then all 26; quick save Q-1 holds 0x3ffffff, reload keeps 26. Sweep `7 15 27`: 3/3 exact. Logs and 8
pictures in `.scratch/primer-scan/` (this lane views no pictures: numeric check only).

**Not shown live.** The sphere's own screen (no developer save reaches it) and an Al Bhed line after the grant (this
save's scene has none): owner check 332. `.bak` saves are not scanned. B366 took check number 331 meanwhile, so
OWNER-CHECKS may conflict at the end of its open list.
