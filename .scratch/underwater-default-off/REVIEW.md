land
reviewed head 763ea09ef

Lead review (3-file change; full diff read; agent cap full, so no separate reviewer).

- UserSettings: default Underwater = Off; UnderwaterVersion = 1 with a one-time Load migration (On -> Off for files
  written before the change, Atmospheric kept), same pattern as MovieFrameGenVersion / SubtitleScaleVersion; the
  out-of-range clamp falls back to Off. A file saved after the change keeps a player's On.
- Tests: TheLookIsOffByDefault; OldSettingsFileDefaultsToOffOnceAndPicksStay (old On -> Off, Atmospheric stays,
  post-change On stays, Off round-trips); pre-R8 and out-of-range cases now expect Off.
- README default spots updated. OptionsPanel and LiveLookTests set the value explicitly; no other default reliance.
- Checks (helper): compile ok; EditMode "Underwater|UserSettings|LiveLook|GameSettings" 129/0/0.
