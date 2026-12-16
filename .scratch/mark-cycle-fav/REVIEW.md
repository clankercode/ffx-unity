land with follow-ups
reviewed head 9afe0b950

Read-only review (MiniMax M3.1 Flash) of 9afe0b950; lead fixed the two doc notes in 5aa9b90d7.

- `existing` is never -1 at the removal (early return when none and no entry); `_changes` keeps slots, not indices.
- The remembered list rule is unchanged (Forget only for Favourite or was-for-sale); auto-sale watch and shop
  favourite pinning read the slot's mark, so a cleared favourite is no longer protected, as the owner wants.
- The new test fails at press 3 on the old code and covers hand-set marks and a reload.

Follow-ups (small):
- SetMark matches the entry by slot only: clearing a slot whose stored fingerprint is stale removes it (as for-sale
  already did).
- The test could also assert the store's count is 0.
