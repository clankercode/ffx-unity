land with follow-ups
Reviewed: lane/mp-native-routes 542195eb1 (base f52189c21). One review round by opus-5-6 at high effort, run as the stepped
review workflow █▆▄▂ mp-native-routes-review (review-1.txt). Verdict pass: 0 blockers, 0 majors, 4 minors.
The reviewer re-ran the gates at 542195eb1: native.sh build linux, install-unity linux and clippy exit 0 (352 ffxu_ exports);
native.sh test exit 0, 1185 passed / 0 failed / 4 ignored (lane baseline 1178/0/4), battle_routes 7/7; fast_paths_battle_ab
exit 0, 38 event lines, sha256 f955ee35 equal to the unpatched baseline. All 8 carried patches apply in list order to a clean
export of the pinned revision and match the built copy. No C# changed, so no EditMode run (land-batch adds the guards).

Follow-ups (minor, from review 1; not blocking):
1. A native replaced by Table::register or Table::wrap is still skipped by scripts, and --hook-census then chains a counter
   that turns the route on, so the census reports a dead hook as firing. Latent: no current hook does this. Mark replaced
   entries as hooked (or flag them in the census) with a test; until then say it in the patch .md and the bypass doc.
2. ffx-rust-hook-table-bypass.md is missing known direct calls: brnd 0x007988f0 (36 call lines), MsSetBtlCommand 0x00792d60,
   MsSetRamChr 0x0079b4f0. Add the rows and say the list is what was found, not a full audit. Matters to battle-tap and
   battle-drive.
3. The bypass doc says every other native is routed, but 14 of 1514 have no table entry (Table::chain returns false):
   76eb30 76ec10 76ec20 7a74e0 859d70 85c420 85ee00 85eef0 878e50 a77c60 a77c70 a77d20 a77ee0 a79370.
4. The extra lookup costs about 0.5-5 ns per native call on ~111 ns (measured by the reviewer on a busy box); put the number
   in the patch .md.
