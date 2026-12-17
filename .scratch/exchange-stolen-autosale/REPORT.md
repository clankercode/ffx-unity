ready a5642fabe

B536 exchange-stolen-autosale (build 236, two owner reports). Code commit a5642fabe.

Do 1 — Stolen card in the exchange. Root cause: _stolenBox is a child of _spoils, outside _normalCols, so it never faded with gil/items. One rule (ExchangeCards.cs): Equipment held + Equipment won carry br-in-exchange; RenderStolen gates display on ExchangeCards.Shows(_exchange, card), ApplyAnimatedStyles fades/slides Stolen with _normalCols (no USS snap; ResultsSmoothTests respected), ComputeSpoilsTargetHeight asks nothing for it in exchange. B526 layout untouched otherwise.

Do 2 — auto-skip past the exchange. AutoBattleResultsSkip marks overload + AllWonForSale (exactly BattleEndView.WonGearMark: own mark, or auto-mark+remembered for 0x7000 ids). Gear full + every won piece for sale: 0x18/0x1a tapped, then one paced Select (0x31) at 0x1c only, !picked, via EmptyResultsSkip; close logs "auto battle left the gear exchange (every won piece for sale); left behind: …". Any piece not for sale / no store / auto-mark off / no records / picked: stop at exchange as before. Gated by autoSkip entirely; view refreshes records ahead of Render only when autoSkip && GearFull.

Tests (red first): red.log exit=8 (Armor bool CS0029, WonGearName). Then green=323/317/5/1, green2=323/320/2/1 (two stale stolen-in-exchange tests updated to B536 rule + one alloc fix: cached delegate + int fade key), green3=323/322/0/1 exit=0 (unity-EditMode.SlayOTrI.xml). check exit=0. Filter in filter.txt; check-test-filter ok, selects both changed classes.
New/updated: AutoBattleResultsSkipTests (Taps all-sale/one-not/none/autoMark-off/picked/late-state; seam sends Select once, names piece, unmarked sends nothing), BattleEndGearExchangeTests (ExchangeHidesEveryCard… at 1600x900 + 2738x1338; two stale tests re-ruled).

Live (xleft, devsave 79, battle 17,0,1): gear-exchange selftest new stage 08 (battle exchange with steals, numeric log line). 2738x1338 Remastered PASS (stage-08 Stolen display=None, held/won rects, fit=True; panel whole from 68, held whole 309). 16:9 both looks: stage 08 passed, exit=1 only on pre-existing openWhole panel-frame rule (flaky; PASS at 2738; no anim code touched by this lane). Stills in shots/: 01-hover, 06-three-thieves, 08-exchange-with-steals (rem/cls 16:9 + rem 2738x1338).

Not verified: Do-2 live auto-skip run — no self-test combines gear-fill + auto-battle + remembered marks (gear-exchange fills gear, no marks; results-load-flash auto mode doesn't fill gear; won 0x7000 fingerprint known only at runtime). EditMode rule+seam tests cover it; lead/owner live check recommended. Images not read by this agent (numeric checks cited). Lua: none needed.
