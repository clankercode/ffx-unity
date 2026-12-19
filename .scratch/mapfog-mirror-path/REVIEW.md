land
reviewed head 00d5af49eba0a420514541342cb35b7e2562241d

Findings
- The diff is one commit (00d5af49e) touching only Tests/EditMode/MapFogTests.cs: a new RepoFile helper that walks up
  from Application.dataPath (Assets/) through each parent testing Path.Combine(dir, relative), replacing the two fixed
  "../../../native/ffx-unity-core/src/{game,map_jump}.rs" reads.
- The helper is byte-identical in logic to the proven copies in UiHitchesTests and ModdingCheatToastTests (same loop,
  same FileNotFoundException message naming the relative path and the search root). It fails clearly when missing:
  `FileNotFoundException: <relative> not found above <dataPath>`, rather than the old DirectoryNotFoundException from a
  wrong fixed path.
- Wrong-file risk: it returns the first (nearest) ancestor holding native/ffx-unity-core/src/game.rs (resp. map_jump.rs).
  Verified no such file exists under any nearer folder in either layout: none at Assets/, unity/FFXUnity/, unity/,
  .scratch/ or .scratch/unity-mirror/ — only at the checkout root. From the mirror (.scratch/unity-mirror/FFXUnity/
  Assets) the walk continues past the mirror to the worktree root, where native/ lives. A stray copied native/ inside
  the project would shadow it, but that is the same accepted trade-off as the two existing RepoFile helpers, and no
  such copy exists in tree or mirror.

Audit for other fixed-step repo paths (check 2)
- grep for "../../../" and Path.Combine(dataPath, "..") across Assets/FFXU/Tests:
  - FieldPyrefliesTests.cs (Genk01*/Shared*/Lmyt01Core and three inline consts) and TextureVideoTests.cs (two
    TestCases): these strings are synthetic texture-path fixtures compared by string classification (FieldPyreflyArt /
    TextureVideo.IsTextureVideo). No File/Directory IO uses them (verified: no File./Directory. reads in
    FieldPyrefliesTests). Not broken by the mirror; no change needed.
  - UiFilterShadersTests.cs: Path.Combine(dataPath, "..", "ProjectSettings", "GraphicsSettings.asset") — one step to
    the project root, correct in both layouts (the mirror copies the whole project). Not a repo-root path.
  - PauseInfoTests, LevelImportGuardTests, ModdingTests, UnderwaterTests, FrameTelemetryTests, MediaRegistrationTests,
    GameSettingsIniTests: ".." occurrences are path-traversal fixtures/assertions on synthetic roots, not dataPath IO.
  - Runtime BuildInfo.cs uses dataPath/../ffxu-build.txt (project root, one step) — not a test, both layouts fine.
- No other test builds a repo path from a fixed number of ".." steps from dataPath. No fixes made.

Checks
- tools/unity.sh check: PASS ("FFXU compile ok").
- tools/unity.sh test EditMode "MapFogTests": exit 0; result XML (.scratch/unity-EditMode.cbeO3TIe.xml):
  total 49, passed 48, failed 0, skipped 1, inconclusive 0.

Follow-ups: none.
Owner check: none: test only
