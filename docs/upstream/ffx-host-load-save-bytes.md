# Proposed ffx-host loader for save bytes

B14 adapted the private `ffx-host` harness loader in `native/ffx-unity-core/src/abi/saves/load.rs`. Both paths validate PC save bytes against the game's CRC, use the save manager's stock success/reset and state-copy calls, and queue the return map with `Native_MapJump(-1, 0)`. Unity resolves managed entries and reads files outside the game thread; it does not need the harness's path resolution or lockstep options.

Proposed API (names illustrative):

```rust
pub fn load_save_bytes(exec: &mut Exec, bytes: &[u8])
    -> Result<LoadSaveOutcome, LoadSaveError>;
```

Call it on the game thread at a safe update boundary. Return typed errors for invalid length, an unavailable manager or buffer, CRC rejection, and failure to queue the map transition. Rejected validation should leave the manager's previous buffer intact. A successful outcome means the map jump was queued, not that the room is drawn or field control has returned. A frontend can switch its private save book in that same job before the next map update; routing and UI policy remain outside the shared loader.

Using one shared byte loader would keep the harness and embedders on the same stock sequence without exposing developer path handling or duplicating offsets. This is a local proposal for Max to review; nothing has been opened upstream.
