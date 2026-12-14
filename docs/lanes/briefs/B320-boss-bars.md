# B320 boss-bars: a bundled Lua mod for boss and fiend HP bars

Owner request (2026-12-14): "port ../ffx-bossbars/ to a new lua plugin for us, including visuals and creating any
new graphics apis that we need (which should be 'friendly' to our rendering methods, so we don't need to mirror the
actual draw calls of bossbars or anything like that). What matters is the intent and visuals and polish (it should
be highly polished). Use the same or superior fonts. It should be able to show health bars for bosses and fiends,
and should take priority over the encounters counter health bars that show up for sensor."

## Where things are

- **The original:** `/data/projects/ffx-bossbars` (read-only; Unlicense OR CC0-1.0, so its design and numbers may be
  reused freely). Read `README.md` and the screenshots in `site/img/` (`hero.webp`, `yojimbo-bar.webp`,
  `yunalesca-chip.webp`, `yunalesca-final.webp`, `seymour-flux.webp`, `bfa-tiers.webp`, `fiends-mihen.webp`,
  `fiends-crowd.webp`). The logic is in `src/Xertrov.BossBars/Shared/*.Pure.cs` (layout, drain and chip, phases,
  multi-boss, fiend plates, overkill float, glass track, Overdrive) and `Shared/Game/` (how it reads the game and
  draws with ImGui). Port the **intent and the look**, not its draw calls.
- **Fonts:** `src/Xertrov.BossBars/resources/fonts/` has Cinzel Bold (titles), Barlow Semi Condensed SemiBold/Bold
  (names, numbers) and Rubik SemiBold, each under the SIL OFL 1.1 with its licence file. They may be bundled: copy
  them with their OFL files, and list them in our third-party notices. Our UI already ships Lato
  (`Runtime/UI/Resources/`). Use the same fonts, or better ones that are also OFL or similar.
- **Our Lua mod API:** `docs/modding.md` (API 1 to 13), `Runtime/Modding/ModHost*.cs`. Bundled mods live in
  `unity/FFXUnity/Assets/StreamingAssets/mods/<name>/` (`mod.toml` + `main.lua`). Read `encounters/main.lua`: it
  floats Sensor HP labels over enemies with `ffxu.ui.window(... follow = b.index ...)`. Those are the bars this mod
  must take priority over.
- **What the game knows:** `ffxu.state.battlers`/`enemies` (HP, max HP, names, Overdrive, revealed), the Sensor
  native reader (`native/ffx-unity-core/src/sensor.rs`), boss flags and forms. Add what's missing (e.g. "is this a
  boss", the boss's title, form or phase, helpers) to the native reader and the Lua state, read-only.

## Do

1. **Plan first.** Write `.scratch/boss-bars/PLAN.md`: what bossbars shows (the list in its README), what each maps
   to here, and what new API the mod needs. Commit it.
2. **A graphics API that fits our renderer.** Add an API 14 to `ffxu.ui` (or a new `ffxu.draw` namespace) for
   high-quality HUD elements built on our UI Toolkit/mesh path, not immediate-mode draw calls:
   - retained elements created once and updated by value: tapered or rounded bars with gradient fill, a lagging
     "chip" segment, phase ticks, a frosted-glass track (reuse our existing blur/glass where there is one), a text
     plate with a chosen font, weight, size, outline or shadow, and floating numbers;
   - animation done by the host on real time (drain, chip, pulses, fade in/out, slide), driven by targets the mod
     sets, so Lua does no per-frame work and nothing steps at 30 Hz;
   - fonts by name (the bundled ones), with fallback;
   - anchoring to the screen (top bar) and to a battler (`follow`), out of the way of the battle menus and HUD;
   - a priority or ownership rule, so this mod's bar for a battler replaces another mod's (the encounters HP label)
     instead of both drawing.
   Document it in `docs/modding.md` as API 14, with examples. API 1 to 13 mods are unchanged.
3. **The mod** `StreamingAssets/mods/boss-bars/` (on by default), in Lua on that API:
   - **Boss bar** across the top: name and title plate, tapered HP bar with numbers (setting), smooth drain with a
     lagging chip, glass track, phase/form marks with a distinct last-form look, the boss's Overdrive gauge beneath
     where it has one, helper plates, and multi-boss layouts (lead + row, or peers);
   - **Fiend plates** over ordinary enemies, sized for crowds, clear of the battle menus;
   - **damage and kill/overkill floats** where they add to what the game already shows (don't double the game's
     own numbers);
   - **Visibility:** follow the same rules as the original. Where it shows HP the game hides without Sensor or Scan,
     add a setting for it ("show HP always" vs "only when Sensor/Scan has revealed it") and pick the default the
     original uses;
   - **Priority:** while boss-bars draws a battler, the encounters mod's HP label for that battler is not drawn; the
     encounter counter window itself is unaffected; turning boss-bars off brings the labels back;
   - settings in Settings › Mods (the original's table, where they still make sense);
   - both looks (Remastered and Classic) look right; 16:9 and other window sizes; ×1 to ×4 game speed.
4. **Polish.** This is a visual lane: make it look at least as good as the original's screenshots. Make 60 fps clips
   and stills of: Sinspawn Ammes or another early boss, a multi-form boss (Seymour, Yunalesca or similar from a
   developer save near one), a boss with helpers, a crowd of fiends, an overkill, Classic look. Compare them side by
   side with the original's screenshots and iterate until it looks finished. Keep cost low: no per-frame strings or
   allocations once built; measure main-thread and GPU cost in a busy battle.

## Tests

- C#: the new API (create, update, animate on real time, priority/ownership, close on battle end and mod reload,
  allocation-free per frame with `AllocCounter`).
- Lua: the mod's choices (boss vs fiend, layout picks, phase marks) as pure functions you can test, or a self-test.
- Live: a `--selftest-boss-bars` that enters a boss battle from a developer save and checks the bar appears with the
  right name and HP, drains on damage, and that the encounters label is not drawn for that battler.
- Each new test fails without its change.

## Checks

- Native, if you touch it: `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Mod|Lua|BattleHud|Sensor|Encounter|BossBar"`.
- Live from your own build on x-left: the self-test PASS in both looks; your clips and contact sheets in
  `.scratch/boss-bars/`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/boss-bars tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

`.scratch/boss-bars/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what it shows, the new API, the fonts and
their licences, how priority works, pictures and clips (paths), cost, tests, sweep, follow-ups, and an owner-check
line ("try in build NNN: …"). Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/boss-bars`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. `/data/projects/ffx-bossbars`, `upstream/` and ffx-rust are read-only. Nothing is written to
  game memory.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/boss-bars`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git (no screenshots or clips in git). No GPL/LGPL code.
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
