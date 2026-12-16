# B488 underwater-ragdoll-cost: cut the cost of ragdolls under water

Owner, 2026-12-17: "0.7ms is fine at the moment (so we can merge it), but you should also then start a glm-5.4 agent
to optimize." The self-test limit under water is now 0.7 ms (air stays 0.4 ms), `RagdollSelfTest.cs` near
`accepted`. This lane brings the water cost back down toward the air limit.

## What is known (B462 follow-up 1, BACKLOG "B462 underwater-fixes")

- Release 224: 0.636 ms falling / 0.506 ms lying, three bodies at 60 fps; lane head 0.645 / 0.640.
- Lying costs +0.134 ms of `Physics.Simulate` because the bodies are kept awake so the current can drift them. The
  drift code itself is 0.019 ms and allocates 0 B.
- Files: `Runtime/Battle/Ragdolls/RagdollDirector.cs`, `RagdollCurrent.cs` (the drift), `RagdollMedium.cs`
  (`Under`: solver/settle values), `RagdollRig.cs`.

## Do

1. Measure first with the self-test's cost phase on an underwater battle (the B462 census used `--ragdoll-afloat`;
   find the devsave/battle it used in `.scratch/landed/underwater-fixes/` or B462's REVIEW.md). Record falling and
   lying ms before.
2. Try, in this order, keeping what helps:
   - let a body sleep once it has settled and is out of view or far from the camera, and wake it on a drift
     impulse (a slow wave), so most frames simulate nothing;
   - fewer solver iterations while afloat (the motion is slow and soft);
   - drive the drift kinematically when settled (move the root, no simulation) if it looks the same.
3. The look must not change: bodies still sway in the current. Compare the census stills' body positions over
   time (numbers, not eyes): mean sway amplitude before/after within 20%.
4. Tests that fail first on the rule you add (e.g. a settled out-of-view body is asleep; a wave wakes it).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll|QuitCodes|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live cost with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/underwater-ragdoll-cost`, developer saves only, on x-left
  (`--exclusive`, ≤300 s): water falling/lying ms before and after, and one air battle to show air is unchanged.
- If the water cost ends under 0.4 ms, set the water limit back to 0.4 in the self-test (one constant).
