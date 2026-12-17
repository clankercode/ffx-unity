# B519 ko-body-stays: KO'd bodies stay on the field through summons and react to aeons

Owner request, 2026-12-17 (after reading build 232's notes on B502): "I want the KO ragdolls to stay there so they
interact with the aeons. Like when Yuna runs to summon, she can interact with / kick the ragdoll as she runs over it.
And when Valefor lands, or there's a big attack on the aeon (or party), the KO'd body/ragdoll reacts."

This reverses B502's call. B502 (0498037d3) found the game itself hides the whole party at a summon (hidden flag 0x12,
alpha 0) and kept FFXU's body fading out with it "as the game does". The owner wants the opposite in Remastered: the
lying body is a physical object on the field, not a party member being sent off.

## What is known

- Ragdolls: `Runtime/Battle/Ragdolls/` (RagdollDirector, RagdollRig, RagdollFloor, RagdollGuard, RagdollMedium) and
  its README ("Staying down", "Pushed", "Back"). Ragdolls are Remastered only (`RagdollDirector.On`, never Classic).
- Why the body fades: `StateView3D.cs` around 2150 keeps a `KeepShown` override drawn even while the game hides the
  actor, but 2251 still applies the game's actor alpha (`ActorFader.Opacity(a, previous, f.Alpha, ...)`), so the
  lying body fades with the party (alpha 0 at the summon). `RagdollDirector` sets `body.Over.KeepShown`.
- Pushers already exist: kinematic capsules on posed bones of fiends, aeons and standing fighters shove bodies
  (README "Pushed"). An aeon's landing (`Blast`, "an aeon's landing") and big hits (damage ≥ 1000, or any of an
  aeon's) already push bodies. So the reactions the owner wants mostly exist; the body just isn't there to receive
  them during the aeon phase.
- Pusher rule to check: a fighter the game hides (the party at a summon) likely loses or parks its pusher (around
  RagdollDirector 1197, "a slot that holds another actor now"). Yuna's run to summon happens BEFORE the party is
  hidden (she runs out, then the party leaves): check her pusher is live and her run path crosses the body, and that
  the kick is felt (not just a capsule passing through a sleeping rig: wake on contact).
- B502 REVIEW (`.scratch/landed/aeon-ko-body/REVIEW.md`) explains why the lane's earlier Retain/Rebind attempt was
  wrong (rebind ping-pong, pooled bones reused, Reach(false) is not a pause). Don't repeat it: the actor row stays in
  the snapshot through the summon (owner's snapshot: slot present, Hidden 0x12, Alpha 0), so the body keeps its
  node; only the drawing/alpha rule changes.

## Do

1. **Keep the lying body drawn at full opacity while the game hides the party for an aeon** (Remastered with ragdolls
   on). Rule, not a room list: a body the director owns (lying, `KeepShown`) ignores the game's party hide/alpha for
   a summon. Keep the game's alpha where it means something else: a death dissolve, a fighter swapped out by Change
   or Escape that the game removes, battle end. Write the rule as a pure function with tests that fail first.
2. **Reactions while the aeon is out:** the aeon's landing pushes the body (it lands near the party area: show it);
   the aeon's attacks and big hits on the aeon or on enemies near the body push it; the aeon walking or stepping
   onto it shoves it via its pusher. Enemies' attacks on the aeon with splash push it too.
3. **Yuna's summon run:** while she runs out to summon, her pusher kicks a body in her path (wake it on contact,
   a little lift, not a launch). If her path never crosses a body in the test battle, place the KO near her path
   (choose the KO'd member or the formation) and say how.
4. **Aeon leaves, party returns:** the body is still lying where the aeon fight left it (not snapped back to where
   it fell). The party's return and the KO'd member's revive (Phoenix Down, Life) get up from that spot as today.
5. **Edge cases:** aeon KO'd while a body lies; two KO'd members; a KO'd member swapped out with Change during the
   aeon fight is impossible (party is off) but check Escape/Change before and after; under-water battles (bodies
   float; landing waves still travel); F7 to Classic mid-aeon (bodies go, Classic draws the game's own).
6. **A setting?** Not unless it costs something; it is the new default in Remastered. Classic is unchanged.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|KoBody|KoFraming|AeonKo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names) and `python3 -I tools/check-test-filter.py` on it.
- Extend `AeonKoSelfTest` body mode: KO, summon (body drawn at alpha 1 throughout, PASS counts the frames), Yuna's
  run kick (push logged), aeon landing push, an aeon attack push, dismiss, body still lying, revive from the new spot.
- Live on x-boss hidden (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-body-stays`), developer saves only. The owner's
  stage is Omega Ruins (omeg00_a, Anima); any aeon battle works for the self-test (Valefor is the owner's example).
- **A 60 fps clip** on x-left of the whole sequence (Yuna runs over the body, aeon lands, a big attack, aeon leaves)
  plus stills at each step, for the lead to look at. Ragdoll cost while the aeon is out: main-thread mean/p95 and
  physics steps, before vs after.

## Not this lane

- Classic look (no ragdolls there).
- The owner's other ragdoll ideas not named above.

Runner: Opus high (physics + live clips). Review: Opus high or lead review with the clip.
