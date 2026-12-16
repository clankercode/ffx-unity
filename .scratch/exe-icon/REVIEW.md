land with follow-ups, head 510922cd2

Findings
- Public-repo safety OK: Branding/ inputs are scripts only (no fonts, images or game art opened; compose9 asserts no
  <text/<image/font-family/href in the SVG); glyphs.py letters are hand-built paths; no /home, /data or host names;
  .gitignore keeps out/ (sky.npz 29 MB) out. render.sh into a temp dir (28 s, nice 15) reproduced both committed
  PNGs byte-for-byte (cmp). check-privacy clean.
- ProjectSettings.asset: only m_BuildTargetIcons changed.
- ConfigureSplash: idempotent (sets same textures); slots <=48 px get the small master, larger the main icon. It only
  runs via tools/unity.sh configure-splash; builds (GUI, unity.sh build, release.sh) read the committed asset, which
  is what carries the icon. Other platform settings untouched.
- AppIconTests would fail if wiring broke (default icon, >=256 px, importer, small slots).
- .desktop: paths use an INSTALLDIR placeholder with a documented sed install step; no user path. ffx.sh untouched.
- Size: two ~1 MB PNGs; 1024 px is needed for the macOS icns slot, so fine.
- Docs match what shipped.

Fixes
- 510922cd2: OWNER-CHECKS 395 had been inserted between 394's text and its Result: line (394 lost its Result:); restored,
  and 395's over-long line rewrapped.

Tests
- tools/unity.sh check: compile ok. EditMode AppIcon|BuildChecks|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
  AllocationWindowsRuleTests|UiOrderTests: 33 run, 33 passed, 0 failed. No player rebuilt (BuildChecks untouched).

Follow-ups
- Windows/Linux icon in a real build is still the owner's check 395.
