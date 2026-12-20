ready cd5155a94

# B576 battle-leftovers (devsave 109)

## What was built
- **mtgz08:** aeon i stands at kind-4 place i-8. Keeper (stage 68) has 7 places, so the Sisters (7-9) stood at the origin, 1636 away, and Yuna's exit walk never arrived. `native/.../aeon_place.rs` wraps the index for every stage; `--no-aeon-place` turns it off.
- **Self-test (like B434):** `--pose-summon [--pose-summon-aeon=N] [--pose-summon-exit=dismiss|fight|win]` checks:
  - it fails at once if an aeon body (0x3001-0x3012) stands >400 away;
  - battler 8+N came out;
  - once no aeon is drawn for 60 updates, Yuna is home.
  - `SummonPlacesTests` (6).
- **Review (Opus high):** do not land. Its 3 findings are fixed in 102ba3630. Re-review: lead, glm54 medium (the Opus one was stopped for the cap, no verdict).
- **lmyt01_a Shiva: not reproduced; nothing drawn changed.**

## Commands and results
- Native 1160/0/4. On x-left (cd5155a94): Unity check compiles; EditMode filter 162/162.
- Live on x-left, `--battle=68,0,0`, round 10:

| aeon | exit | fix | result |
|---|---|---|---|
| Sisters | dismiss | on | PASS, battlers 15-17, Yuna back 0 |
| Sisters | dismiss | off | FAIL as wanted: s010 at (0,0), 1636 away |
| Sisters | fight / win | on | PASS, ≤65 away |
| Ifrit | fight / dismiss | on | PASS, battler 9, Yuna back 0 |

Round 9's Ifrit FAIL was the old check calling a one-update hide the exit.

## Shiva (Remiem battle 84)
400 matched summon frames per build, HUD greyed:

| clip | A-B-A ≥1% (cuts/in shot) | A-B-A-B | A-B-A-B-A |
|---|---|---|---|
| 176 Rem | 17 (8/9) | 0 | 0 |
| HEAD Rem | 28 (12/16) | 2 | 1 |
| 176 Cla | 34 (11/23) | 0 | 0 |
| HEAD Cla | 32 (8/24) | 2 | 0 |

Hits are camera cuts and the sash; 5-frame hits are chain and shard edges, never ice or a face. The old 108 came from B383's long entrance; `clip-shiva-176f-classic` is really Ixion. Strip: `strip-heads-rem.jpg`; detail: `shiva-classification.md`.
**Owner check:** "Shiva at Remiem, both looks: say if the ice or face still flickers, and note when".

## What doesn't work
- The Anima census loops on aeon row 5.
- x-left build waits: ~40 min (round 9), 49 min (round 10); see `.scratch/build-waits/`.

## Next-lane notes
Also wrap at read time in `MsBtlGetPos`, so a group change can't read past the table.

## Choices and why
- Wrap, not clamp: the Sisters keep separate places.
- Fight/win only check "≤400 away": the battle ends before the party's window returns.

## Left in .scratch
`clips/` (7.4 GB), strips, `flicker*.py`, `align.py`, REVIEW.md, run logs.

## Lua
None.
