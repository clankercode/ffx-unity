land with follow-ups
reviewed head 5d2b59dcb

# B510 voice-line-missing: review

Reviewer merged ffxu-dev (834b46768) into the lane cleanly (head 5d2b59dcb, no
conflicts) and re-ran every check on the merged tree. No code fixes were needed
or made; all findings below are follow-ups or notes.

## Findings (questions 1-6 of the review prompt)

1. Faithfulness. The release rule only fires on a bound line whose window has
   left states 1/2 (opening/open) before its start, so at ×1 a line that starts
   in its window is never released — the same code path the game already ran.
   The lane's ×1 census really is per-cue: I compared the read/start id
   sequences of the before log (20261218-011343-1812910, 50 events) and the
   after log (20261218-050708-675500, 50 events) and they are identical, not
   just equal counts. No release was logged at ×1 in any after-fix run.
   Residual risk is real but bounded: a script that deliberately starts a line
   after its window closed (long windows, battle/movie voices) would now be
   refused. Battle and movie voices do not go through Native_VoiceStandby_End
   so they are not watched; the remaining exposure is a field script with that
   pattern, for which no instance was found in the census rooms (hiku08,
   devsaves 52/22/8/3/5 at ×2/×4 — zero releases outside hiku08).

2. Hooks. The six seams (TkSndIsStandbyVoice, SndStandbyStream, SndStartStream2,
   Msg_ClampChoices, AtelRunCtrlWorkers, TkInitScene) are what the voice
   natives and MsgOpen call through the host table; a unit test pins both the
   seam list and that none is a VM-called native entry. Hooks run only when
   FFXU runs the game (registered in run_game via census.track), reset on
   TkInitScene, and are per-process statics — nothing to tear down on quit.
   Per-tick cost is one lock + window-state reads on the main thread only
   (is_main guard); the lock is dropped before the engine call in
   on_start_stream. No change under upstream/ or the ffx-rust tree
   (git diff against ffxu-dev touches only native/ffx-unity-core, C# runtime
   and docs).

3. VoiceLog/GameSettings. --voice-log and --mute-pull are off by default
   (HasFlag). VoiceLog.On caches the flag and only then sets GameAudio.Meter;
   Observe/Shown early-return when off, so no per-frame allocation in normal
   runs. VoiceLogTests (7) cover the env-flag behaviour, command naming
   (including bounds), speaker/page extraction and level formatting — real
   behaviour, not smoke. The GameAudio change meters the block before muting
   (so --mute-pull runs get mix=) and otherwise only moves MeterBlock out of
   the else-branch; AudioReplacementView just forwards the drained events to
   VoiceLog.Observe when on, and replacement playback is untouched (the event
   loop below is unchanged).

4. Class vs instance. The guard is a class fix for "window closes before
   start": it names no cue, scene or character, and runs at every speed. I ran
   two more voiced rooms at ×2 on the merged player: devsave 52 (37 reads,
   37 starts, the same 2 late lines as before the lane) and devsave 22
   (43/43 clean). Devsave 52's two late cues (0x1ffba504, 0x2002e5cb) are
   *not* standby-blocked: the guard never binds them (14 "not watched" notes
   in that run — no window opened within BIND_TICKS), so they play late exactly
   as they did before. The fix does not reach them; see follow-ups. Naming
   other cues cheaply: the census over any --voice-log run does it (reads with
   no start, starts with no read, late by event-frame age).

5. Tests. 18 native voice_cue tests pin the rule: release on close (states
   0/3/4, any open duration), no release when started in-window, no rebind,
   late-start silence including the same-control-work hiku08 case, ghost expiry
   (quiet 30 / stale 1800 ticks), scene reset, untracked starts pass through.
   Red evidence exists in the lane logs (native-red.log.out: 2 FAILED at the
   combined stage; FINDINGS.md records the ghost-model red 15/1). All 18 pass
   on the merged tree (review/native.log). VoiceLogTests cover real naming and
   flag behaviour (above).

