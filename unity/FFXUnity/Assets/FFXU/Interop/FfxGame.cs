// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/FfxGame.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: C ABI, managed buffer ownership and typed payloads.
#nullable enable
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using static FFXU.Interop.NativeMethods;

namespace FFXU.Interop
{
    /// <summary>Per-bus native audio pause bitmask (lane B356, matches <c>buses::*</c> in the native core).</summary>
    [Flags]
    public enum AudioBusMask : uint
    {
        None = 0,
        Music = 1u << 0,
        Ambience = 1u << 1,
        Voice = 1u << 2,
        Effects = 1u << 3,
        Movie = 1u << 4,
        /// <summary>Voice, effects and movie: held under the Esc menu when "Music in the Esc menu" is "Keeps playing".</summary>
        NonMusic = Voice | Effects | Movie,
        /// <summary>Every bus: held by "Pause while minimized" or by the Esc menu when set to "Pauses".</summary>
        All = Music | Ambience | Voice | Effects | Movie,
    }

    /// <summary>Main-thread face of the native game. Only AudioPull may run on the audio thread.</summary>
    public sealed partial class FfxGame : IDisposable
    {
        public const uint ExpectedAbi = 3;
#if FFXU_RELEASE && !UNITY_EDITOR
        public const bool IsDevBuild = false;
#else
        public const bool IsDevBuild = true;
#endif
        private IntPtr _game;
        private readonly bool _allowDevBattleWin;
        private readonly bool _allowDevEval;
        private readonly object _audioGate = new();
        private string _startError = "";
        private bool _disposed;
        private readonly SnapshotTiming _timing = new();
        private readonly TextResult _snapshotResult;
        private NativeMethods.Buffer _prev, _curr;

        public FfxGame(bool allowDevBattleWin = IsDevBuild, bool allowDevEval = false)
        {
            _allowDevBattleWin = IsDevBuild && allowDevBattleWin;
            _allowDevEval = IsDevBuild && allowDevEval;
            uint abi;
            try { abi = ffxu_abi_version(); }
            catch (DllNotFoundException e)
            {
                throw new InvalidOperationException("Could not load ffx_unity_core. Install the matching x64 Unity native plugin and its dependencies.", e);
            }
            catch (EntryPointNotFoundException e)
            {
                throw new InvalidOperationException("The loaded ffx_unity_core does not export its ABI version.", e);
            }
            if (abi != ExpectedAbi)
                throw new InvalidOperationException($"ffx_unity_core ABI mismatch: expected {ExpectedAbi}, library reports {abi}.");
            Version = Parse<LibraryVersion>(ReadText(ffxu_version));
            _snapshotResult = ReadSnapshots;
        }

        public LibraryVersion Version { get; }

        /// <summary>Whether forced battle wins are allowed on this instance (dev builds only, lane B310).</summary>
        public bool AllowDevBattleWin => _allowDevBattleWin;
        /// <summary>Whether Lua-eval memory access is allowed on this instance (dev builds only, lane B530).</summary>
        public bool AllowDevEval => _allowDevEval;

#if UNITY_EDITOR
        /// <summary>The editor's session owner records this pointer while the wrapper is attached.</summary>
        public IntPtr EditorHandle => _game;

        /// <summary>Adopts the editor-session handle without booting a second game.</summary>
        public static FfxGame AttachEditorHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero) throw new ArgumentException("Missing native game handle.", nameof(handle));
            return new FfxGame { _game = handle };
        }

        /// <summary>Waits for any in-flight pull and detaches the wrapper without stopping native threads.</summary>
        public void DetachEditorHandle()
        {
            lock (_audioGate)
            {
                _game = IntPtr.Zero;
                _disposed = true;
            }
        }
#endif

        /// <summary>Requests an Atel wait report if scripts stop progressing after boot.</summary>
        public static void EnableAtelStallCheck() => ffxu_enable_atel_stall_check();
        public static string DrainInputTrace() => ReadText((b, n) => ffxu_input_trace_drain(b, n));

        /// <summary>
        /// Development only: what the host has used of the game's memory, as JSON (the heap's high-water mark and
        /// the address space; native/include/ffx_unity_diagnostics.h). Empty before the game runs.
        /// </summary>
        public string HostMemory => _game == IntPtr.Zero ? "" : ReadText((b, n) => ffxu_host_memory(_game, b, n));

        /// <summary>
        /// Development only (lane N3, host-cost): where the game's main thread spent its frames since the last call, as
        /// one line of "key value" pairs, then a new window (native/include/ffx_unity_diagnostics.h). With a
        /// <paramref name="name"/>, the host's sampler writes the window's samples under that name. Empty unless the
        /// player started with <c>--host-cost</c>.
        /// </summary>
        public string HostCost(string name = "") => _game == IntPtr.Zero ? "" : ReadText((b, n) => ffxu_host_cost(_game, name, b, n));

        private bool _telemetryMissing;

        /// <summary>
        /// Lane B433 (frame-telemetry): enables or disables the native lock-free per-game-update telemetry ring.
        /// Off by default (zero recording). Safe on older native plug-ins (no-op if entry point is absent).
        /// </summary>
        public bool SetTelemetryEnabled(bool enabled)
        {
            if (_game == IntPtr.Zero || _telemetryMissing) return false;
            try
            {
                ffxu_telemetry_set_enabled(_game, enabled ? 1 : 0);
                return true;
            }
            catch (EntryPointNotFoundException)
            {
                _telemetryMissing = true;
                return false;
            }
        }

        /// <summary>Lane B433: whether the native per-game-update telemetry ring is currently recording.</summary>
        public bool TelemetryEnabled
        {
            get
            {
                if (_game == IntPtr.Zero || _telemetryMissing) return false;
                try { return ffxu_telemetry_is_enabled(_game) != 0; }
                catch (EntryPointNotFoundException) { _telemetryMissing = true; return false; }
            }
        }

        /// <summary>
        /// Lane B433: copies up to <paramref name="buffer"/>.Length newest per-game-update telemetry rows with
        /// <c>Seq &gt; afterSeq</c> (chronological order) into <paramref name="buffer"/> with zero heap allocations.
        /// </summary>
        public int ReadTelemetry(HostTelemetryRow[] buffer, ulong afterSeq)
        {
            if (_game == IntPtr.Zero || _telemetryMissing || buffer == null || buffer.Length == 0) return 0;
            try { return ffxu_telemetry_read(_game, buffer, (uint)buffer.Length, afterSeq); }
            catch (EntryPointNotFoundException) { _telemetryMissing = true; return 0; }
        }

        /// <summary>Launches the process's only game, with a private documents directory.</summary>
        public bool Start(string gameDir, string documentsDir)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(FfxGame));
            if (_game != IntPtr.Zero) return false;
