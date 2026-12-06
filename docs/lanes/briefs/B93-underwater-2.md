# Lane B93 `underwater-2`: a clear, modern underwater look in every underwater scene (the game's overlay gone)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- lane R8's work: `Runtime/Look/Underwater/` (`README.md` first: what the game's overlay is, how it is found and
  hidden, `UnderwaterSense.Overlays`, `UnderwaterProbe`, `UnderwaterLook.shader`, `UnderwaterParams`), its brief
  `docs/lanes/briefs/R8-underwater.md`, its review `.scratch/landed/underwater/REVIEW.md`, and BACKLOG's follow-ups
  ("Strip the underwater screen texture": other scenes' overlay ids, a lighter Besaid fight, the cost metric);
- the look's other parts that a new underwater look should tie into: `Runtime/Look/Caustics/`, `CausticGlass/`,
  `MaskedBlur/`, `Flora/Resources/FloraUnderwater.shader`, foliage's under-water sway (R6), the falling water (R10),
  shadows (R7), the anti-aliasing (B63).

Write in English. One commit per step (or more).

## Why (owner, 2026-12-06)

> "on the note of being underwater, the 'remastered' underwater look is quite bad. There is like an underwater
> caustics type effect that plays over the screen which looks to be in both gfx versions -- we should remove that
> overlay (presumably texture based) and replace it with something more modern that ties into our other fixes for an
> underwater look. The underwater look should stay fairly clear btw and easy to see for battle screens like this."

The owner saw it in the Sinspawn Echuilles fight (map 282, after Sin's fin). R8 hides the game's overlay only where
its id is listed (`cdsp00_a-fp0/fp1`, the Besaid fight; `bjyt02-fp22`, Baaj), so this fight still draws the game's
screen-wide caustics texture in Remastered, under or over R8's look. "In both gfx versions": in Classic it is the
game's own (Classic stays exactly the game's: confirm, and say if the owner may have seen something else).

## What to do

1. **Find every underwater overlay, not a list of two.** Find the game's underwater overlays by what they are (the
   effect's kind, its texture, a screen-covering sheet drawn in an underwater battle or room), not only by id, so
   new scenes are covered: the Echuilles fight (map 282), the Besaid fight, Baaj, the S.S. Liki/Sin scenes, the
   Moonflow, Via Purifico, Gagazet's underwater passage, the Macalania lake bottom if any. Use `--underwater-probe`
   and the battle's own water flag. Keep the id list only as a fallback; log any overlay found by kind but not
   listed. Report a table: scene, how found, hidden in Remastered (yes/no).
2. **A clear underwater look.** Rework R8's look so it reads as modern and clean, and **clear**: in battle the
   fighters, their outlines, the damage numbers and the UI must read as easily as on land. That means: little or no
   fog within the battle's distance (the battlers stay at full contrast), gentle colour (a light blue-green tint,
   not a dark wash), soft caustics on the world (the existing projected caustics, on surfaces, never a screen-space
   texture over everything), light shafts kept subtle, a few drifting motes, and a refraction wobble only far away
   or none (B85 is fixing outlines that don't match bodies under water; a full-screen wobble that bends the picture
   but not the UI or outlines is a likely cause: talk to the B85 note in `.scratch/battle-menu-ux/OWNER-NOTE-1445.md`
   via the lead, and prefer a look that needs no screen bend). Field and cutscenes may be a bit moodier than battle;
   a per-scene strength is fine.
3. **Settings:** keep Settings › Graphics › Underwater (Remastered, and the game's), with a strength or "Clear" vs
   "Atmospheric" option if it helps; Classic keeps the game's overlay exactly.

## Evidence (choice-gallery)

Before and after pictures and short 60 fps clips, both looks, of: the Echuilles fight, the Besaid underwater fight,
Baaj with the Sahagin (owner save 30, read-only at `.scratch/owner-2026-12-05/baaj-underwater/`), and one more
underwater field scene. Put them in a choice-gallery at `~/served-html/ffxu/underwater-2/` (the `choice-gallery`
skill) with one question: which look to keep (the new one at one or two strengths, R8's, the game's); the lead shows
it to the owner. No media committed.

Saves: the owner's save 69 (`.scratch/owner-2026-12-06/sin-fin-69/ffx_069-sin-fin`, read-only; copy it into your run
folder, delete copies when done) reaches the Echuilles fight after Sin's fin. Lane B92 `multipart-battle` is adding
a developer way to win Sin's fin quickly; until it lands, find the Echuilles formation's `--battle=F,G,N`, or play
the fin out with `--speed=4` and auto-battle (say which).

## Checks

- Cost before and after (RULES: work, not the gap; GPU mean and p95/p99) in the Besaid fight and the Echuilles
  fight on x-left `--exclusive`. R8's guide was under 0.6 ms GPU at 1080p; a clearer look should cost no more.
- Smooth at every frame rate and game speed (every moving term a function of real time).
- `tools/unity.sh check`, `tools/unity.sh test` (tests for the overlay rule: listed ids, found by kind, never in
  Classic). The 3-save sweep (`tools/xleft.sh sweep 7 15 27`) since the look is shared.

## When done

Write `.scratch/underwater-2/REPORT.md` in the worktree, first line `ready <sha>`: the overlay table, the new look
and why it is clear, the gallery URL, the cost, the EditMode totals. Commit it with `git add -f` as the last commit,
and stop. A review follows (RULES).