6. Checks (all on the merged tree, head 5d2b59dcb):
   - tools/native.sh clippy linux: exit 0.
   - tools/native.sh test linux voice_cue: exit 0, 18/18 voice_cue tests ok.
   - tools/unity.sh check: "FFXU compile ok", exit 0.
   - check-test-filter.py --base ffxu-dev on the filter below: ok (selects
     VoiceLogTests, the only changed test class).
   - tools/unity.sh test EditMode with that filter: 37/37 passed (XML
     .scratch/unity-EditMode.5HIm5iXr.xml). Note: the AudioPolicy/AudioPause/
     AudioVolumes/AudioResampler/FocusAudio/GameSettingsIni class names did
     not match any test (the name filter matches on full test names, and those
     classes live under different namespaces/names), so in practice the run
     covered VoiceLogTests (7) + the five source-scan guards (30). The lane's
     own run was the same 37. The audio classes were not re-run by me; the
     GameAudio/GameHost changes they might cover are compile-checked and
     exercised live below.
   - Player built from the merged tree (native build+install, unity build
     linux64, all exit 0), synced to x-boss (5d2b59dcb). hiku08 ×2 census
     (log 20261218-062016-3795885): 24 reads, 23 starts, 0 late, 0 extra; the
     one dropped read is Lulu's 0x310c9492, released by design; Cid's
     0x311294c4 read u1597 and started once u1604 under his own subtitle; the
     released line's late start was refused in the same update (u1637). Same
     shape as the lane's after-fix numbers. Extra ×2 runs: devsave 52
     37/37 with the pre-existing 2 late; devsave 22 43/43 clean.
   - Owner players PID 2496191 / 1664712 were never touched; all runs via
     tools/xleft.sh on x-boss hidden, developer/viewer saves only.

## Fixes

None. No code was changed in review; the merge commit 5d2b59dcb is the only
review commit before this file.

## Implementer quality (glm-5.4)

Well: found the mechanism with numbers before fixing (standby-blocked read,
twice-started late line), built the census tooling that makes the claim
checkable, and — credit where due — caught two of its own hook defects from
live logs (entries never called by the VM; context is the shared control
work) and redesigned around them, with red tests at each stage. The final
notes are honest about what the guard cannot tell (which of two same-update
starts is the next line's) and about the still-open root cause.

Badly: spent a long while replaying the game's opening before reaching
hiku08 (the viewer-save/pack route to the scene took most of the early lane);
the first two hook designs were built on entries that never run, so two
player builds were spent in the census before the seams design; the REPORT
table's devsave-8 after numbers (30/33) differ from its before numbers
(31/34) without comment — the census run itself shows that is driver
variation (different windows reached), not the guard, but the report should
have said so. REPORT also understates the devsave-52 residue: "2 late (same
two)" is presented as unchanged background, when in fact those cues are
unbound and untouched by the fix — a reader could take the lane as closing
the class for them too.

## Follow-ups

1. Root cause is open: why window 0 closes one tick after opening at ×2+ in
   hiku08 (fade-out advancing per render frame vs MsgWaitEx in game ticks is
   the standing hypothesis). Until it is fixed at the root, a released line is
   skipped (subtitle only), not spoken.
2. Devsave 52's late cues 0x1ffba504 and 0x2002e5cb: never bound by the guard
   (no window within BIND_TICKS of the standby), so they still start ~260-300
   event frames late at ×2/×4. Same symptom family, different mechanism;
   needs its own census (why no window binds — another worker's window, or a
   window opened through a non-MsgOpen path?).
3. Brother's "Sin!" 0x3106d1c1 is never read at ×2/×4 by the talk-all driver
   (before and after). Not the standby case; a player at ×2 is unchecked.
4. AtelExecSoftWareReset asks TkSndIsStandbyVoice every tick and now hears
   "none" while a released line sits on the standby (320 notes in one earlier
   run). Harmless in the census runs, but worth a look if that path ever acts
   on the answer beyond a reset check.
5. Only Native_VoiceStandby_End standbys are watched; the poll/menu/battle
   natives are not. Any future report of a line playing late through those
   paths is outside this guard.

## Owner check

In the next build, go to the airship bridge cutscene (hiku08) at ×2 (and try
×4): Lulu's "Well? Let's go!" may be subtitle-only for that one line (the
window still closes early — that root cause is a follow-up), but Cid's "Hey,
how you plan on getting inside?" should now be voiced exactly once under his
own subtitle, and Lulu's line should not also play under it. At ×1 everything
should sound as before. If Cid is still silent or Lulu's line still plays
twice/late, that is a regression of this lane — send the report as usual.