#if !FFXU_RELEASE || UNITY_EDITOR
            if (_allowDevBattleWin)
            {
                try { ffxu_enable_dev_battle_win(); }
                catch (EntryPointNotFoundException) { }
            }
            if (_allowDevEval)
            {
                try { ffxu_enable_dev_eval(); }
                catch (EntryPointNotFoundException) { }
            }
#endif
            var error = ArrayPool<byte>.Shared.Rent(4096);
            try
            {
                error[0] = 0;
                lock (_audioGate)
                    _game = ffxu_start(gameDir, documentsDir, error, (uint)error.Length);
                _startError = _game == IntPtr.Zero ? ErrorText(error, "native start failed") : "";
                return _game != IntPtr.Zero;
            }
            finally { ArrayPool<byte>.Shared.Return(error); }
        }

        /// <summary>Consumes the handle; false means the native thread was detached on timeout.</summary>
        public bool Stop(double timeout = 2.0)
        {
            lock (_audioGate)
            {
                if (_game == IntPtr.Zero) return true;
                int result = ffxu_stop(_game, timeout);
                _game = IntPtr.Zero;
                return result == 1;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            bool stopped = Stop();
            _disposed = true;
            if (!stopped) throw new TimeoutException("ffx_unity_core timed out; a native thread may remain until process exit.");
        }

        public bool IsRunning => _game != IntPtr.Zero && ffxu_is_running(_game) != 0;
        public string LastError => _game == IntPtr.Zero ? _startError : ReadText((b, n) => ffxu_last_error(_game, b, n));
        public GameState State => Parse<GameState>(ReadText((b, n) => ffxu_state(_game, b, n)));
        /// <summary>The host's main-thread timing since the last call (a new window each call): updates, update and flip ms,
        /// the main thread's busy, wait and sleep ms per update. A diagnostic.</summary>
        public string Timing() => ReadText((b, n) => ffxu_timing(_game, b, n));
        public long SnapshotUpdate => _game == IntPtr.Zero ? -1 : ffxu_snapshot_update(_game);
        /// <summary>The game's ticks (<c>Sg_MainLoop</c> calls, 30 a second at 1×) so far, or -1 without a game; a cheap
        /// counter read, for the FPS HUD's ticks/s card (B408). The full history stays in <see cref="GameState.SnapshotTicks"/>.</summary>
        public long SnapshotTick => _game == IntPtr.Zero ? -1 : ffxu_snapshot_tick(_game);

        private int ReadSnapshots(byte[] b, uint n) => ffxu_snapshots_held(_game, out _prev, out _curr, b, n);

        /// <summary>Copies the newest pair; omit copying its previous packet when already decoded.</summary>
        public SnapshotPair SnapshotsHeld(ref byte[] previous, ref byte[] current, long alreadyDecoded = -1)
        {
            ReadSnapshotTiming(_timing);
            int currentLength = CopyInto(_curr, ref current);
            int previousLength = _timing.previous_update == alreadyDecoded ? 0 : CopyInto(_prev, ref previous);
            return new SnapshotPair(_timing, previousLength, currentLength);
        }

        private void ReadSnapshotTiming(SnapshotTiming into)
        {
            var pool = ArrayPool<byte>.Shared;
            var buffer = pool.Rent(1024);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = ffxu_snapshots_held(_game, out _prev, out _curr, buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native text call failed"));
                    if (length < buffer.Length)
                    {
                        if (!TryParseTiming(buffer.AsSpan(0, length), into))
                            JsonUtility.FromJsonOverwrite(Encoding.UTF8.GetString(buffer, 0, length), into);
                        return;
                    }
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }

        private static readonly byte[] KUpdate = Encoding.ASCII.GetBytes("\"update\":");
        private static readonly byte[] KPrevUpdate = Encoding.ASCII.GetBytes("\"previous_update\":");
        private static readonly byte[] KTimestamp = Encoding.ASCII.GetBytes("\"timestamp_usec\":");
        private static readonly byte[] KAge = Encoding.ASCII.GetBytes("\"age\":");
        private static readonly byte[] KInterval = Encoding.ASCII.GetBytes("\"interval\":");

        public static bool TryParseTiming(
            ReadOnlySpan<byte> json,
            out long update,
            out long previousUpdate,
            out long timestampUsec,
            out double age,
            out double interval)
        {
            update = previousUpdate = timestampUsec = 0;
            age = interval = 0;
            while (json.Length > 0 && IsJsonSpace(json[0])) json = json.Slice(1);
            while (json.Length > 0 && IsJsonSpace(json[json.Length - 1])) json = json.Slice(0, json.Length - 1);
            if (json.Length < 2 || json[0] != (byte)'{' || json[json.Length - 1] != (byte)'}')
                return false;
            if (!TryFieldInt64(json, KUpdate, out long u)
                || !TryFieldInt64(json, KPrevUpdate, out long pu)
                || !TryFieldInt64(json, KTimestamp, out long ts)
                || !TryFieldDouble(json, KAge, out double a)
                || !TryFieldDouble(json, KInterval, out double iv))
                return false;
            update = u;
            previousUpdate = pu;
            timestampUsec = ts;
            age = a;
            interval = iv;
            return true;
        }

        private static bool TryParseTiming(ReadOnlySpan<byte> json, SnapshotTiming into)
        {
            if (!TryParseTiming(json, out long u, out long pu, out long ts, out double age, out double interval))
                return false;
            into.update = u;
            into.previous_update = pu;
            into.timestamp_usec = ts;
            into.age = age;
            into.interval = interval;
            return true;
        }

        private static bool IsJsonSpace(byte b) =>
            b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n';

        private static bool IsJsonValueEnd(byte b) =>
            b == (byte)',' || b == (byte)'}' || IsJsonSpace(b);

        private static bool TryFieldInt64(ReadOnlySpan<byte> json, ReadOnlySpan<byte> key, out long value)
        {
            int i = json.IndexOf(key);
            if (i < 0) { value = 0; return false; }
            var tail = json.Slice(i + key.Length);
            while (tail.Length > 0 && IsJsonSpace(tail[0])) tail = tail.Slice(1);
            if (!System.Buffers.Text.Utf8Parser.TryParse(tail, out value, out int consumed)
                || consumed <= 0 || consumed >= tail.Length || !IsJsonValueEnd(tail[consumed]))
            {
                value = 0;
                return false;
            }
            return true;
        }

        private static bool TryFieldDouble(ReadOnlySpan<byte> json, ReadOnlySpan<byte> key, out double value)
        {
            int i = json.IndexOf(key);
            if (i < 0) { value = 0; return false; }
            var tail = json.Slice(i + key.Length);
            while (tail.Length > 0 && IsJsonSpace(tail[0])) tail = tail.Slice(1);
            if (!System.Buffers.Text.Utf8Parser.TryParse(tail, out value, out int consumed)
                || consumed <= 0 || consumed >= tail.Length || !IsJsonValueEnd(tail[consumed])
                || !double.IsFinite(value))
            {
                value = 0;
                return false;
            }
            return true;
        }

        public SnapshotPair Snapshots(ref byte[] previous, ref byte[] current) => SnapshotsHeld(ref previous, ref current);
        public byte[] EffectDraws(uint update) => Bytes(ffxu_effect_draws(_game, update, out var b), b);
        public int EffectDrawsInto(uint update, ref byte[] buffer) => CopyInto(ffxu_effect_draws_held(_game, update, out var b), b, ref buffer);
        public int EffectDrawsInto(uint update, ref byte[] buffer, ref byte[] topology, out int topologyLength)
        {
            // The export was added without changing ABI 3. Older plugins can
            // still supply FXDR, but have no topology information.
            if (!_legacyEffectDraws)
            {
                try
                {
                    int status = ffxu_effect_draws_with_topology_held(_game, update, out var draws, out var kinds);
                    topologyLength = CopyInto(status, kinds, ref topology);
                    return CopyInto(status, draws, ref buffer);
                }
                catch (EntryPointNotFoundException) { _legacyEffectDraws = true; }
            }
            topologyLength = -1;
            return EffectDrawsInto(update, ref buffer);
        }
        private bool _legacyEffectDraws;
        public int ClothInto(uint update, ref byte[] buffer) => CopyInto(ffxu_cloth_held(_game, update, out var b), b, ref buffer);
        public int EffectDrawOwnersInto(uint update, ref byte[] buffer) => CopyInto(ffxu_effect_draw_owners(_game, update, out var b), b, ref buffer);
        public int[] EffectDrawOwners(uint update) => Words(Bytes(ffxu_effect_draw_owners(_game, update, out var b), b));

        /// <summary>
        /// Lane B565: the last battle <see cref="RequestBattle"/> accepted, as <c>field,group,formation</c>.
        /// Empty until one is. The shared self-test game-over watch names a battle from this when no
        /// <c>--battle=</c> was given.
        /// </summary>
        public static string LastRequestedBattle { get; private set; } = "";

        public bool RequestBattle(int field, int group, int formation)
        {
            bool ok = ffxu_request_battle(_game, field, group, formation) != 0;
            if (ok) LastRequestedBattle = field + "," + group + "," + formation;
            return ok;
        }
        public bool SetBattleParty(byte[] party) => ffxu_set_battle_party(_game, party, (uint)party.Length) != 0;
        /// <summary>Self-checks only: party actor <paramref name="actor"/>'s Overdrive gauge full at the first turn menu.</summary>
        public bool SelfCheckFullGauge(int actor) => ffxu_selfcheck_full_gauge(_game, (uint)actor) != 0;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_selfcheck_unlock_wakka_reels(IntPtr g);

        /// <summary>Self-checks only: unlocks all four of Wakka's Slots Overdrives during a self-check.</summary>
        public bool SelfCheckUnlockWakkaReels()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_selfcheck_unlock_wakka_reels(_game) != 0; }
            catch (EntryPointNotFoundException) { return false; }
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_selfcheck_full_summons(IntPtr g);

        /// <summary>Lane B383 (self-checks only): sets SAVE_MENU bit 0x800 (Aeons: Normal) for --bench-full-summons.</summary>
        public bool SelfCheckFullSummons()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_selfcheck_full_summons(_game) != 0; }
            catch (EntryPointNotFoundException) { return false; }
        }
        /// <summary>
        /// Lane B178, weapon-fire self-check only: Firestrike on these characters' (save indices) equipped weapons,
        /// before a battle is asked for. The lines come back in <see cref="RequestResults"/>.
        /// </summary>
        public bool SelfCheckGiveFirestrike(byte[] chrs) => ffxu_selfcheck_give_firestrike(_game, chrs, (uint)chrs.Length) != 0;
        /// <summary>
        /// Gate rule for <see cref="RequestBattleWin"/> (lane B310): only development builds may force a battle
        /// victory; release builds (<c>FFXU_RELEASE</c>) always refuse without invoking native code.
        /// </summary>
        public static bool TryRequestBattleWin(bool allowDevBattleWin, Func<bool> invokeNative)
        {
            if (!allowDevBattleWin || invokeNative == null) return false;
            return invokeNative();
        }

        /// <summary>
        /// Development only (lane B92, gated by lane B310): ends the active battle as a victory through the game's
        /// own end-of-battle path (<c>Native_7034_BtlSetEndForced(2)</c>). Never edits HP. Refused in release builds
        /// (both here and in native <c>Game::request_battle_win</c>). Result appears in <see cref="RequestResults"/>.
        /// </summary>
        public bool RequestBattleWin()
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return false;
#else
            return TryRequestBattleWin(_allowDevBattleWin, InvokeRequestBattleWin);
