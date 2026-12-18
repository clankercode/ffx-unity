ready 2bd1bd909

# B554 completionist-regions

Owner reports (build 244, Remastered, `hiku21`): (1) "completionist says Tidus
(named Tribus) is left to do in Zanarkand Ruins, but that's unclear. what is
left to do for tidus?"; (2) "calm lands completionist should include stuff for
Cavern of the Stolen Fayth". Scope kept off B537 (Arena Helper counts/names).

## What changed

- Every member line now says what is left, not only whose (fix the class,
  every group): `main.lua` `label_for` rewritten per group. Celestial lines
  name the weapon from game text: one cached `ffxu.data.kernel("w_name", 0)`
  read per language stamp gives each character's celestial weapon
  (`text_0..6`; Tidus = Caladbolg via record 0 `text_0`), so Tidus reads
  "Tidus: Caladbolg (Celestial Weapon)" and falls back to
  "Tidus: Celestial Weapon" when the read is unavailable (unit tests).
- Sin split out of Bevelle: destination 16 is now its own region `"sin"` in
  C# `DestRegion` (`ModHost.Api49.cs`), native `region_of_dest`
  (`completionist.rs`), and the Lua `REGION_ROW` already had `sin = 16`.
  Bevelle's members (Bahamut, its cloister treasure, Primer XXII) sit under
  destination 18 (Highbridge), the row a player picks for Bevelle. No member
  lies in Sin, so the Sin card now honestly says "Nothing left in this
  region." instead of listing Bevelle's leftovers.
- Place → row rule audited from the API tables: a member belongs to every
  NavMap row in its `region`/`also`. Sub-places reached from Calm Lands
  (Cavern of the Stolen Fayth, Remiem Temple) were already placed under
  `calm` (Primers XXIV/XXV, Yojimbo, Dark Yojimbo) — now pinned by test.
  Members the rule cannot place: none.
- `docs/modding.md`: `ffxu.progress.navmap()` documents the `sin` region.
- `CompletionistSelfTest.NavExpectations`: row 6 first row updated to
  "· Sphere 6 (Jecht Sphere)".

Commits: `32cd22126` fail-first tests · `76c254ea4` implementation ·
`6235e3c6b` test fold fix · `8aad3d3fb` + `2bd1bd909` merges of `ffxu-dev`
(clean; tip `a84597351`).

## Census: group × member → line

Each member shows once, prefixed `✓ ` (done) or `· ` (left). Undone celestials
append ` (half-powered)` / ` (powered)`; undone chocobo appends ` — best m:ss.t`.

| Group | Member → line |
|---|---|
| primers (26) | key-item name when readable, else `Primer I` … `Primer XXVI` |
| celestials (7) | `<Name>: <weapon> (Celestial Weapon)` — Tidus: Caladbolg, Yuna: Nirvana, Rikku: Godhand, Kimahri: Spirit Lance, Auron: Masamune, Lulu: Onion Knight, Wakka: World Champion (fallback `<Name>: Celestial Weapon`) |
| jecht (10) | `Sphere 1` … `Sphere 10 (Jecht Sphere)` |
| aeons (8) | `Valefor (Aeon)`, `Ifrit (Aeon)`, `Ixion (Aeon)`, `Shiva (Aeon)`, `Bahamut (Aeon)`, `Anima (Aeon)`, `Yojimbo (Aeon)`, `Magus Sisters (Aeon)` |
| dark_aeons (8) | `Dark Valefor (Dark Aeon)` … `Dark Magus Sisters (Dark Aeon)` |
| cloister (6) | `Besaid Island Cloister Treasure`, `Kilika Port Cloister Treasure`, `Djose Highroad Cloister Treasure`, `Lake Macalania Cloister Treasure`, `Bevelle Cloister Treasure`, `Zanarkand Ruins Cloister Treasure` |
| lightning (1) | `Lightning Dodger: 200 bolts in a row` |
| chocobo (4) | `Chocobo race: Wobbly` / `Dodger` / `Hyper Dodger` / `Catcher` (+ best time when undone) |
| cactuar (1) | `Cactuar Village` |
| arena (3) | `Monster Arena: First capture` / `Every fiend at ten` / `Every Arena Creation beaten` |
| airship (9) | destination's own name (API 17), else its region name |

