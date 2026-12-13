land with follow-ups
reviewed head b6f01b480

# B274 speaker-names: review (Opus, medium)

The implementer's head was d06e749cb (REPORT 1072b3b69). I reviewed `git diff ffxu-dev...HEAD`, fixed four things
and re-checked. b6f01b480 only merges ffxu-dev (three landed lanes, none touching our files) onto the
checked 6ed525c43. The native and Unity checks were rerun on it; see Checks.

## Findings

1. **Bug (fixed): plain-text speakers never matched live.** `plain_name` read `macrodic.dcp` "sections 6/7" from
   the section table as if the index were the code. The game finds code n's section at `table - 0x4c + n*4`, so code
   0x19 is section 6 and 0x1a is section 7 *relative to that base*. The lane read two other sections. The synthetic
   tests built their fixture with the same wrong offset, so they passed. The macro path (`19 xx`, `1a xx`, `13 3x`)
   was right. Only the plain-text path (a first line that is just the name, as in the owner's reports) was broken.
2. **Cost (fixed):** the dictionary reads went through the tracked TextCache read. That made about 400 dictionary
   bytes dependencies of every cached line, re-compared every frame. They are now untracked. The table pointer
   stays tracked, so a language switch still invalidates the cache.
3. **Bug (fixed): shadow checkpoint false mismatch.** MessageCheckpoint compared the C0 decode with
   `ffxu_message_text`, which now ends speaker lines with the mark. Every marked line was reported as a mismatch.
4. **Test (fixed):** `MessageViewHasNoLinesOver120Characters` failed on a 127-character doc line the lane added.
5. **Privacy (fixed):** one test comment named a game character. Grepping the diff for names now finds 0.
6. **The mark `{08:53}`:** no shipped table uses code 08, and it draws nothing. Layout strips it in Tinted,
   Legacy, Classic and the battle paths. Readers I checked:
   - only MessageView, the Ui battle help/status and MessageCheckpoint read native message text;
   - bug reports carry no message text;
   - the Lua `ffxu` text API reads the raw table;
   - B138's kernel editor reads files, not the native text;
   - the census tools use their own decode.
   Slots 16/17 are the battle help/status bars, which are never speaker lines. Leaving them out keeps those bars
   unmarked. Battle dialogue uses window slots <16, so it is marked. Movie subtitles come with an empty first line
   and never split.
7. **False splits:** I spot-checked DE, KR and SP (plus the lane's EN/JP). Each new-name list holds only names.
   - Choices start with `{10:..}` and never split.
   - Location titles, tutorial headings and one-word lines end up in the census "misses" and are not split.
8. **Language switch:** the dictionary pointer is read on every expansion, and the pointer read is tracked. A live
   switch therefore re-expands lines with the new language's dictionary. In live DE, DE names split.

## Fixes

- 7f33ac39a: plain names read the code-19/1a dictionaries (`NAME_CODES`, base −0x4c), and the reads are untracked.
  - The test fixture now uses the game's layout.
  - New test: an expansion of the same section matches.
  - New test: dictionary reads are not cache dependencies.
- 0546ae46c: the shadow checkpoint drops `MessageView.SpeakerMark` before comparing. Test:
  `MessagesIgnoreTheCoresSpeakerMark`.
- e13ec7265: wrapped the 127-character MessageView doc line.
- 6ed525c43: removed the game name from a test comment.

## Checks

- **Native clippy:** clean (on 6ed525c43, and again on b6f01b480).
- **Native test:** 655/0 on 6ed525c43; 661/0 on b6f01b480 (the merge added 6 tests).
- **`tools/unity.sh check`:** ok on both heads (native rebuilt and installed on b6f01b480).
- **EditMode `GameUi|MessageView|MessagePages|Shadow`:** 133/133 on both heads.
- **Sweep `7 15 27`:** 3/3 exact on x-left. The player was synced from 5ff9c9b90, the same code as 6ed525c43.
- **Mutation:** with offsets 6/7 restored, `plain_name` tests fail (EXIT 101,
  `review/mut-sections.log`). The shadow test fails without 0546ae46c, and the 120-character test fails without
  e13ec7265.
- **`AMarkedNameWithNothingSaidIsNotSplit`:** keep it. It passes under both lane mutations, so it does not prove
  B274. It guards the earlier rule that a name with nothing said stays whole, which the mark must not break.
- **Live (x-boss hidden, devsave 28, locker room, `--blitz-talk`):**
  - EN Tinted: the non-party `{19:..}` team line puts the speaker on its own line, the text below.
  - EN Legacy: all lines stay inline, as designed.
  - DE Tinted: party lines split.
  - Crops are in `review/pics/crops/` (`l28-en-Tinted-sheet.png`, `l28-en-Legacy-sheet.png`,
    `l28-de-Tinted-sheet.png`). I looked at each.
- **Clean-up:** both boxes cleaned (`clean --all`, x-left then x-boss).

## Follow-ups

1. **Word plus macro speakers** (a word then `{19:..}` in DE, `{19:..}` then a word in CH and KR) are not split. The rule takes
   a name macro plus at most 3 joining characters. Census counts:
   - DE: 7 lines;
   - CH: 6;
   - KR: 12;
   - EN/FR/IT/SP: about 0.

   A per-language "group" pattern, or allowing one word before the macro, would cover them. Check for false splits
   among headings.
2. **The plain-text speaker path is proven by tests and the fixed offset, not live.** Devsave 78 (stbv01) did not
   reach the sphere scene; the talk started nothing. mcfr01 was not reached either. A later run should catch the
   owner's two scenes.
3. **Announcer and other names not in either dictionary** stay in "misses". They are inline by design (no
   hard-coded names).

## Owner check

Build with B274. Set Subtitles style to Tinted.

- **Places:**
  - the blitzball locker room on devsave 28 (the team cheer);
  - mcfr01, the scene the owner reported;
  - stbv01, the sphere scene the owner reported.
- **What to look for:** each speaker's name sits on its own line above the words, like party members' names,
  including in German.
- **In Legacy:** names stay inline, as before.
- **Not split yet:** lines where a word comes before or after the name macro in DE/CH/KR are a known follow-up.
