using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MouseEvent
    {
        public const int Motion = 0, Button = 1, Wheel = 2;
        public const int Left = 1, Right = 2, Middle = 3, X1 = 4, X2 = 5;
        public int Kind, ButtonId, Dx, Dy, X, Y, Pressed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PadState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PadVibration
    {
        public ushort LowFrequency, HighFrequency;
    }

    /// <summary>Lane B433 (frame-telemetry): one completed native <c>PApplication::frame</c> (80 bytes, exact C layout).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct HostTelemetryRow
    {
        public const uint FlagSpeedUpRefused = 1u << 0;
        public const uint FlagPaused = 1u << 1;

        public ulong Seq;
        public ulong WallNs;
        public ulong FrameNs;
        public ulong AnimateNs;
        public ulong UpdateNs;
        public ulong RenderNs;
        public ulong FlipNs;
        public ulong SleepNs;
        public uint Ticks;
        public uint SpeedMilli;
        public ushort SpeedUpYes;
        public ushort SpeedUpNo;
        public uint Flags;
    }

    // ABI v2, native/include/ffx_unity.h and its area headers.
    internal static class NativeMethods
    {
        internal const string Library = "ffx_unity_core";

        [StructLayout(LayoutKind.Sequential)]
        internal struct Buffer { public IntPtr Ptr; public uint Length; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Vec2i { public int X, Y; public Vec2i(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeRect { public double X, Y, Width, Height; }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern uint ffxu_abi_version();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_version([Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern IntPtr ffxu_start([MarshalAs(UnmanagedType.LPUTF8Str)] string game_dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string documents, [Out] byte[] error, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_stop(IntPtr g, double timeout);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_enable_atel_stall_check();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_input_trace_drain([Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_host_memory(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_host_cost(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_telemetry_set_enabled(IntPtr g, int enabled);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_telemetry_is_enabled(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_telemetry_read(IntPtr g, [Out] HostTelemetryRow[] outRows, uint maxRows, ulong afterSeq);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_is_running(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_last_error(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_timing(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_snapshots(IntPtr g, out Buffer prev, out Buffer curr, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_snapshots_held(IntPtr g, out Buffer prev, out Buffer curr, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_snapshot_update(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_snapshot_tick(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_effect_draws(IntPtr g, long update, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_effect_draws_held(IntPtr g, long update, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_effect_draws_with_topology_held(IntPtr g, long update, out Buffer result, out Buffer topology);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_effect_draws_address(IntPtr g, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_effect_draw_owners(IntPtr g, long update, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_cloth_held(IntPtr g, long update, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_cloth_address(IntPtr g, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_battle(IntPtr g, long field, long group, long formation);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_battle_party(IntPtr g, [In] byte[] party, uint len);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_selfcheck_full_gauge(IntPtr g, uint actor);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_selfcheck_give_firestrike(IntPtr g, [In] byte[] chrs, uint len);

#if !FFXU_RELEASE || UNITY_EDITOR
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_enable_dev_battle_win();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_battle_win(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_battle_lose(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_enable_dev_eval();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern uint ffxu_eval_base(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_eval_read(IntPtr g, uint addr, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_eval_write(IntPtr g, uint addr, [In] byte[] data, uint len);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_eval_write_result(IntPtr g, [Out] byte[] buf, uint cap);
#endif

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_devsave(IntPtr g, long n);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_map_jump(IntPtr g, int map, int entrance);

        /// <summary>Lane B66: cheap pre-check for ffxu_request_map_jump (0 when allowed, else refusal text length).</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_map_jump_check(IntPtr g, int map, int entrance, [Out] byte[] buf, uint cap);

        /// <summary>Lane B137: static native map-jump refusal table as JSON {"map":"reason",...}.</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_map_jump_refused_rooms([Out] byte[] buf, uint cap);

        /// <summary>Lane B137: live g_SaveData fields for the room graph (visited/story/airship) as JSON.</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_room_graph_save_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_results(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_set_speed(IntPtr g, double speed);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_speed(IntPtr g);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_speed_running(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_menu_repeat_speed(int preset);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_audio_heard_behind(out double rate);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_movie_heard(out double rate);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_set_paused(int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_set_paused_buses(uint mask);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_set_stretch(int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_set_buses(int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_set_realtime(int bus, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_bus_dump([MarshalAs(UnmanagedType.LPUTF8Str)] string dir, double seconds);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_paused(IntPtr g, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_is_paused(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_step(IntPtr g, uint updates);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_fast(IntPtr g, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_scan_input(IntPtr g, long scan, int down);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_mouse_input(IntPtr g, in MouseEvent @event);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_mouse_exited(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_window(IntPtr g, in Vec2i size, in Vec2i screen, in Vec2i origin);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_focus(IntPtr g, int focused);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_hidden(IntPtr g, int on);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_hidden_restore_ready(IntPtr g);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_hidden_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_poll_pads(IntPtr g, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_pad_state(IntPtr g, int index, in PadState state);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_pad_removed(IntPtr g, int index);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_pad_vibration(IntPtr g, int index, out PadVibration vibration);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_pull(IntPtr g, [Out] float[] dst, int frames);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_open(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string game_dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string cache);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_request(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_finished(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_map_exits(IntPtr g, long map, [Out] byte[] buf, uint cap);

        /// <summary>Lane B64: every catalogue field map's script exits in one pass as JSON.</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_all_map_exits(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_encounter_maps(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_decode_text(IntPtr g, [In] byte[] text, uint len, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_kernel_name(IntPtr g, long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_kernel_help(IntPtr g, long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_texture(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, long face, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_runtime_texture(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_texture_request(IntPtr g, long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, long face);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_textures_finished(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_texture_finished_pixels(IntPtr g, uint slot, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_texture_now(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, long face, out Buffer pixels, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_map_catalogue(IntPtr g, [In] IntPtr[] languages, uint count, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_characters(IntPtr g, [In] IntPtr[] languages, uint count, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_character_skeleton(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        /// <summary>Lane B28: a model's attachment points as JSON (point 1: the head, on its bone).</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_character_points(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        /// <summary>Lane B208: a model's per-strand PS2 cloth parameters as JSON.</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_cloth_params(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_dev_saves(IntPtr g, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_sounds(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_list(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string needle, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_sound_pcm(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string bank, long sample, out Buffer pcm, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_texture_uses(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string level, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_map_game_data(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string level, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_texture_is_cube(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_classic_effect_switches(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string effect, [In] IntPtr[] names, uint count, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_grid_node_name(IntPtr g, long kind, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_place_name(IntPtr g, long index, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_weapon_name(IntPtr g, long record, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_weapon_model(IntPtr g, long record);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_item_icon(IntPtr g, long id);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_message_text(IntPtr g, uint update, uint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_localized_text(IntPtr g, uint index, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, uint encoding, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_loc_text(IntPtr g, long index, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_loc_text_utf8(IntPtr g, long index, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_events(IntPtr g, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_audio_replaced(IntPtr g, long kind, [In] int[] ids, uint count);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_seen(IntPtr g, long kind, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_movie_events(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_movie_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_request_movie_skip(IntPtr g, uint player, uint seq);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_import_movie([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_import_movie_watched(ulong ask, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_movie_read(ulong ask, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_movie_read_cancel(ulong ask);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern double ffxu_audio_mix_level(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_audio_holds(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_movie_muted(IntPtr g, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_parameters_enabled(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_set_audio_volume(IntPtr g, int kind, int level);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_parameters_request(IntPtr g, int action);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_parameters_result(IntPtr g, long ticket);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_pc_menu_close(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_set_native_opening(IntPtr g, int on);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_opening_state(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern void ffxu_opening_finish(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_movies(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_flash_calls_pending(IntPtr g);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_calls(IntPtr g, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_info(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_symbols(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, [Out] byte[] buf, uint cap);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_render(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, long id, long frame, double x, double y, long width, long height, double scale, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_bounds(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, long id, long frame, out NativeRect result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_flash_class(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern long ffxu_flash_label(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_alphas(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, long depth, out Buffer result);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        internal static extern int ffxu_flash_bitmap(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string movie, long id, out Buffer pixels, [Out] byte[] buf, uint cap);
    }
}
