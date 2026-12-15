# Review and fix B383 summon-fx (agy Gemini 4 Neon, high)

You own the independent review of lane B383 in `/data/projects/ffx-unity-wt/summon-fx` (branch `lane/summon-fx`).
The implementer reported `ready 824bf9e11`; its report is `.scratch/summon-fx/REPORT.md`; the brief is
`docs/lanes/briefs/B383-summon-fx.md` (the owner's reports from mcyt06: Shiva's face upside down in the ice shards,
shards glitching, Anima floor/emergence glitching, cold-air flicker). The diff is `git diff ffxu-dev...HEAD`
(`EffectRenderPasses.cs`, `ClassicEffect.shader`, `EffectBlend.cs`, `EffectDrawView.AtOne.cs`, a native
`--bench-full-summons` flag in `battle.rs`/`game.rs`/`abi/core.rs` + header, tests).

The lane's changes: (1) FrameBuffer sampling reads the copy's live UV origin (`GetTextureUVOrigin`) instead of
`UNITY_UV_STARTS_AT_TOP`, and branches by `_Form` (11 KeDtt anchored delta, 9 noise blur, 10 screen filter, 0 model
reflections in y-down 16:9); (2) `_Form == 11` alpha `saturate(a*2)` instead of a discard above 1; (3) EffectBlend
groups by 4 only for real quad batches and withholds blending when a culled/compacted triangle stream is scrambled;
(4) a dev-only full-summon bench flag that sets a save-menu bit on the self-check overlay.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Shader correctness, every form and API.** Check the `_Form` dispatch against ffx-rust (`kedtt.rs`, `h4_m8.rs`,
   VSP_NOISE_BLUR, VSP_SCREEN_FILTER): is every FrameBuffer draw kind covered, and is the V convention right on
   Vulkan (intermediate texture on and off), OpenGLCore, and Classic vs Remastered? Check B186 fx-reflections'
   heat shimmer, B354 ground effects, B331 light flicker, B23 screen passes still match (their tests and self-tests).
3. **The alpha clamp.** Is `saturate` the game's own behaviour for `_Form == 11` (D3D11 pass 0 vs the single-pass
   port)? Any draw that relied on the discard?
4. **EffectBlend guard.** `TrianglesScrambled` thresholds: does it stop blending coherent moving meshes (false
   positives that would bring back 30 Hz steps, owner rule "all 3D animation smooth")? Count how often it withholds
   on a normal battle and on a summon. Zero allocation; cost on the B36/B27 paths.
5. **Native flag.** `--bench-full-summons` must never touch a player save or run outside self-check runs; review the
   ABI change (header, exports count).
6. **Pictures.** Look at the lane's shots and take your own of Shiva and Anima (both looks, Vulkan and OpenGL if the
   box allows) plus one non-summon effect-heavy battle; say what each shows.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy && tools/native.sh test`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Fx|Reflection|Mirror|Battle|Summon|Effect|GameFrames|GroundEffects|ScreenPass"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-fx-review`, developer saves only.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-fx-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/summon-fx/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
60:- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
61-  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
