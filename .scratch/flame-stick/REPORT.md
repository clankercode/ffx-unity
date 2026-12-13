ready c11e5d989

# B276 flame-stick

**Cause.** B253 re-measured the weapon flame's anchor every capture from the game's fire sprites, which are posed at that capture's update and not at the drawn frame. It then settled the anchor at 1/8 a capture, and ClipRun recentred it every frame, so the sheet's root sat about 1 unit off the blade, hanging below it. The lean was a finite difference over the frame clock, so it grew with game speed and also took in the re-measure noise. That is why it overreacted.

**Change.** `StateView3D.WeaponLine` gives the weapon mesh's own drawn line: the largest part's long axis, grip to tip. The tracker keeps only how far along that line the sprites run (from/to), and every sheet, plume and compact flame is placed on the line each frame. The trail steps on blended game time (`GameMoment`; still when paused or held), so it is bounded and does not depend on frame rate. `--weapon-flame-legacy` keeps the old path.

**Measured** (Auron, Thunder Plains, devsave 32, attacks; root off the blade, units, mean/p95):
- before: ×1 0.98/1.62, ×1.5 0.99/2.23 (65 px), ×2 0.84/1.34, ×4 0.68/1.15
- after: 0.000/0.000 at every speed (max 0.018)
- lean ÷ blade speed went from about 0.03 at every speed (frame clock) to 0.027/0.018/0.013/0.008 (game time).
- Party: Lulu 0.98→0.002, Tidus 0.44→0.

**Live** (B253 follow-ups 1 and 4):
- F7: Classic draws 0 Remastered flames; back on the blade 1 frame after switching back (worst 0.011).
- Battle won and re-entered: first lean 0.000.
- Enemy burning weapon: not reached.

**Tests.** `unity.sh check` ok; EditMode `Fire|WeaponFlame|TorchBob` 97/97. 5 new B276 tests, each failing on the legacy path.

**Clips and plots** (looked at): `.scratch/flame-stick/clips/{before,after}-x{1,1.5,2,4}.mp4` and `classic-x{1,2}.mp4` (60 fps); `pics/plot-before-after.png`, `pics/sheet-*.png`.

**Cost** (x-left exclusive, 3 flames, ms mean/p95, before→after): main work 3.280/4.827→3.255/4.821; render 1.447/2.018→1.444/1.896; GPU 3.113/4.213→3.119/4.223. Flat.

**Sweep** 7 15 27: 3/3 PASS, 3 exact map/update matches.

**Follow-up.** Lulu's doll (w052, compact) is up to 0.29 units off on 4 frames at ×1.5, all frames with no new update. Something re-poses it after order 150.

**Owner check.** In Thunder Plains at ×1, ×1.5 and ×2, watch Auron at rest and through attacks: the fire should start on the sword and trail it a little, by the same amount at every speed, with no jumping on small movements. Press F7 twice in battle: the fire comes back on the sword at once. Lulu's doll fire may twitch slightly at ×1.5.
