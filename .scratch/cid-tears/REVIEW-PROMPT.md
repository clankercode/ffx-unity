You are the independent reviewer (and fixer) for lane B324 cid-tears in /data/projects/ffx-unity-wt/cid-tears
(branch lane/cid-tears, implementer head 3df5ee3f0, report b027e9be8). Work only in this worktree.

Read first: docs/lanes/RULES.md, /data/projects/ffx-unity/.scratch/crash-continue.md, the brief
docs/lanes/briefs/B324-cid-tears.md and .scratch/cid-tears/REPORT.md. Diff: `git diff ffxu-dev...HEAD`
(20 files, ~2,560 lines: importer texanim.rs, native char_texanim.rs + ABI + header, Unity
CharacterTextureAnimations.cs, ClassicMaterials.cs, ClassicCharacter/ClassicCloth shaders, ClassicSurface.hlsl,
StateView3D.cs).

What the lane claims: Cid's crying is the game's character texture animation (CHR_TEXTURE_ANIMATION, up to 6 layers,
plus the UV mode); FFXU never drew it; it now does for every character (407 of 427 models have it).

Review hard, then fix what you find (commit each fix):
1. Correctness against the game: the layer order, blend, the texture set and frame pick, the UV-mode rects, and the
   update the layers come from (the ring buffer keyed by drawn update). Check it with the game's own code paths in
   upstream/ffx-rust (read-only). Wrong frames at ×1-×4, layers left on after a scene, or the wrong character's set.
2. The class: every face/eye animation in both looks. HD faces (B158), hair (B302/B305), stone/petrify (B193),
   hidden parts, cloth, the party picker and portraits must not break; say what is skipped (HD swaps) and whether
   that leaves an HD character without its eye animation (if so, a follow-up, not a blocker, unless it regresses).
3. Native safety: read-only, bounds on every read, no panics across FFI, ABI size/version checks, clippy clean.
4. Cost: per-frame main-thread work and GPU at a crowded scene (hiku08, bsil00) with it on vs `--no-char-texanim`
   (mean + p95); no per-frame allocations (AllocCounter); shader variant count.
5. Tests: fail-before/pass-after where it matters; add any that are missing.
6. Live on x-left (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cid-tears-review): the owner's save 470 is allowed ONLY via
   a run-folder copy of /data/projects/ffx-unity/.scratch/owner-2026-12-14-c/save470-hiku08-cid-yuna.bin with
   --loadpack; delete every copy on both boxes when done; never commit it. Look at the before/after stills
   yourself, and one other character's eye animation (e.g. Rikku, Yuna) in both looks.
7. Checks: tools/native.sh clippy / test linux / build linux / install-unity; tools/unity.sh check;
   tools/unity.sh test EditMode "CharacterTextureAnimation|TextureAnimation|HdFace|ModelDetail|ClassicMaterial|
   CharacterPose|Petrify|PartyPicker|Portrait"; sweep 7 15 27 stays exact.

Rules: never push, never run tools/wt.sh land, never edit the main tree. Players only via tools/xleft.sh --host x-left
(windowed, --exclusive <= 300 s). Never pgrep -f/pkill -f/killall. Nothing game-derived in git. Before each commit
restore re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add, python3 -I tools/check-privacy.py,
commit, no attribution. Merge ffxu-dev if it moves. Clean both boxes at the end.

Finish with .scratch/cid-tears/REVIEW.md: line 1 `land`, `land with follow-ups` or `do not land`; line 2
`reviewed head <sha>`; findings, fixes (commits), cost numbers, pictures checked, follow-ups. Commit it with
`git add -f`, last, and stop.
