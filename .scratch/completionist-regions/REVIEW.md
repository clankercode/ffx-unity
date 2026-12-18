land with follow-ups
reviewed head 75d75e929

# B554 completionist-regions: review (independent, MiniMax-M4; the fixes are the reviewer's)

**What I reviewed.** The lane as handed over (ready `2bd1bd909`, report `03d7b1b47`, review prompt `10a078d61`).
`ffxu-dev` moved while I reviewed (`a84597351` -> `29053ec6a`); merged clean into `75d75e929`. Review commits:
`7f8a8ba45` (fail-first tests), `44c6a89cd` (the fix), `83071a7b1` (REPORT corrections). Every check below ran on
`75d75e929` unless it says otherwise; the head to land is the commit that adds this file.

## Findings

1. **Fixed: the lead's finding, the card cut a line at its edge.** The card's lines were rows of one `list`; a list row
   is a button whose words never wrap, drawn inside a scroll view that clips, so any line longer than the card was cut
   ("· Monster Arena: Every Arena Creatic…" under Calm Lands). Every card line is now its own `text` item at size 15,
   the size a list row was drawn at, so a long line wraps inside the card; `max_height = 760` caps a card that would
   run off the top (the host caps that again at the layer's room less 24 px) and its body scrolls. Text is not
   shortened. Three tests hold the class (below).
2. **Fixed: weapon names read from the kernel kept the game's control codes.** `ffxu.data.kernel("w_name", 0)` returns
   the raw text with codes as tags; in Korean the charset's aliased space comes back as `{c:a}`, which a window draws
   as letters ("Tidus: 알테마{c:a}웨폰"). The mod now drops the tags, as the host's own item and gear names do
   (`MessageView.Clean`), and keeps the game's literal braces; a name that is nothing but codes counts as no name.
3. **Fixed (docs): the REPORT's census named two weapons wrongly** (Kimahri's "Spear of Shaojin", Lulu's "Onions
   Knight"; they are Spirit Lance and Onion Knight). The mod read them right from `w_name` record 0 all along.
4. **Not fixed, follow-up: API 49's `navmap().region` for destination 16 changed in a shipped API without a version
   bump or changelog entry** ("bevelle" -> "sin"). Nothing bundled depends on it (below) and `docs/modding.md` says so
   in place, but the API 50 section still promises "Everything in API 1 to 49 stays". The lead should decide whether
   to note the change there or bump the version.
5. **Not fixed, follow-up: Korean weapon names lose the space the `{c:a}` alias stood for** ("알테마웨폰", not
   "알테마 웨폰"). The decode emits the alias as a tag rather than a space, and the host's `Clean` drops it the same
   way, so every Korean item and gear name has the same gap. The fix belongs in ffx-text's decode or the host's
   `Clean`, not in one mod.
6. **Not fixed, follow-up: host list rows still never wrap.** Any other mod that puts long text in a `list` row gets
   it cut at the window edge. This mod no longer does; wrapping list rows is a host change.

## Checked, no change needed

- **Every member line says what is left**, in all eleven groups (the REPORT's census, read against `label_for`).
- **The `w_name` mapping is right for all seven characters**: record 0, `text_0..text_6` = Tidus, Yuna, Auron,
  Kimahri, Wakka, Lulu, Rikku (the game's own record 0 in the installed languages), and `CEL_OF_CHARACTER` maps the
  group's order onto it correctly. The read is cached per language stamp: one read for the seven names, none on
  redraw, and a failed read falls back to "<Name>: Celestial Weapon" and is not tried again until the language
  changes (new test, on the real mod).
- **Sin agrees in C#, native and Lua**: `DestRegion[16] = "sin"` (`ModHost.Api49.cs`), `region_of_dest` 16 => `"sin"`
  (`completionist.rs`), `REGION_ROW.sin = 16` (`main.lua`); Bevelle's members (`region = "bevelle"`) sit under
  destination 18, Highbridge. The live run logs row 0 as `dest 16 ... sin` ("Nothing left in this region.") and row
  19 as `dest 18 ... bevelle`.
- **Nothing else read the old "bevelle" for destination 16**: only Completionist calls `ffxu.progress.navmap()` among
  the bundled mods; Primer Helper's "bevelle" is its own guide key, never joined to `nav.region`;
  `AirshipMapDestinations.cs` maps ids 16 and 18 to the world map's Bevelle area (map geometry, not the mod API);
  `docs/modding.md` documents `sin` and the Highbridge rule.
- **Cavern of the Stolen Fayth and Remiem members are under Calm Lands**, pinned by the lane's test (Primer XXV,
  Primer XXIV, Yojimbo, Dark Yojimbo).
- **No allocation per update was added.** The update handler returns unless the menu or the NavMap is up; on the
  NavMap `ffxu.progress.read()` and `navmap()` are the host's cached tables; the card is rebuilt only when the
  cursor's row, region or destination changes; the weapon read and the tag stripping run once a language.

## The tests

- **Red first.** With the new tests and the lane's `main.lua`: `tools/unity.sh test EditMode Completionist` ->
  **14 total, 11 passed, 3 failed** (exit 8). The failures: the two card tests (a line 253.0 px wide in a 250.5 px
  row, "is whole in its box (it does not wrap)") and the weapon test (the Korean `{c:a}` in the line).
- **Green after the fix**: the same filter -> **14 passed, 0 failed**.
- **Real mod and API, not stand-ins.** `LoadCompletionist` runs the shipped `main.lua` through the real `ModHost`
  and the real `ModWindows`; the layout assertions measure the drawn `TextElement`s' own boxes against the card's,
  at 1280x720, 1920x1080 and 1024x640 and in both languages the mod shows (US and Korean game text).
- **The class, not the instance.** `CompletionistNavCardOfEveryRowFitsTheHostAndTheWindow` walks all 25 NavMap rows
  with nothing done: every line inside its card, every card under the host's 48-item cap and inside the window.
  Most lines in one card **16** (Left in Calm Lands); tallest card **430 px** in a 720 px window.

## Checks (on 75d75e929 unless noted)

- `tools/unity.sh check` -> "FFXU compile ok" (also on the pre-merge head with the fixes).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` -> ok, selects all 2 changed test classes.
  Filter: `Completion|Progress|Modding|ArenaHelper|AllocationWindowsRuleTests|UiOrderTests`
  (`.scratch/completionist-regions/filter.txt`).
- `tools/unity.sh test EditMode <filter>` -> **481 total, 480 passed, 0 failed, 1 skipped** (on the pre-merge head
  `83071a7b1`: 465 / 464 / 0 / 1).
- Native: `tools/native.sh test linux -p ffx-unity-core --lib completionist` -> **13 passed, 0 failed** (1026
  filtered out); `tools/native.sh clippy` -> clean.
- `tools/unity.sh build linux64` -> Succeeded (0 errors).
- Live run, x-left first: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-completionist-regions tools/xleft.sh --host
  x-left run --timeout 600 -- --selftest-airship-lang --devsave=108 --mods --assume-focus --airship-rows=20,23
  --airship-shots=<box>/.scratch/navshots-review --airship-prefix=airship` -> exit 0, log-scan ok (0 exception or
  error lines), self-test "PASS: row pictures 20,23 taken", 1861x1024 window, other GPU users 0.6 % on average.
  Log: `.scratch/xleft/20261218-155433-833957.log`. x-boss was not needed.
- `git diff --name-only ffxu-dev...HEAD` lists no picture, frame, clip or dump. `check-privacy.py` clean on every
  commit. Run folders removed on x-left and x-boss.

## New stills (untracked)

`.scratch/completionist-regions/live/airship-row20-review.png` and `airship-row23-review.png` (1861x1024), with
close views `airship-row20-review-crop.png`, `airship-row23-review-crop.png`; `airship-main-review.png` and
`airship-list-review.png` from the same run.

- **Calm Lands** (`airship-row20-review.png`): the NavMap with Calm Lands highlighted; bottom right the card "Left in
  Calm Lands" with three lines, the third wrapped: "· Monster Arena: Every Arena" / "Creation beaten". Card box
  x 1512..1827, y 728..867 (316 x 140 px); text box x 1529..1786, y 751..853: **17 px from the left edge, 41 px
  from the right, 23 px from the top, 14 px from the bottom**; no text pixel on the card's outermost 2 px. The widest
  line ends 41 px clear of the right edge.
- **Zanarkand Ruins** (`airship-row23-review.png`): the same screen with Zanarkand Ruins highlighted; the card
  "Left in Zanarkand Ruins" with one line, "· Dark Bahamut (Dark Aeon)". Card box x 1512..1827, y 790..867
  (316 x 78 px); text box x 1529..1742, y 813..854: **left 17, right 85, top 23, bottom 13 px**; no text pixel on
  the outermost 2 px.
- For comparison, the lane's old still `airship-row20.png` (1280x720, old code): the third line ends 11 px from the
  card's right edge, cut mid-word.

## Implementer quality (muse-ember)

Solid and honest work. The substance was right: every group's line names what is left, the weapon mapping is correct
for all seven characters, the Sin split agrees in all three layers, the Calm Lands sub-places are pinned by a test,
and the REPORT said plainly what was not working. Two gaps: the card clip was found by the lead, not by a layout
test, and was reported but left; and the kernel text's control codes were not considered, so Korean weapon names
would have shown `{c:a}`. The census table also had two wrong weapon names, a documentation slip only. A layout
assertion over every row and a look at a non-English name would have caught the first two before hand-over.

## Follow-ups for the lead

- API 49's `navmap().region` change for destination 16: a note in the API 50 section or a version bump (finding 4).
- The Korean aliased space in ffx-text's decode / the host's `Clean` (finding 5).
- Host list rows that wrap (finding 6).

## Owner check

In a build with this lane: open the airship's destination screen and put the cursor on Calm Lands. The card's third
line now wraps onto a second line ("· Monster Arena: Every Arena" / "Creation beaten") and nothing is cut, at any
window size. Sin shows "Nothing left in this region."; Bevelle's to-dos are under Highbridge. In Korean, open
Esc > Mods > Checklist > Celestial Weapons: the weapon names are the game's own Korean names with no "{c:a}" in
them.