## Commands and results

- Fail-first: 3 new/updated tests failed on old code (Unity exit 8).
- `tools/unity.sh check` → "FFXU compile ok" (pre- and post-merge).
- Filtered EditMode post-merge (`Completion|Progress|Modding|ArenaHelper|…`):
  **481 total, 480 passed, 0 failed, 1 skipped** (TestResults.xml).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` → ok,
  selects both grown classes. `check-privacy.py` clean.
- Player build `tools/unity.sh build linux64` → exit 0 (after the first merge,
  so the built player already contains upstream runtime changes).
- Native `cargo test --release -p ffx-unity-core --lib`: 1036 passed, 1 failed
  (`buses::tests::a_real_time_bus_advances_with_the_wall_clock`) — wall-clock
  timing flake under load; passes alone (1 passed). Unrelated to this lane.
- Test note: unfolding all 11 groups at once (83 members) exceeds the host
  48-item window cap and stops the mod; the all-groups test now unfolds one
  group at a time and folds it back.

## Live evidence (x-boss hidden, devsave 108, `--mods --assume-focus`)

Run `.scratch/xleft/20261218-144340-2018254.log` exit 0; stills in
`.scratch/completionist-regions/live/`:

- `airship-row0.png` — NavMap with "Sin" highlighted; bottom-right card
  **"Left in Sin / Nothing left in this region."** (1 row). Match: log line
  `completionist nav row 0: 'Left in Sin' rows=[Nothing left in this region.]`.
- `airship-row20.png` — "Calm Lands" highlighted; card **"Left in Calm Lands"**
  with 3 rows: `· Dark Yojimbo (Dark Aeon)`, `· Monster Arena: Every fiend
  at ten`, `· Monster Arena: Every Arena Creatic…` — the third line is
  clipped by the card edge in the picture, though the log model line carries
  the full text ("Every Arena Creation beaten"). Cosmetic clip, not a
  missing-member bug. (Review: fixed; see REVIEW.md, the card's lines are
  wrapping text items now and a layout test holds it.)
- `airship-row23.png` — "Zanarkand Ruins" highlighted; card **"Left in
  Zanarkand Ruins"** with 1 row: `· Dark Bahamut (Dark Aeon)` — exactly the
  owner's first report, now unambiguous.
- `02-checklist-open.png` — Esc checklist "Completionist 65/83" with Primers
  unfolded (`✓ Al Bhed Primer I` … XVII visible). Devsave 108 has celestials
  7/7 done and the self-test only unfolds group 1, so live weapon names
  (Caladbolg etc.) do not appear in stills; the fallback path is covered by
  EditMode fixtures, and the w_name mapping is anchored by the native test
  (`w(0,0)="Caladbolg"`, `w(0,6)="Godhand"`).

First live attempt failed because `--mods` was missing (mods never loaded);
diagnosed from zero `[mod completionist]` log lines + a pure-game NavMap
still, retried with `--mods --assume-focus` (per `docs/dev-tools.md`).

## B537 coordination

B537 is **not landed**: its worktree tip equals `ffxu-dev` (0 commits ahead)
with uncommitted work. Per the brief, this lane does not implement B537's
arena-max region rule; Completionist's arena lines keep their existing
`calm` region summaries. When B537 lands, its one rule for `area_progress`
consumers applies to Arena Helper; Completionist's item lines and the
place → row map here are independent of it.

## Known not working / not verified

- Live celestial weapon names not seen in stills (devsave 108 celestials
  done; only the primers group unfolded) — see above.
- Calm Lands card clipped the longest arena line at the window edge (cosmetic): fixed in review (REVIEW.md).
- Native buses wall-clock test flake under load (passes alone); unrelated.
- Run folders cleaned on x-boss and x-left (`clean --all`); stills above are
  the kept copies.

## Review corrections (B554 review)

- The census table named two weapons wrongly (Kimahri's is Spirit Lance, Lulu's
  Onion Knight); the mod read them right from `w_name` record 0 all along. The
  table above is corrected. The game's own record 0 in each installed language
  was checked against the mod's mapping (`ffx-import wname <lang>`).