#endif
        }

#if !FFXU_RELEASE || UNITY_EDITOR
        private bool InvokeRequestBattleWin()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_request_battle_win(_game) != 0; }
            catch (EntryPointNotFoundException) { return false; }
        }
#endif

        /// <summary>
        /// Development only (lane B565): ends the active battle as the party falling through the game's own
        /// end-of-battle path (<c>END_FORCED</c> 1). Never edits HP. Refused in release builds, and native also
        /// refuses unless the process was started with <c>--selftest-wipe</c>. Result appears in
        /// <see cref="RequestResults"/>. True means the job was queued, not that the battle has ended yet.
        /// </summary>
        public bool RequestBattleLose()
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return false;
#else
            return TryRequestBattleWin(_allowDevBattleWin, InvokeRequestBattleLose);
#endif
        }

#if !FFXU_RELEASE || UNITY_EDITOR
        private bool InvokeRequestBattleLose()
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_request_battle_lose(_game) != 0; }
            catch (EntryPointNotFoundException) { return false; }
        }
#endif
        /// <summary>
        /// Lua-eval memory (lane B530, dev builds only through the one-shot native enable at
        /// start): typed reads copy from the host arena; writes queue on the game thread at
        /// its frame boundary and their outcome comes from <see cref="EvalWriteResult"/>, never
        /// from <see cref="RequestResults"/> (those answers belong to their own request). Release
        /// builds (or a game started without the enable) refuse without touching native memory
        /// paths: reads return 0 bytes, writes return false, the outcome is empty. These are the
        /// native half of <c>ffxu.dev.*</c>; the C# boundary rule lives in <c>EvalMemory</c>.
        /// </summary>
        public int EvalRead(uint addr, byte[] buf)
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return 0;
#else
            if (_game == IntPtr.Zero || !_allowDevEval || buf == null || buf.Length == 0) return 0;
            // A range native refuses (not mapped, outside the game image) comes back as -1, the reason in LastError.
            try { return ffxu_eval_read(_game, addr, buf, (uint)buf.Length); }
            catch (EntryPointNotFoundException) { return 0; }
