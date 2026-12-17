land with follow-ups
reviewed head 319151fad

# Review of lane B464 autobattle-editor (four rounds)

Reviewer: glm-5.4, high. Lane: muse-wonder-1.0 over two rounds, ready `0ae1c4617`, report `01aa259ca`.
Branch `lane/autobattle-editor`. `ffxu-dev` was merged four times during the review: `5543e9445`, `65ec0acc3`
(202 commits on: B506 arena-helper, B400 completionist, B511, B526, B531), `1ab380329` (171 more, to `40a881247`)
and `319151fad` (83 more, to `d4b8294bb`, after round 4's last fix: no conflict; none of the 83 touches
`ModWindows.cs`, `UiOrder.cs` or the mod, and `docs/modding.md` took another lane's paragraph beside mine).
No lane in `ffxu-dev` has API 48 (B506 is 50, B400 49), so this lane keeps 48 under the host's current API 50: a mod
at 48 gets the `flow` item, a mod below it nil. The merges took `ffxu-dev`'s side for `ModManifest.CurrentApi` (50)
and the `CurrentApi` pins, both sections in `docs/modding.md` (48, then 50), and both sides in `ModWindows.cs` (this
review's cascade and cap beside B506's resize code and B526's under-minimap memory). One slip of mine in the second
merge, which the compiler found at once: B506's block in `ClampDraggedOrHeight` had lost its closing brace, so the
merge commit as first committed (`33b085011`) did not compile (CS0106, CS1513). The brace is back and the merge
commit was amended (`65ec0acc3`). The third merge (`1ab380329`) conflicted in `ModHost.cs`, `ModWindows.cs` and
`docs/modding.md`; both sides are kept.

Round 3 is the owner's report of 2026-12-18 00:47 (build 235, Macalania): "[P] didn't work to unpause it,
and i pressed resume but the UI disappeared? it might have crashed." Both are fixed, test first (the turn, T1 and T2).

Round 4 is the lead's reading of a still of mine, the editor with a 63-rule profile at 1280x720
(`.scratch/autobattle-editor/still/b-before/editor_rules_rem.png`): two product bugs, fixed test first (W5, W6),
and a third that came out of the stills the lead asked for around them (W7). `ffxu-dev` moved on by 83 more commits
while round 4 ran (to `d4b8294bb`); they are merged (`319151fad`), and every number and still below is from that tree.

## Findings and fixes

One test a finding, in `ModdingB464ReviewTests.cs`; each fails on the lane's own code (RED #4 and RED #5 below).

### Windows and frames (the host)

- **W1. The opaque classes went too wide** (the lane's `6084e078a`). It turned `.ui-panel` into an rgb() colour too:
  that class is FFXU's own menus and every mod's bare window, and the two blitz cards lost their alpha as well.
  The lane's own test read `.ui-panel` at 1. Bare windows must stay clear. Fix `4a533243f`: a window is opaque
  when its frame asks for it (`ModWindowFrame`), not by its class; the three are back at 0.96, 0.80 and 0.72.
  Test `ReviewB464PanelsAndBlitzCardsKeepTheGlassTheyHad`. Every user of the three USS classes was grepped.
- **W2. The editor's windows went under a held Esc menu**, and the editor opens from that menu. Fix `e69ae5ded`:
  the manager, the editor and the chart are framed windows, so they show over it, as B422's windows do.
  Test `ReviewB464TheEditorsWindowsOpenOverTheEscMenu`.
- **W3. The cascade.** The diagonal step, once the layer's edge clamps it, was no step for windows nearly as tall
  as the layer: the editor's three came back onto the one before, its title bar and [x] under it. The stack also
  ran off a 1280x720 screen and drifted. Fix `e69ae5ded`: when the stepped place covers a title bar the window
  walks along x to the first place with every title bar on show (or the best there is); the walk runs again only
  when the windows behind, the layer or the window's own size change; a window hidden is back on its anchor.
  The first window and a dragged window are not moved (the lane's rule, kept). The step is worked out from the
  windows behind each time, never stored, so a room change or a mod reload starts from the anchor.
  Tests `ReviewB464TheEditorStackStaysInsideThreeScreensAndDoesNotDrift` (1280x720, 1920x1080, 2738x1338, a
  hundred openings without drift) and `ReviewB464AWindowThatIsFirstAgainIsBackOnItsAnchor`.
- **W4. A window taller than its layer's room was not cut to the room on its first layout**: the chart stood 717 px
  in a 720 px layer (3 px from its bottom edge), a `max_height = 760` window 760 px. The lane put the cap on only
  when the layer's size changed. Fix `e69ae5ded`: the cap is put on again whenever the layer's or the window's size
  changes. **Corrected in `b4ae9b7d0`.** That first fix also took the frame off the cap, on the theory that UI Toolkit's
  `max-height` limits the content box. It does not: measured after the second merge, a 180x90 window with a 22 px
  frame lays out 180x90 (its content rect is 150x68), so `max_height` is the whole window and nothing comes off it
  (the first fix made such a window 22 px, 20 in Classic, shorter than a mod asked for). `CapFor` and
  `View.CapChrome` are gone with it; `docs/modding.md` says "the window's most, frame included", which was right.
  Test `ReviewB464AMaxHeightWindowFitsItsLayerFrameIncluded`: 696 px in a 720 px layer, 760 in a 1080 one, both
  looks, the frame inside the size.
- **W5. The rule list was not clipped** (round 4, the lead's finding). With 63 rules, rows 10 to 17 drew on through
  the rule's own section ("Rule 1 (chest_steal)" on top of row 10) and between the On/Off, Character, When, Action,
  Target, Move Up, Move Down and Delete Rule buttons, and row 17 below them. A `list` was a plain box, and that went
  wrong two ways, one class. In a window of a fixed height UI Toolkit squeezes the box that can give up height, and
  its rows went on painting below it. In a window whose body scrolls (every `max_height` window since lane B400's
  round 3, which this lane merged without looking at its own windows again) nothing squeezes it at all: a list or a
  chart stands as tall as its content, and the section with its buttons is that far down the body's scroll (1,638 px
  for 63 rules; this lane's chart 3,654 px for 50 rules, in a 696 px window).
  Fix `c9bca53e9`. A list is a ScrollView now: it clips what does not fit and scrolls with the wheel, the scrollbar and
  the pad's right stick (4 px kept clear of its scrollbar while it scrolls), and a newly selected row is brought
  into view. **The room rule** (`FitRoomItems`, each tick of a window that has a list or a chart over a scrolling
  body): a list takes the height that leaves the rest of the window its first screen, never more than its rows and
  80 px at the least; more than one long list share what is left levelly. What follows the list is shown whole
  while it asks for no more than 55% of that screen; a taller rest is cut there (the body scrolls for it) and the
  list keeps the other 45%. The room is worked out against the window's most (its `max_height`, the layer's room, a
  height of its own), not the window as it stands, so a list grows back when the layer grows; it is read from the
  layout of the frame before, so a window just shown stands one frame unbounded at most. A chart without a
  `max_height` of its own gets the same room. In a window of a fixed `height` nothing is written: there UI Toolkit's
  own squeeze gives a list what the rest leaves. **The stick**: a list or a chart takes the pad's right stick when it
  has at least as much to show as the window's body; one that fits leaves the stick to the body.
  In EditMode (a 720 px layer) the editor's window is 696 px and its body's screen 642: the rule's section with its
  nine buttons is 333 px (52%) and stays whole; the list is 309 px. Live in battle, where the editor asks for the
  safe area, the window is 610 px (y 86 to 695 at 1280x720): the list is 310 px (y 136 to 445) with nine of the 63
  rules on show, each a row of two lines 34 px high, and the first line of the tenth cut at the box's edge;
  `Rule 1 (chest_steal):` stands at y 446 and its nine buttons run from y 464 to 684, all inside the window. The
  cost is in lane B400's
  checklist, whose window has the other shape (eleven groups, 308 px, then the member rows of the group that is
  open): no share keeps both windows whole, so its groups list is cut to 289 px there, ten groups on show and the
  eleventh under the list's fold (the list scrolls a little); the wheel and the stick still scroll its body, and
  B400's own test for that passes.
  Three slips of mine on the way, each caught by a test: the first formula gave the list the whole screen (GREEN7:
  everything after it below the window); the next, "what is left after the rest, 80 px at the least", crushed the
  checklist's list to 80 px, which then took the stick (GREEN8: B400's test red); with the share, that list was cut
  19 px and, being scrollable, took the stick again (GREEN9). Hence the 55% share and the stick rule.
  Test `ReviewB464GALongListClipsAndWhatFollowsKeepsItsPlace`: the editor's shape with 63 rules (no row on show
  reaches the section; the section and its buttons end inside the window and the body has nothing to scroll; the
  list is a ScrollView that clips and scrolls; picking rule 63 brings it into view; the stick scrolls the list); two
  long lists share the room and a button after them ends inside the window; the checklist's shape (a list over a
  rest taller than its share keeps at least its share and never more than its rows; the body scrolls; the stick goes
  to the body and not the list); a list in a window of a fixed height; one that fits (four rows: as tall as they
  are; one row: 80 px).
- **W6. The battle HUD drew over the editor** (round 4, the lead's finding, same still). The party panel (Yuna, Auron
  and Rikku with HP and MP) painted on top of the Edit Profile window and hid Move Up, Move Down and Delete Rule.
  Every mod window sat under the game's UI tier: right for a counter, wrong for a window with buttons, and this
  editor is worked in battle (its panel is there). Lane B349 (hud-overlaps) is about HUD pieces keeping out of each
  other's way and says nothing of mod windows. Fix `5a35e0029`: while a battle is on, a framed, screen-anchored window
  with something to click in it (a button, a list with `on_select`, a tab) goes to a layer right over the game's UI
  tier (`UiOrder.OverHudLayerName`, a full-screen twin under it), placed after the last game-UI anchor and before
  battle feedback, Scan, name entry, the Esc menu, toasts and the bug report (`UiOrder.PlaceOverGameUi`, each frame
  of a battle; it moves nothing while both layers are in place). A window with nothing to work in stays under the
  HUD, out of battle every window is back under it, and the battle results and the field's menus keep painting over
  mod windows. Tests `ReviewB464HAWindowThePlayerWorksInDrawsOverTheBattleHudInBattle` (a window with a button in
  battle is drawn after the battle HUD and before the feedback layer; out of battle it is under the HUD; a window
  with no control stays under it) and, in `UiOrderTests`,
  `AModLayerOverTheBattleHudSitsOverGameUiAndUnderFeedbackScanAndTheFrontTier`.
  **Corrected in `dac80ccb7`.** My first live still of a battle with that layer
  (`still/b-overhud/battle_rule_rem.png`, taken on `bafed7e9f`) showed the rule too wide: the mod's own panel, which
  asks `avoid_hud = true`, went to the layer over the HUD as well, and with its quick rules open it covered the
  party's HP and MP (before the layer, the party panel covered the lower rows of the quick rules instead). A window
  that asks to keep out of the HUD's way has said the HUD comes first: `PlayerWorksIn` leaves it out, so it stays
  under the battle HUD, buttons or not. Of the bundled mods only the autobattle panel asks `avoid_hud` in battle;
  the others that ask it are field windows and boss bars, which do not change. The editor does not ask it and still
  draws over the HUD. Test `ReviewB464JAWindowThatKeepsOutOfTheHudsWayStaysUnderIt` (red without the fix, RED6).
- **W7. A centred window that grew after it was shown kept the translate of its old size** (round 4). The lead's
  theory for the chart's window was a stale translate, 20 px. A live still says no for the window as it ships:
  `still/grow-before/grow-at-12.png` has its title bar at y 12, fully on screen (the cap is 696 in a 720 px layer,
  frame included), so the cap test was changed to read the translate too only after that still agreed. The bug is
  real for a window that changes size later: a centred window is placed with left and top at 50% and a translate of
  minus half its size, and UI Toolkit resolves a percent translate against the size its transform was last computed
  for, so a window that grows 8 s after it opens stood 165 px off the bottom of a 720 px screen
  (`still/grow-before/grow-at-22.png`: its title bar where its body began). The lane's cap test read the layout
  only, which was right, and so could not see it. Fix `c406b6faa`: each frame a window's laid-out size is compared with
  the size its translate was written for, and the translate is rewritten in pixels when they differ (`ReAnchor`).
  Test `ReviewB464IAWindowThatChangesSizeStaysOnItsAnchor` (a centred window grows past the layer's cap: its top
  stays centred, its bottom stays on screen, then the translate is in pixels).

### The flow chart

- **C1. A flow past the host's caps stopped the mod.** The host kept 48 nodes and 64 edges, and an edge to a
  node past the cap raised "flow edge names unknown node". The chart is two nodes a rule, so it stopped at 24
  rules: picking a 50-rule profile took the mod and its UI. Fix `078b10e7f`: the caps are 240 each (119 rules
  on one chart); a graph past either is cut to its first nodes and edges, the edges to a cut node are counted
  (`FlowGraph.CutNodes`, `CutEdges`) and the chart says under its last row how much is not on it. A whole
  graph with an edge to nowhere is still the mod's typo. Tests `ReviewB464AFlowPastTheHostCapsIsCutAndSaysSo`
  and `ReviewB464TheChartHoldsAFiftyRuleProfile`.
- **C2. The chart was built in the click.** One click on a 50-rule profile redrew all four windows on the spot,
  15 ms, and the mod was stopped. Fix `7ba69b805`: a handler changes the rules, saves, and asks for what is
  out of date (`app:redraw`); one background task builds the rule lists, the chart's graph and the Esc menu's
  rows, a bounded slice a resume, and shows a window as soon as its own part is built. An idle frame with the
  editor open does nothing (4.5 us a tick, 0 B). Tests `ReviewB464PickingALongProfileKeepsTheModRunning`,
  `ReviewB464EditingALongProfileKeepsTheModRunning` and `ReviewB464AnIdleFrameWithTheEditorOpenAllocatesNothing`
  (a pin, it passes on the lane's code too).
- **C3. Only a changed graph rebuilds the chart** (round 3). The host read a flow item's graph as a new graph
  on every `ffxu.ui.set`: it read the node and edge lists again and handed the view a new graph object, so the
  view rebuilt every box for each turn's route (240 boxes for a 119-rule chart, 13.6 ms in EditMode) where it
  only had to light the new route. Fix `808538352`: a graph with the same nodes and edges in the same width is
  the graph the item holds (no layout, no new boxes; the view restyles the lit route). Test
  `ReviewB464TheChartKeepsItsBoxesWhenOnlyTheRouteChanges`.
- **C4. The chart stood as tall as its rules in a window whose body scrolls** (round 4, on the third merge: lane
  B400's round 3 wraps the body of every `max_height` window in a scroll area, so nothing squeezes a chart or a
  list any more; the chart test `ReviewB464TheChartHoldsAFiftyRuleProfile` was red on the merge alone). It gets
  the room rule's height like a list (`c9bca53e9`); the test reads layout plus the box, its height style and the
  window's size on screen.

### The turn (round 3: the owner's report)

- **T1. Resume, Step and the turn's own event decided the turn on the spot.** `toggle_pause` released the held
  turn by walking every rule, lighting the chart and submitting the pick in the click, and so did `step_once`
  and the `autobattle_turn` handler. That is 7,200 Lua steps on the default profile, and it grows with the
  profile: about 600 steps for a rule that matches nothing. On a profile of 119 rules the Resume click was
  79,066 steps and 20 ms (EditMode): the host stops a mod that goes over an event's 4 ms budget, and the mod's
  windows go with it. That is the owner's line: "[mod smart-autobattle] took too long and was stopped; see
  Mods › Logs (on_click: over its 4 ms budget)". The editor already did its work a slice a frame (C2); the
  turn did not.
  Fix `dd59638cb`: the event, Resume and Step only hand the open turn to a task (`ffxu.task`). The task walks
  the rules 12 at a time (`Rules.DECIDE_A_SLICE`, a yield between slices), and the chart and the pick are their
  own resume; the turn is held from the event until the pick is submitted (`sync_hold` holds while the mod is
  paused or a decision is under way). A Pause or a Step pressed while a long profile is being walked is
  honoured (asked again after the walk). With no task free (a mod has 8) the turn is decided in one go.
  Also: `Rules.decide` walked every failing `when` twice (the answer, then the reason); once now.
  Tests `ReviewB464ResumeAndStepDecideTheTurnOutsideTheClick`,
  `ReviewB464ALongProfilesTurnIsDecidedASliceAResume` and `ReviewB464ALongProfilesResumeDoesNotStopTheMod`
  (the owner's click, then again under the smallest event budget).
- **T2. "[P] didn't work".** Neither the game's own P pause nor the paused hold: the bind was refused at load.
  P is FFXU's free camera since lane B497 ("Pause game (free camera)", in build 235), `ModKeys.Bind` refuses
  it for the mod ("P is held by FFXU"), and the mod threw the answer away and still showed "Pause [P]". O is
  the mix tracker's when it runs, so "Step 1 Turn [O]" was wrong live as well.
  Fixes: the host `3d28b24a4` (`ffxu.keys.bind` answers `true` and the key it bound, by its Input System name,
  or `false` and who holds the key; a refused bind, silent until now, is a line in the log); the mod
  `a0799afa2` (each bind takes its first choice that is free: pause P, T, G; step O, L, Y; the panel's buttons,
  the "Paused" line and the Esc menu's rows name the key that was bound; with no key free the buttons do it).
  Tests `ReviewB464ThePauseAndStepKeysAreBoundAndNamedOnThePanel` and
  `ReviewB464FfxuKeysBindAnswersTheKeyBound`.

### Profiles

All in `7ba69b805`, the mod's `main.lua` and `lib/editor.lua`.

- **P1. A bundled profile the player deleted or renamed came back at every load** (the seeding).
  Test `ReviewB464ADeletedOrRenamedBundledProfileStaysGone`.
- **P2. Import opened the system file picker**, which is not a mod's to open. It lists the .txt files in the
  mod's export folder now. Test `ReviewB464ImportTakesWhatIsInTheExportFolder`.
- **P3. A file name the sandbox could not read back was offered** (a space in it, a reserved device name).
  Not offered now. Test `ReviewB464ProfileNamesTheSandboxRefusesAreNotOffered`.
- **P4. A profile with a line the mod could not read was still edited**, and an edit saved over the file.
  It is played as far as it reads, said in a toast with the lines in the log, and not edited until it is fixed
  by hand and picked again. Test `ReviewB464TheEditorRefusesAProfileItCouldNotReadWhole`.
- **P5. A refused write was not told once.** One toast ("profile not saved"), the reason in the log.
  Test `ReviewB464ARefusedProfileWriteIsToldAsOne`.
- **P6. Deleting the profile in use said nothing.** Its neighbour becomes the battle profile, and the toast
  says so. Test `ReviewB464DeletingTheActiveProfileSaysWhichOneTookOver`.
- **P7. The profile in use did not stay whole until another was read**: a pick while another was being read
  could save under the wrong name. A pick is parsed by a task, a second pick supersedes, an edit keeps the
  profile in use, and nothing is saved under a name just deleted.
  Test `ReviewB464TheProfileInUseStaysWholeUntilAnotherIsRead`.
- **P8. `Rules.serialize_profile` used `string.format` a column at a time** (35 us a row against 5, and every
  edit saves the whole profile). Its columns are joined now; the text is the same
  (`ReviewB464ASaveWritesTheProfileTextItAlwaysDid`, a pin).

Checked and right as the lane wrote them: names never come from the player (create and copy make their own
names, a rename is copy and delete), and every file goes through `ffxu.files`, whose writes are atomic and
contained; `ffxu.keys.bind`'s choices are read from `mod.toml` and `settings.toml`; the API gate is one place,
`ModHost.Api2.cs` (`m.Manifest.Api < 48` for the `flow` item), and the level's table functions are nil below
48 like every earlier level's. The Lua budget is the same for the editor as for the rest of a mod (the owner's
line is that budget at work). The editor's hooks reach files through the sandbox and nothing else.

## Stills (x-boss, hidden, 1280x720)

Before, the two the lead read and the two the grow question asked for:
- `still/b-before/editor_rules_rem.png`: the editor with a 63-rule profile, Remastered. Rules 10 to 17 through
  the rule's section and its buttons, the party panel (x 865 to 1266, y 587 to 703) over the window's lower right.
- `still/grow-before/grow-at-12.png`: the capped, centred window a second after it opened: title bar at y 12,
  border rows 12 to 14, bottom border at y 712 to 713.
- `still/grow-before/grow-at-22.png`: the same window after it grew: top border still at y 277, rows on to y 719,
  165 px of it off the bottom.

After, all under `.scratch/autobattle-editor/`, on `319151fad` unless said, and measured by reading the pixels:
- **`still/b/editor_rules_rem.png`, the one to look at**: the editor with a 63-rule profile, in battle,
  Remastered, 1280x720 (stamp 20261218-094751-3133297; the profile was the box's copy of the mod's `default.txt`).
  The window is x 776 to 1143, y 86 to 695. The rule list is its own box, y 136 to 445, with a scrollbar at its
  right edge: rules 1 to 9 whole, each a row of two lines 34 px high (separators at y 169, 203, ... 441), the first
  line of rule 10 cut at y 445, and nothing of rules 10 to 17 below the box. `Rule 1 (chest_steal):` stands at
  y 446, then its nine buttons one under another from y 464 to 684 (On/Off, Character, When, Action, Target,
  Move Up, Move Down, Delete Rule, Add Rule), the last 11 px above the window's bottom edge. The window is over
  the party panel, of which only x 1143 to 1266 shows (the HP and MP numbers are under the editor), and over the
  left part of the mod's own panel.
- `still/b/editor_stack_rem_720.png`: the same run with the chart and the manager open too. Chart x 96 to 479
  from y 105, manager x 512 to 767 from y 178 to 541, editor x 776 to 1143 from y 86 to 695: three title bars on
  show, all inside the screen.
- `still/b/battle_rule_rem.png`: the mod's own panel with its quick rules open on the same 63 rules, in battle.
  The party panel is whole and on top (x 865 to 1266, y 587 to 703: Yuna, Auron and Rikku with HP, MP and OD);
  the lower rows of the quick rules run under it (follow-up 16).
- `still/b-overhud/battle_rule_rem.png`: the same picture on `bafed7e9f`, before `dac80ccb7`: the panel had gone
  to the layer over the HUD and its rows covered the party's HP and MP. That is the regression W6's correction
  names. `still/party-cmp.png` puts the party panel's corner of three stills side by side with labels:
  `b-before` (the lane's tree: the party panel on top), `b-overhud`, and the final head.
- `still/a/editor_rules_rem.png` and `still/a/editor_stack_rem_720.png`: the stock profile (stamp
  20261218-094731-3122863). The window is x 776 to 1143, y 125 to 659, the lane's layout: the list's seven rules
  (14 lines) run from y 172 to 412, `Rule 1` stands at y 418 and the nine buttons from y 427 to 648, all inside
  the window; the party panel shows at its right as in the 63-rule still.
- `still/grow/grow-at-12.png`: the capped, centred window ("Cut by the room", `max_height = 760` on a 720 px
  layer) a second after it opened: border rows y 12 to 14 (the bright row is 13), bottom border y 712 to 713,
  x 808 to 1015. The title bar starts at y 12 and is fully on screen.
- `still/grow/grow-at-22.png` and `still/grow/grow-at-32.png` (stamp 20261218-094809-3142601): the second
  window ("Grew: 96 rows") after it grew: top border y 56 to 57, bottom border y 663, x 296 to 503, centred again
  and whole on screen (before: `still/grow-before/grow-at-22.png`, 165 px of it off the bottom).

## Commits

| Commit | What |
| --- | --- |
| `fd2a76571` | the review's tests of rounds 1 and 2 (one a finding) |
| `078b10e7f` | flow chart capped at 240 nodes or edges, cut and says so (C1) |
| `4a533243f` | panels and blitz cards get their glass back (W1) |
| `e69ae5ded` | windows above Esc; cascade capped and reset; max_height (W2, W3, W4) |
| `7ba69b805` | editor draws in slices; profiles kept whole (C2, P1-P8) |
| `332da8933` | docs/modding.md after rounds 1 and 2 |
| `21922d315` | the round-3 tests |
| `3d28b24a4` | host: `ffxu.keys.bind` answers the key bound; a refused bind is logged (T2) |
| `808538352` | only a changed graph rebuilds the chart (C3) |
| `a0799afa2` | the pause and step keys take a free key (T2) |
| `dd59638cb` | a turn is decided by a task, not in the click (T1) |
| `8acf13df8` | docs/modding.md for round 3 |
| `33b085011` | merge of `ffxu-dev` (second time), as first committed: B506's block short one brace, did not compile |
| `65ec0acc3` | the same merge, amended: the brace back (compiles) |
| `b4ae9b7d0` | `max_height` is the whole window: the frame stays in the cap (W4 corrected) |
| `1ab380329` | merge of `ffxu-dev` (third time): 171 commits, three conflicts, both sides |
| `c406b6faa` | a window that changes size is put again on its anchor; the cap test reads the translate (W7) |
| `c9bca53e9` | a list in a mod window is a clipped scroll area of its own: room rule, stick rule, chart (W5, C4) |
| `5a35e0029` | in battle a window the player works in draws over the HUD (W6) |
| `bafed7e9f` | docs/modding.md for round 4 |
| `dac80ccb7` | a window that asks `avoid_hud` stays under the battle HUD (W6 corrected: its test and the docs line) |
| `319151fad` | merge of `ffxu-dev` (fourth time): 83 commits, no conflict |

The merges are reviewed as one tree with the rest: the union filter below was widened to every window test,
since `ModWindows.cs` is B506's and B526's as well now.

The round-3 commits and the round-4 commits were each made from one verified tree: they are verified together
(GREEN5 and the final run below), not one by one; each one's own test is named above. Of round 4, A and B
compile alone (both compile ok, `review-checkA.log` and `review-checkB.log`); the chart test is red from the
merge until B, since B400's body scroll is what stands the chart at its full height.

## Checks

All on this machine (x-boss), EditMode, `tools/unity.sh`.

**Tests are real guards.** RED #4 (round 3): the round-3 tests on the lane's own product code (the 11 product
files the review changed, checked out from `5543e9445`; `.scratch/autobattle-editor/review-red4.log`):
428 run, 404 pass, 24 fail. The 24 are the 22 review guards (16 of rounds 1 and 2, 6 of round 3) and the two
lane tests the review updated (`AutobattleManagerListsCreatesCopiesRenamesAndDeletesProfiles`, which now
imports from the export folder, and `EveryBundledToastFitsTheFeedsRowOrIsListedWithHowItReadsCut`, 62 toast
texts). Three review tests pass there because they are pins, not guards (`AnIdleFrame...`,
`ATurnLightsTheChartOfALongProfileAtOnce`, `ASaveWrites...`). All `SmartAutobattleTests` pass on the lane's
code: they pin the lane's behaviour and keep passing after.
The owner's line is in RED #4 as the failure message of two tests: "took too long and was stopped; see Mods ›
Logs (on_select: over its 4 ms budget)".

RED #5 (round 4): the final tests on the merged tree with the two product files as the merge left them
(`.scratch/autobattle-editor/review-red5.log`): 513 run, 507 pass, 5 fail, 1 skip. The five are the round's
guards on the unfixed tree: the list's test ("the rule's section and its buttons end inside the window; below
its bottom edge: Rule 1 ..."), the HUD's
("in battle there is a layer over the battle HUD for the windows the player works in"), the chart's (its box
3,654 px), the cap test's ("the translate is in pixels") and the anchor's ("six rows: the translate is in
pixels").

UiOrderTests' new test is not in that run: it names the two new layers, so it does not compile without the
fix; `ReviewB464HA...` is W6's guard.

RED6 (round 4, W6 corrected): the new guard on the tree before its fix
(`.scratch/autobattle-editor/review-red6.log`, `unity-EditMode.YHyELYn7.xml`): 1 run, 0 pass, 1 fail, "a
window that asks avoid_hud stays under the battle HUD: the HUD comes first for it, buttons or not. Expected:
same as <VisualElement mod-windows-safe>, But was: <VisualElement mod-windows-over-hud>". With the fix, before
the fourth merge: `Modding|ModWindowFrameTests|UiOrderTests`, 424 run, 423 pass, 0 fail, 1 skip
(`review-green12.log`, `unity-EditMode.1Oy4Hy51.xml`).

Earlier RED runs, same direction: rounds 1 and 2, 397 run, 385 pass, 12 fail (`review-red3.log`); round 3
before its fixes, 24 run, 18 pass, 6 fail, all six new tests (`review-red3e.log`), T1's with the owner's
"(on_click: over its 4 ms budget)".

**GREEN.**
- Round 3's filter (the review tests, `SmartAutobattleTests`, the key tests): 47 run, 47 pass
  (`review-green5.log`). Before it, one compile error of mine (CS0103: `ModKeys` is in `FFXU.Runtime`) and
  one wrong expectation in my own keys.bind test (46 of 47), both fixed.
- The box model, after the second merge (a scratch test, since deleted; `review-box.log`, 2 of 2 pass): a
  window of 180x90 with a 22 px frame lays out 180x90 and its content rect is 150x68; a `max_height = 300`
  window with the first W4 fix in stood 278 px. That is what withdrew the frame subtraction (W4).
- Round 4, the union filter, nine runs while the three fixes took shape (`review-green2.log` to
  `review-green10.log`), 514 run each: 4, 2, 2, 2, 2, 2, 1, 2 and 3 failed, then none. What each run left
  red is W5's story (the list's box, the room rule, B400's stick) and, early, the anchor's and the cap test's
  translate. GREEN10: 514 run, 513 pass, 0 fail, 1 skip.
- The union filter on the final committed tree, `ffxu-dev` merged a fourth time: 515 run, 514 pass, 0 fail, 1 skip
  (`review-final.log`, `unity-EditMode.PxbkfYHB.xml`, on `319151fad`; the 515th is W6's second guard). Before the
  fourth merge the same filter gave 514 run, 513 pass, 0 fail, 1 skip on `bafed7e9f` (`unity-EditMode.R7BUpGQb.xml`).
- `tools/unity.sh check`: compile ok (`review-final-check.log`).
- `tools/unity.sh build linux64`: the player built on `319151fad`; Settings, ProjectSettings and Packages, which
  the build re-saves unasked, were put back (tree clean).
- `python3 -I tools/check-test-filter.py` with the union filter: accepted, it selects all seven classes the
  diff touches.

`TasksGoWithTheirModOverAHundredReloads` failed once in round 4 (GREEN9: "no reloaded mod (and its tasks'
scripts) is kept alive", Expected 0, But was 1) and passed in the eight runs before and after it on the same
code paths: the known reload flake. Nothing in this round touches a reload: the list's callbacks are static
methods and hold no reference to a mod.

Reading stills cost me two slips this round, both caught before anything was written from them: I first read the
stock profile's list as seven single lines with empty space below (it is seven rules of two lines each, the
lane's own layout), and I took two images of one result the wrong way round, which for a moment put the W6
regression in doubt. `still/party-cmp.png`, three stills side by side with labels, settled it.

**The numbers of T1** (EditMode, steps are the host's Lua step count, 20,000 free steps a call):
before, a default turn 7,200 steps; the Resume click 7,170 steps, 4.10 ms with the chart open; a 119-rule
profile that matches nothing: the turn 79,140 steps (24 ms), Resume 79,066 steps (20 ms), Step 79,000.
After: a 119-rule turn's event 150 steps (0.19 ms), its task 11 resumes, the longest 12,735 steps; under the
smallest event budget the longest call is 8,753 of the 20,000. Default profile: the event 144 steps, the
Resume click 793 steps (0.27 ms), its task 1 resume of 6,901 steps.

**Cost** (work = main-thread work minus sleeps and waits, mean/p95/p99; x-left, the GPU to itself,
`--bench=battle --bench-auto-battle --bench-seconds=20 --devsave=7 --battle=8,0,4`). Three runs of 20 s one after
the other on `319151fad` (09:54 to 09:56), 1861x1024 Remastered. No mods: 268.4 fps, p99 5.85 ms; work
3.41/4.56/5.51 ms, render 1.01/1.42/1.55, GPU 2.57/3.86/3.92; 380 draws, 2.9 KB GC a frame. The host with no mod:
264.6 fps, p99 5.74 ms; work 3.47/4.67/5.60, render 1.02/1.42/1.54, GPU 2.61/3.90/3.94; 383 draws, 2.9 KB. The
host with Smarter Autobattle alone (`ffx mods: 1 of 1 running`): 281.8 fps, p99 5.35 ms; work 3.26/4.40/5.12,
render 0.90/1.14/1.37, GPU 2.46/3.54/3.78; 351 draws, 3.5 KB. The run with the mod is not slower than the two
without it: 265 to 282 fps is the spread between runs, as the two runs without any mod show. Two numbers I report
without explaining them: the mod's run drew 351 draws against 380 and 383 (the 09:56 run before it, 352), and
0.6 KB more GC a frame. A bench run opens no editor, so this says nothing of the editor's windows.

The lane's own figure (+0.46 ms mean, +2.58 ms p99) was all the bundled mods against none, 9 of 18 running
with the mix tracker among them, on a shared x-boss. The p99 is not the editor ticking while closed (an idle
frame with it open does nothing) and not the chart unless it is open: it is the frame of a turn, which before
T1 carried the whole walk, and the chart's rebuild before C3. Both are above now. Round 4's room rule runs each
tick only for a shown window that has a list or a chart, reads the layout of the frame before and writes a
height only when it changes; the over-HUD layers are placed each frame of a battle and move nothing once in
place.

**Live.** The lane's self-test (`--selftest-smart-autobattle=editor`: it opens the manager, the editor and the
chart, edits a rule and checks the chart's route) on `319151fad`, x-boss hidden, 1280x720, devsave 110 (map 327),
`--battle=88,0,12`, the bundled mods on: PASS with the stock profile (stamp 20261218-094731-3122863,
"manager+editor+flow ok; stepped route lit: start>r3?>r3a") and PASS with 63 rules in the box's copy of the mod's
`default.txt` (stamp 20261218-094751-3133297, the same line). Both logs carry the two refused binds with what took
their place (P is the free camera's, so the pause key is T; O is the mix tracker's, so the step key is L) and no
"took too long" line. After the 63-rule run the box's profile was the stock one again ("the stock profile put
back: yes"); the worktree's `default.txt` was never touched and `git status` was clean. The same two self-tests
passed on `bafed7e9f` at 09:26. On devsave 7 (map 70) the self-test ran out of its 180 s twice this morning,
waiting for the battle to settle (06:45 and 06:48), which is why 110 is the save here; the longer probe is
follow-up 18.

## Implementer quality (muse-wonder-1.0, two rounds)

Well:
- Test first, and it showed it: 18 tests red on the code before the lane, then 683 of 683 on the merged tree;
  the sent-backs of round 2 (opaque frames, the cascade step, the wrapped row value) each came back with a
  test that failed first.
- The API clash was handled the right way: `ffxu-dev` merged, 47 left with B518, this lane on 48, the flow
  parser in its own file with one gate, and every `CurrentApi` pin moved.
- The `flow` item is a real host feature (graph, layout, view), not a mod-side hack, and the mod stays
  event-driven: 0 B an idle frame.
- The live evidence was there: a self-test in both looks and two sizes, with stills, and a report that says
  what is not done.

Badly:
- It never measured a click or a turn. Everything that grows with a profile ran inside a handler: the chart
  in the pick (15 ms, the mod stopped), the turn in the event and in Resume (7,200 steps, 79,000 on a long
  profile). Its cost claim was true and beside the point: idle frames allocate nothing.
- The feature outgrew its own host and nobody looked: the chart is two nodes a rule and the host kept 48.
  The brief's "a 50-rule profile still lays out" had no test, and would have failed.
- A class fix was not checked against the class's users (W1), and its test pinned the wrong value.
- The keys: the bind's answer was thrown away, so the panel named a key the mod did not have. The lane merged
  `ffxu-dev` the day B497 took P and never pressed its own key on the merged tree.
- The profile manager was built for the happy path: seven findings (P1-P7, P8), every one a player's
  ordinary move (delete, rename by copy, a typo in a file, a full disk).
- The cascade fix of round 2 was a number (28 to 40 px) where the rule was wrong for tall windows (W3).
- Round 4: it photographed only the stock profile. Its evidence for a long profile was EditMode counts, and
  the first picture of a 63-rule profile (mine) shows the list through the rule's buttons. Its doc line, "the
  chart scrolls inside the window", was true only while a window's body was a plain box: it merged the lane
  that made bodies scroll and did not open its own editor afterwards. And it never tried the editor in the
  place the mod is used, battle, where the party panel hid three of its buttons.

The lane's tests pin behaviour well where it wrote them; the gap is that they stop at the happy path and
never look at the window.

## Follow-ups

1. Item 4 of the brief, the node-graph editor that builds profiles by wiring nodes: not started, as
   instructed.
2. No text entry in the window API, so names are made by the mod and a rename is copy and delete.
3. The chart holds 240 nodes and edges (119 rules) and says what it cuts; no paging. The editor's rule list
   shows 64 rows.
4. A long profile's turn takes a frame a slice: 11 resumes for 119 rules, one for the default profile.
   `Rules.decide` is still O(rules) a turn; an index by character would make most of a long profile one
   lookup.
5. A held turn's preview ("Paused: ...") is not worked out again when another profile is picked while
   paused. It was so before this lane.
6. The mod appends its JSONL log on the main thread, once a turn. Not measured here.
7. Keys. FFXU and the mods share one key space and FFXU's own keys win: the free camera took P (B497), so
   this mod's pause key is T, and its step key is L whenever the mix tracker runs (O is the mix tracker's).
   Settings › Controls › "Pause game (free camera)" gives P back. A mod's keys could be rows in Settings ›
   Mods.
8. The bundled profiles' hand spacing: the first save of a profile evens its columns out (the same rules).
9. When the host stops a mod for its budget, the player sees its windows go. The reason is in Mods › Logs
   only; a toast at the stop would have told the owner it was not a crash.
10. The owner's profile is not in the report, so its size is unknown. T1 holds for any number of rules.
11. The list's share (45% of a 720p window's first screen, the rest 55%) is a judgement made from the two
    windows that ship: this editor's and B400's checklist, which shows ten of its eleven groups with a long
    group open at 720p. A mod that wants another split has no way to say so (an item field for it, or the
    rest's own `max_height`).
12. The pad's stick picks the list or the body by which has more to show; it does not hand over at a list's
    end (B446's chained scrolling does, for a window's own parts).
13. The room rule reads the layout of the frame before: a window just shown or just given rows stands one
    frame unbounded. It fits lists and charts only; cards and tables without an item `max_height` in a
    scrolling body still stand at their full height.
14. A window without `max_height` is not capped by the layer (the editor's windows set one); the re-anchor
    fix keeps such a window centred but not on screen.
15. The battle HUD is drawn under a window the player works in now; the party panel could give way (hide or
    move) under a window that covers it, as the HUD pieces do among themselves (B349).
16. The autobattle panel asks `avoid_hud` and so stays under the battle HUD, as it was before this lane: with a
    long profile's quick rules open at 720p, the lower rows run under the party panel (the editor reaches them).
    The panel is too tall to keep out of the party panel's way there.
17. The editor opens over the left part of the mod's own panel at 720p (the lane's layout, unchanged): drag the
    editor, or fold the panel. A window's place among other windows on opening is the mod's to lay out; the host
    only keeps title bars on show.
18. The self-test's save. On devsave 110 it passes. On devsave 7 with the same `--battle=88,0,12` the party
    of that save (Tidus and Wakka) is wiped in the first minute: `still/probe7-at-100.png` and
    `still/probe7-at-340.png` show GAME OVER, and the self-test waits out its whole timeout "for battle settle"
    (stamp 20261218-100049-3533130: 400 s in the probe; 180 s at 06:45 and 06:48). That is the "devsave 7
    stall" of this morning, not a slow box. It could fail at once on a game over, and a run could name the battle
    that goes with the save.

## Owner check

1. The fight of your report (Macalania), F4 on. Pause with the button or **T**: the turn waits. Press
   **Resume**: the mod and its panel stay, and the turn goes a frame later. Press **Step 1 Turn** to let one
   turn through. Mods › Logs should have no "took too long" line.
2. **P** is the free camera's "Pause game" since build 235, which is why it did nothing: the mod's pause key
   is **T** now, and the buttons say so ("Resume [T]", "Step 1 Turn [O]", or [L] with the mix tracker on).
   For P: Settings › Controls › "Pause game (free camera)", give it another key, then reload the mod.
3. Esc › Mods › Profiles: the manager, the rule editor and the flow chart open over the Esc menu, each 40 px
   stepped from the last with its title bar on show, all inside a 1280x720 screen. The chart lights the rule
   that decided the last turn.
4. Profiles: create, copy, export, import (from the export folder), delete (a second press). Deleting the one
   in use names the one that took over. Put a bad line in a profile file by hand and pick it: a toast says
   so, and the editor will not edit it until the line is fixed.
5. A profile with many rules: pick it, pause, resume. It must not stop the mod (that was your report).
6. The same profile in the rule editor: the rule list is its own box (nine rules on show at 720p in battle, two
   lines each) and scrolls with the wheel, its scrollbar and the pad's right stick; the selected rule's section
   and its buttons, On/Off to Delete Rule, are below it and whole, without scrolling the window. Click a rule far
   down the list: it comes into view.
7. In battle, open the rule editor: it draws over the party panel (Yuna's and Auron's HP and MP are under it
   while it is open; Rikku's row shows below it), and Move Up, Move Down and Delete Rule are reachable. The
   mod's own panel stays under the party panel, as before: its buttons are above it, and the quick rules list
   runs under the party rows only while it is long. Close the editor and the panel is whole again. Out of
   battle nothing else changed, and a mod's counter or bar still sits under the HUD.
8. Another mod: the completionist's checklist with a long group open. Wheel and stick scroll the page; the
   wheel over the groups, or their scrollbar, reaches the eleventh group.
