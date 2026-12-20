land with follow-ups

Reviewer: Opus, read-only review of bec77db26 (B571 hd-menu-figure-poses).

1. The conclusion holds. Only `ResolveModel(inBattle:false)` with HD on and Remastered maps c003 to c103 (ModelDetailSettings.cs:536-538). `BattleHighDetail` holds only c002/c007 (:439-443). `ResolveMenuModel` passes inBattle:true and battleHd:false (:551). Every menu-figure caller avoids the field path:
   - picker and formation use ResolveMenuModel (PartyPickerStage.cs:505, :700);
   - reserve portraits use the node's `VisualModelOf(..., IsBattleSnapshot)` (StateView3D.cs:809, :2201), and `_walkVisual` is cleared in battle (StateView3D.Walk.cs:28);
   - the loading showcase stages a raw c001..c007 (PartyModelCache.cs:27, LoadingView.cs:390), as does EnemyModelPreview (it uses AeonModelCache only);
   - ReserveGearStage and SpoilsModelStage load gear and spoils models, not party bodies.
   The CLI X2 proto map only accepts x2 ids. I found no other `StageParts`/`PartsMask` caller.
2. The test is correct, and it does not leak state. TearDown (ModelDetailTests.cs:21-27) calls `ModelDetailSettings.ResetForTest`, `LiveLook.ForgetForTest` and `UserSettings.ResetForTest`, which cover every override the test uses. It is C# 9 and IL2CPP safe: no new APIs, and it uses only internal hooks the suite already uses.
3. Follow-up (the guard is narrow): the test hardcodes c003 and checks only two resolvers. Two kinds of future change would get past it:
   - a showcase or status-page path that starts resolving through `ResolveModel(inBattle:false)`;
   - another pair that becomes fixed-Field.

   A stronger tripwire would loop over every `HighPolyMap` low model and assert that `ResolveMenuModel` never returns an id whose census `FixedPoseSet` is Field. Alternatively, `MenuFigure.StageParts` could assert this in debug builds. HdPoseSetCensusTests.cs:85-95 already pins c003 as the only fixed pair, which limits the risk today.
4. Minor: the test varies only Yuna's outfit; Rikku's swap never touches c003, so this is fine. The comment at ModelDetailTests.cs:1739-1745 names `WalkModel.WalkerPoseSet` as the fix to use should a rule change. That is good guidance.
5. There is no runtime change, so nothing else to flag.