#endif
        }

        public bool EvalWrite(uint addr, byte[] data)
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return false;
#else
            if (_game == IntPtr.Zero || !_allowDevEval || data == null || data.Length == 0 || data.Length > 4096) return false;
            try { return ffxu_eval_write(_game, addr, data, (uint)data.Length) != 0; }
            catch (EntryPointNotFoundException) { return false; }
#endif
        }

        /// <summary>Lane B530: the outcome of the last <see cref="EvalWrite"/> once the game thread reached its
        /// frame boundary ("eval write: N bytes @0x... old=... new=..." or "eval write refused: ..."), or an empty
        /// string until then. The eval session reads it while a write call waits for its outcome; <see cref="RequestResults"/> is
        /// not involved.
        /// Native hands it over only whole: a longer outcome stays for the second call <see cref="ReadText"/> makes.</summary>
        public string EvalWriteResult()
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            return "";
#else
            if (_game == IntPtr.Zero || !_allowDevEval) return "";
            try { return ReadText((b, n) => ffxu_eval_write_result(_game, b, n)); }
            catch (EntryPointNotFoundException) { return ""; }
#endif
        }

        public uint EvalBase
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            get { return 0; }
#else
            get
            {
                if (_game == IntPtr.Zero || !_allowDevEval) return 0;
                try { return ffxu_eval_base(_game); }
                catch (EntryPointNotFoundException) { return 0; }
            }
#endif
        }

        public bool RequestDevSave(int n) => ffxu_request_devsave(_game, n) != 0;
        public bool RequestMapJump(int map, int entrance) => ffxu_request_map_jump(_game, map, entrance) != 0;
        /// <summary>
        /// Lane B66: cheap pre-check for <see cref="RequestMapJump"/>. Returns <c>null</c> when a jump to
        /// (<paramref name="map"/>, <paramref name="entrance"/>) is allowed right now, or the native refusal reason.
        /// </summary>
        /// <summary>The pre-check's answer until the game thread has read the field state for it (it reads only while
        /// asked, lane B66's review): not a refusal, just "ask again next frame".</summary>
        public const string MapJumpChecking = "checking the game's state";
        /// <summary>The native pre-check's refusal while the game is paused (game.rs check_map_jump_with): it clears by
        /// itself once the game runs again, so callers that wait for a room's opening may ask again.</summary>
        public const string MapJumpPaused = "cannot warp while the game is paused";
        /// <summary>Lane B539: the native live-gate refusals (map_jump.rs check_gate), each from the field's state right
        /// now (a fade, a room change, a menu, a cutscene...), so each clears by itself; the target refusals (a bad room
        /// or entrance, check_target) never do. MapFogTests pins this list to check_gate's texts.</summary>
        public static readonly string[] MapJumpLiveRefusals =
        {
            "game has not loaded a field yet",
            "cannot warp from the title or opening screen",
            "cannot warp during a battle",
            "a room change is already in progress",
            "a screen fade is in progress",
            "cannot warp while the field menu is open",
            "cannot warp while paused or during a movie",
            "cannot warp while a dialog or message window is open",
            "cannot warp while an event effect is playing",
            "cannot warp without field control (cutscene or event)",
        };
        public string? MapJumpRefusal(int map, int entrance)
        {
            if (_game == IntPtr.Zero) return "game is not running";
            try
            {
                string reason = ReadText((b, n) => ffxu_map_jump_check(_game, map, entrance, b, n));
                return reason.Length > 0 ? reason : null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }
        /// <summary>Lane B137: static native map-jump refusal table as JSON <c>{"3":"...",...}</c>.</summary>
        public string? MapJumpRefusedRoomsJson()
        {
            try
            {
                string text = ReadText((b, n) => ffxu_map_jump_refused_rooms(b, n));
                return text.Length > 0 ? text : null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }
        /// <summary>Lane B137: live <c>g_SaveData</c> fields for the room graph (visited/story/airship) as JSON.</summary>
        public string? RoomGraphSaveStateJson()
        {
            if (_game == IntPtr.Zero) return null;
            try
            {
                string text = ReadText((b, n) => ffxu_room_graph_save_state(_game, b, n));
                return text.Length > 0 ? text : null;
            }
            catch (EntryPointNotFoundException) { return null; }
        }
        /// <summary>Lane B496: the prefix of a note in the native request results that is not an answer to a request
        /// (a developer-save boot's sphere-grid rebuild line, native <c>devboot.rs</c>).</summary>
        public const string DevBootNotePrefix = "devboot: ";
        /// <summary>Whether a native request-result line is a note rather than a request's answer.</summary>
        public static bool IsDevBootNote(string line) =>
            line != null && line.StartsWith(DevBootNotePrefix, StringComparison.Ordinal);
        /// <summary>The request answers in <paramref name="lines"/>, in order, leaving out the notes
        /// (<see cref="IsDevBootNote"/>).</summary>
        public static string[] RequestAnswers(string[] lines)
        {
            if (lines == null || lines.Length == 0) return lines ?? Array.Empty<string>();
            int keep = 0;
            for (int i = 0; i < lines.Length; i++)
                if (!IsDevBootNote(lines[i])) keep++;
            if (keep == lines.Length) return lines;
            var answers = new string[keep];
            int at = 0;
            for (int i = 0; i < lines.Length; i++)
                if (!IsDevBootNote(lines[i])) answers[at++] = lines[i];
            return answers;
        }
        /// <summary>Answers to the requests made so far (in order), draining the native queue. Notes such as a
        /// developer-save boot's rebuild line (<see cref="DevBootNotePrefix"/>) are left out: they stay in the
        /// native log only (lane B496).</summary>
        public string[] RequestResults() =>
            RequestAnswers(ParseArray<string>(ReadText((b, n) => ffxu_request_results(_game, b, n))));
        public double SetSpeed(double speed) => ffxu_set_speed(_game, speed);
        /// <summary>Seconds of the game's mix between the mixer and what is heard (the native queue and the time-stretch,
        /// not Unity's DSP buffer), and the rate the mix is stretched at now (1: as it is): a stock movie's picture is
        /// that far behind the game's movie frame, at that rate. Cheap (no JSON).</summary>
        public static double AudioHeardBehind(out double rate) => ffxu_audio_heard_behind(out rate);

        /// <summary>The manager movie's sound as heard, in movie seconds (-1: no sound track, -2: not playing yet), from
        /// where its reads fell in the game's mix (not Unity's DSP buffer), and the rate the mix is stretched at now:
        /// a stock movie's picture clock. Cheap (no JSON).</summary>
        public static double MovieHeard(out double rate) => ffxu_movie_heard(out rate);

        /// <summary>Per-bus native sound hold (lane B356): pauses only the buses named in <paramref name="mask"/>
        /// (5 ms fade out, held in place, 5 ms fade in on resume) while unpaused buses continue without dipping.
        /// One FFI call; falls back to whole-mix pause if an older plug-in lacks <c>ffxu_audio_set_paused_buses</c>.</summary>
        public static bool SetAudioPaused(AudioBusMask mask)
        {
            // the Esc menu calls this with or without a game (and its tests without a plugin): never fail the menu
            try { return ffxu_audio_set_paused_buses((uint)(mask & AudioBusMask.All)) != 0; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException)
            {
                try { return ffxu_audio_set_paused(mask != AudioBusMask.None ? 1 : 0) != 0; }
                catch (DllNotFoundException) { return false; }
                catch (EntryPointNotFoundException) { return false; }
            }
        }
        /// <summary>Allows the mix's time-stretch at speeds other than 1× (the default) or turns it off (process-wide).</summary>
        public static bool SetAudioStretch(bool on) => ffxu_audio_set_stretch(on ? 1 : 0) != 0;
        /// <summary>The buses <see cref="SetAudioRealtime"/> takes: the music and the room's ambience (lane B24).</summary>
        public const int MusicBus = 0, AmbienceBus = 1;
        /// <summary>
        /// The mix one bus at a time (the default: music and ambience can stay in real time) or summed and stretched as a
        /// whole (B18's way; a test's baseline). Process-wide. False when the plug-in has no buses (an older one).
        /// </summary>
        public static bool SetAudioBuses(bool on)
        {
            try { return ffxu_audio_set_buses(on ? 1 : 0) != 0; }
            catch (EntryPointNotFoundException) { return false; }
        }
        /// <summary>Test capture of each bus's input and the output into <paramref name="dir"/> (raw stereo f32, 48 kHz).</summary>
        public static bool AudioBusDump(string dir, double seconds)
        {
            try { return ffxu_audio_bus_dump(dir, seconds) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }
        /// <summary>Plays <paramref name="bus"/> (<see cref="MusicBus"/> or <see cref="AmbienceBus"/>) in real time (true) or at the game's speed.</summary>
        public static bool SetAudioRealtime(int bus, bool realtime)
        {
            try { return ffxu_audio_set_realtime(bus, realtime ? 1 : 0) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }
        /// <summary>Sets the process-wide native menu hold-repeat speed preset (0 Normal, 1 Fast, 2 Fastest; lane B359).</summary>
        public static int SetMenuRepeatSpeed(int preset)
        {
            try { return ffxu_set_menu_repeat_speed(preset); }
            catch (EntryPointNotFoundException) { return preset; }
            catch (DllNotFoundException) { return preset; }
        }
        public double Speed => ffxu_speed(_game);
        /// <summary>The speed the game runs at now: <see cref="Speed"/>, or a full-screen movie's cap below it (B18).</summary>
        public double RunningSpeed
        {
            get
            {
                try { return ffxu_speed_running(_game); }
                catch (EntryPointNotFoundException) { return Speed; }
            }
        }
        public bool SetPaused(bool on) => ffxu_set_paused(_game, Bit(on)) != 0;
        public bool IsPaused => ffxu_is_paused(_game) != 0;
        public bool Step(uint updates = 1) => ffxu_step(_game, updates) != 0;
        public bool SetFast(bool on) => ffxu_set_fast(_game, Bit(on)) != 0;
        public void ScanInput(int scan, bool down) => ffxu_scan_input(_game, scan, Bit(down));
        public bool KeyInput(int scan, bool down)
        {
            if (_game == IntPtr.Zero || scan <= 0 || scan > 255) return false;
            ScanInput(scan, down);
            return true;
        }
        public void MouseInput(in MouseEvent e) => ffxu_mouse_input(_game, e);
        public void MouseExited() => ffxu_mouse_exited(_game);
        public void SetWindow(Vector2Int size, Vector2Int screen, Vector2Int origin) =>
            ffxu_set_window(_game, new Vec2i(size.x, size.y), new Vec2i(screen.x, screen.y), new Vec2i(origin.x, origin.y));
        public void SetFocus(bool focused) => ffxu_set_focus(_game, Bit(focused));
        /// <summary>Lane B69/B129: the window is minimized (the game's own draw work stops from the next update; never sleeps on restore).</summary>
        public bool SetHidden(bool on) => _game != IntPtr.Zero && ffxu_set_hidden(_game, Bit(on)) != 0;
        /// <summary>Lane B129: true once fresh effects have been captured after restoring from minimized (or no restore is pending).</summary>
        public bool HiddenRestoreReady => _game == IntPtr.Zero || ffxu_hidden_restore_ready(_game) != 0;
        /// <summary>Lane B69: the hidden flag's state as JSON (asked, frame, frames, fills, meshes, shadows).</summary>
        public string HiddenState => _game == IntPtr.Zero ? "" : ReadText((b, n) => ffxu_hidden_state(_game, b, n));
        public void SetPollPads(bool on) => ffxu_set_poll_pads(_game, Bit(on));
        public void PadState(int index, in PadState state) => ffxu_pad_state(_game, index, state);
        public void PadRemoved(int index) => ffxu_pad_removed(_game, index);
        public PadVibration GetPadVibration(int index)
        {
            ffxu_pad_vibration(_game, index, out var vibration);
            return vibration;
        }

        /// <summary>Pulls interleaved 48 kHz stereo; returns frames copied, zero-filling the tail.</summary>
        public int AudioPull(float[] stereo, int frames)
        {
            if (frames < 0 || frames > stereo.Length / 2) throw new ArgumentOutOfRangeException(nameof(frames));
            if (Monitor.TryEnter(_audioGate))
            {
                try { if (_game != IntPtr.Zero) return ffxu_audio_pull(_game, stereo, frames); }
                finally { Monitor.Exit(_audioGate); }
            }
            Array.Clear(stereo, 0, frames * 2);
            return 0;
        }

        internal delegate int TextResult(byte[] buffer, uint capacity);
        private delegate int BinaryTextResult(out NativeMethods.Buffer bytes, byte[] buffer, uint capacity);
        private static int Bit(bool value) => value ? 1 : 0;

        private static string ErrorText(byte[] b, string fallback)
        {
            int length = Array.IndexOf(b, (byte)0);
            return length > 0 ? Encoding.UTF8.GetString(b, 0, length) : fallback;
        }

        private static string ReadText(TextResult call)
        {
            var pool = ArrayPool<byte>.Shared;
            var buffer = pool.Rent(1024);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = call(buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native text call failed"));
                    if (length < buffer.Length) return Encoding.UTF8.GetString(buffer, 0, length);
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }

        /// <summary>
        /// Why the last state read that came back empty (<see cref="SaveEditorState"/>, <see cref="AbilityCuratorState"/>)
        /// did: what the native reader answered. Null after a read that came back. For the FAIL line of a check that
        /// waited on it.
        /// </summary>
        internal string? LastStateRead { get; private set; }

        /// <summary>Notes, as <see cref="LastStateRead"/>, a state read that came back with something no one can use (not JSON).</summary>
        internal void NoteStateRead(string why) => LastStateRead = why;

        /// <summary>The largest buffer one <see cref="AskText"/> rents.</summary>
        internal const int MostBytes = 16 * 1024 * 1024;

        /// <summary>The most times one <see cref="AskText"/> asks.</summary>
        internal const int MostAsks = 8;

        /// <summary>
        /// <see cref="ReadText"/> for a reader whose answer is the game's state right now and that answers a negative number
        /// for no (lane B543): false then, with <see cref="LastStateRead"/> saying what the reader answered; never an exception.
        /// </summary>
        private bool TryReadText(string reader, string section, TextResult call, int firstBytes, out string text)
        {
            if (AskText(call, firstBytes, out text, out int answer))
            {
                LastStateRead = null;
                return true;
            }
            LastStateRead = DescribeRead(reader, section, answer);
            return false;
        }

        /// <summary>The FAIL line's words for a state read that did not come back.</summary>
        internal static string DescribeRead(string reader, string section, int answer) =>
            reader + " '" + section + "': " + (answer < 0
                ? "the native reader answered " + answer + (answer == -1 ? " (no game is loaded)"
                    : answer == -2 ? " (the section is unknown)" : "")
                : answer == 0 ? "the native reader answered nothing (a panic in the plugin)"
                : "the answer kept growing: " + answer + " B after " + MostAsks + " asks");

        /// <summary>
        /// Runs <paramref name="call"/> with a pooled buffer of <paramref name="firstBytes"/> bytes or more until the text
        /// fits. A reader answers the text's length when the buffer is too small; as the answer is the game's state right
        /// now it can change between two asks (forgetting an ability makes <c>abilities:0</c> one byte longer, and release
        /// 244's live check asked right as the edit landed), so the buffer grows and the reader is asked again, at most
        /// <see cref="MostAsks"/> times. A negative answer (no) or 0 (nothing written) is handed back in
        /// <paramref name="answer"/> with false.
        /// </summary>
        internal static bool AskText(TextResult call, int firstBytes, out string text, out int answer)
        {
            text = "";
            answer = 0;
            var pool = ArrayPool<byte>.Shared;
            byte[] buffer = pool.Rent(firstBytes);
            try
            {
                for (int asks = 1; ; asks++)
                {
                    buffer[0] = 0;
                    int length = call(buffer, (uint)buffer.Length);
                    answer = length;
                    if (length <= 0) return false;
                    if (length < buffer.Length)
                    {
                        text = Encoding.UTF8.GetString(buffer, 0, length);
                        return true;
                    }
                    if (asks == MostAsks || length > MostBytes) return false;
                    byte[] larger = pool.Rent(Math.Max(length + 1, Math.Min(MostBytes, buffer.Length * 2)));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }

        private static (T Metadata, byte[] Bytes) ReadBinaryText<T>(BinaryTextResult call)
        {
            NativeMethods.Buffer buffer = default;
            var text = ReadText((b, n) => call(out buffer, b, n));
            var bytes = Bytes(1, buffer);
            return (Parse<T>(text), bytes);
        }

        private static int CopyInto(int status, NativeMethods.Buffer held, ref byte[] buffer)
        {
            if (status < 0) throw new InvalidOperationException("native buffer call failed");
            return status == 0 ? 0 : CopyInto(held, ref buffer);
        }

        private static int CopyInto(NativeMethods.Buffer held, ref byte[] buffer)
        {
            int length = checked((int)held.Length);
            if (length == 0) return 0;
            if (held.Ptr == IntPtr.Zero) throw new FormatException("native buffer has length but no address");
            buffer ??= Array.Empty<byte>();
            if (buffer.Length < length) buffer = new byte[Math.Max(length, buffer.Length * 2)];
            Marshal.Copy(held.Ptr, buffer, 0, length);
            return length;
        }

        private static byte[] Bytes(int status, NativeMethods.Buffer held)
        {
            var bytes = Array.Empty<byte>();
            CopyInto(status, held, ref bytes);
            return bytes;
        }

        private static int[] Words(byte[] bytes)
        {
            if (bytes.Length % 4 != 0) throw new FormatException("unaligned native word stream");
            if (bytes.Length == 0) return Array.Empty<int>();
            var words = new int[bytes.Length / 4];
            for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * 4));
            return words;
        }

        private static T Parse<T>(string json) => JsonUtility.FromJson<T>(json);
        private static T[] ParseArray<T>(string json) => string.IsNullOrEmpty(json)
            ? Array.Empty<T>() : Parse<ArrayPayload<T>>("{\"items\":" + json + "}").items ?? Array.Empty<T>();
        [Serializable] private sealed class ArrayPayload<T> { public T[]? items = null; }
    }

    /// <summary>Lane B28: one of a model's attachment points (its <c>.chr</c> table): point 1 is the head the game aims at.</summary>
    [Serializable]
    public sealed class CharacterPoint
    {
        public int id, kind, element;
        public float[] offset = Array.Empty<float>();
    }

    [Serializable]
    public sealed class ClothStrandParam
    {
        public int model, strand;
        public float gravity, damping;
        public int fixedPts, totalPts, anchors, collisions, maxRods, minRods, fixRods;
    }

    [Serializable]
    public sealed class LibraryVersion
    {
        public string ffx_rust_commit = "", library_version = "";
        public uint state_api_version;
    }

#pragma warning disable CS0649 // Serialized fields populated by JsonUtility.
    [Serializable]
    internal sealed class SnapshotTiming
    {
        public long update, previous_update, timestamp_usec;
        public double age, interval;
    }

    public readonly struct SnapshotPair
    {
        public readonly long Update, PreviousUpdate, TimestampUsec;
        public readonly double Age, Interval;
        public readonly int PreviousLength, CurrentLength;
        internal SnapshotPair(SnapshotTiming t, int previousLength, int currentLength)
        {
            Update = t.update; PreviousUpdate = t.previous_update; TimestampUsec = t.timestamp_usec;
            Age = t.age; Interval = t.interval; PreviousLength = previousLength; CurrentLength = currentLength;
        }
    }

    [Serializable]
    public sealed class GameState
    {
        [SerializeField] private bool running, booted, focused, audio_running;
        [SerializeField] private string outcome = "", stopped = "", error = "";
        [SerializeField] private double audio_heard_frames;
        // lane B24: the mix's buses (music, ambience, voice, effects, movie), each as the native side reports it
        [SerializeField] private bool audio_bus_mode;
        [SerializeField] private long audio_bus_sum_checked;
        [SerializeField] private double audio_bus_sum_worst;
        [SerializeField] private bool[] audio_bus_realtime = Array.Empty<bool>(), audio_bus_idle = Array.Empty<bool>(), audio_bus_settings = Array.Empty<bool>();
        [SerializeField] private long[] audio_bus_mixed = Array.Empty<long>(), audio_bus_emitted = Array.Empty<long>(), audio_bus_worst_quiet = Array.Empty<long>(), audio_bus_dropped = Array.Empty<long>();
        [SerializeField] private double[] audio_bus_level_in = Array.Empty<double>(), audio_bus_level_out = Array.Empty<double>(), audio_bus_level_heard = Array.Empty<double>();
        [SerializeField] private double seconds, game_time, audio_queued_ms, audio_mean_queued_ms, audio_output_latency_ms, audio_latency_ms;
        [SerializeField] private double audio_stretch_rate = 1, audio_stretch_ms, audio_stretch_max_ms, audio_stretch_mean_us, audio_stretch_worst_us;
        [SerializeField] private long updates, flips, event_frame, audio_queued, audio_mean_queued, audio_underruns, audio_pulled, audio_dropped;
        [SerializeField] private long audio_stretch_in, audio_stretch_out, audio_stretch_blocks, audio_stretch_held, audio_stretch_switches, audio_clock_ms;
        [SerializeField] private bool audio_stretch_enabled = true;
        [SerializeField] private long[] audio_underrun_ms = Array.Empty<long>(), audio_underrun_updates = Array.Empty<long>();
        [SerializeField] private long[] audio_underrun_had = Array.Empty<long>(), audio_underrun_asked = Array.Empty<long>(), audio_underrun_since_push_us = Array.Empty<long>();
        [SerializeField] private long[] snapshot_updates = Array.Empty<long>(), snapshot_ticks = Array.Empty<long>();
        [SerializeField] private long movie_slips;
        [SerializeField] private long movie_undecoded_packets;
        [SerializeField] private double movie_gap_frames;
        [SerializeField] private long movie_short_reads;
        [SerializeField] private long movie_undecoded_frames;
        [SerializeField] private long[] audio_stretch_start_ms = Array.Empty<long>(), audio_stretch_start_updates = Array.Empty<long>(), audio_stretch_start_queued = Array.Empty<long>();
        [SerializeField] private double audio_stretch_switch_step, audio_stretch_join_step, audio_stretch_gap_ms, audio_stretch_worst_gap_ms;
        [SerializeField] private int map, previous_map, entrance, story;
        [SerializeField] private int[] keys = Array.Empty<int>();
        [SerializeField] private string[] message_boxes = Array.Empty<string>();
        public bool Running => running;
        public bool Booted => booted;
        public string Outcome => outcome;
        public string Error => error;
        public string Stopped => stopped;
        public double Seconds => seconds;
        public long Updates => updates;
        public long Flips => flips;
        public double GameTime => game_time;
        public int Map => map;
        public int PreviousMap => previous_map;
        public int Entrance => entrance;
        public int Story => story;
        public long EventFrame => event_frame;
        public bool Focused => focused;
        public int[] Keys => keys;
        public string[] MessageBoxes => message_boxes;
        public bool AudioRunning => audio_running;
        public long AudioQueued => audio_queued;
        public long AudioMeanQueued => audio_mean_queued;
        public long AudioUnderruns => audio_underruns;
        public double AudioQueuedMs => audio_queued_ms;
        public double AudioMeanQueuedMs => audio_mean_queued_ms;
        public double AudioOutputLatencyMs => audio_output_latency_ms;
        public double AudioLatencyMs => audio_latency_ms;
        public long AudioPulled => audio_pulled;
        public long AudioDropped => audio_dropped;
        /// <summary>The rate the game's mix was last time-stretched at (1: bypassed, at the game's 1×), its mean delay on
        /// the sound in ms (0 bypassed) and its bound, and the mixed frames that went in and played frames that came
        /// out since the start.</summary>
        public double AudioStretchRate => audio_stretch_rate;
        public double AudioStretchMs => audio_stretch_ms;
        public double AudioStretchMaxMs => audio_stretch_max_ms;
        public long AudioStretchIn => audio_stretch_in;
        public long AudioStretchOut => audio_stretch_out;
        /// <summary>Mixed frames the stretch holds now, not yet queued.</summary>
        public long AudioStretchHeld => audio_stretch_held;
        /// <summary>The mixed frames heard so far (played back, mapped onto the mix through the stretch's pushes).</summary>
        public double AudioHeardFrames => audio_heard_frames;
        /// <summary>The stretch's switches on and off, and the largest step across a join where it switched and across
        /// any other join (second difference over the block's mean; a click shows as a switch step well above the
        /// join step).</summary>
        public long AudioStretchSwitches => audio_stretch_switches;
        public bool AudioStretchEnabled => audio_stretch_enabled;
        /// <summary>The first underruns' times (ms on <see cref="AudioClockMs"/>'s clock) and game updates.</summary>
        public long[] AudioUnderrunMs => audio_underrun_ms;
        public long[] AudioUnderrunUpdates => audio_underrun_updates;
        /// <summary>What the first underruns found: frames queued, frames asked, and microseconds since the last push
        /// (<see cref="long.MaxValue"/>: none yet).</summary>
        public long[] AudioUnderrunHad => audio_underrun_had;
        public long[] AudioUnderrunAsked => audio_underrun_asked;
        public long[] AudioUnderrunSincePushUs => audio_underrun_since_push_us;
        /// <summary>The last snapshots' update numbers and the game's ticks (30 a second at 1×) when each came: a
        /// snapshot's update counts host frames, which run one or more ticks each.</summary>
        /// <summary>The last block came one bus at a time (B24), and each bus's state, in bus order (music, ambience,
        /// voice, effects, movie): real time now, idle, frames mixed and put out, the most blocks it went silent with sound
        /// in, frames dropped, the RMS of its last block in and out; and the settings (buses on, music and ambience in
        /// real time).</summary>
        public bool AudioBusMode => audio_bus_mode;
        /// <summary>The 1× blocks checked against the sum of their buses, and the largest difference (B24).</summary>
        public long AudioBusSumChecked => audio_bus_sum_checked;
        public double AudioBusSumWorst => audio_bus_sum_worst;
        public bool[] AudioBusRealtime => audio_bus_realtime;
        public bool[] AudioBusIdle => audio_bus_idle;
        public bool[] AudioBusSettings => audio_bus_settings;
        public long[] AudioBusMixed => audio_bus_mixed;
        public long[] AudioBusEmitted => audio_bus_emitted;
        public long[] AudioBusWorstQuiet => audio_bus_worst_quiet;
        public long[] AudioBusDropped => audio_bus_dropped;
        public double[] AudioBusLevelIn => audio_bus_level_in;
        public double[] AudioBusLevelOut => audio_bus_level_out;
        /// <summary>Lane B470: each bus's RMS at FFXU's mix output, after the player's levels and pauses (<see cref="AudioBusLevelOut"/> is before them).</summary>
        public double[] AudioBusLevelHeard => audio_bus_level_heard;
        public long[] SnapshotUpdates => snapshot_updates;
        public long[] SnapshotTicks => snapshot_ticks;
        /// <summary>The manager movie's sound reads that came more than a chunk late: its voice ran dry or was paused.</summary>
        public long MovieSlips => movie_slips;
        /// <summary>The full-screen movie's packets the game passed over undecoded, and the frames it took from them
        /// (B18 slice 3; 0 with --game-movie-decode).</summary>
        public long MovieUndecodedPackets => movie_undecoded_packets;
        public long MovieUndecodedFrames => movie_undecoded_frames;
        /// <summary>Silence the movie's reader left in its stream after its sound began: frames, and reads that came short.</summary>
        public double MovieGapFrames => movie_gap_frames;
        public long MovieShortReads => movie_short_reads;
        /// <summary>The stretch's first starts: times (ms on <see cref="AudioClockMs"/>'s clock), game updates, and frames
        /// queued after the starting push.</summary>
        public long[] AudioStretchStartMs => audio_stretch_start_ms;
        public long[] AudioStretchStartUpdates => audio_stretch_start_updates;
        public long[] AudioStretchStartQueued => audio_stretch_start_queued;
        public long AudioClockMs => audio_clock_ms;
        /// <summary>The game's clock less the sound's while the stretch runs, now and at most (two seconds after each
        /// start), in wall milliseconds; 0 at 1×.</summary>
        public double AudioStretchGapMs => audio_stretch_gap_ms;
        public double AudioStretchWorstGapMs => audio_stretch_worst_gap_ms;
        public double AudioStretchSwitchStep => audio_stretch_switch_step;
        public double AudioStretchJoinStep => audio_stretch_join_step;
        /// <summary>Blocks stretched since the start, and the mean and longest time one took on the mixer's thread
        /// (µs; a 1,600-frame block is 33,333 µs of sound).</summary>
        public long AudioStretchBlocks => audio_stretch_blocks;
        public double AudioStretchMeanUs => audio_stretch_mean_us;
        public double AudioStretchWorstUs => audio_stretch_worst_us;
    }
#pragma warning restore CS0649
}
