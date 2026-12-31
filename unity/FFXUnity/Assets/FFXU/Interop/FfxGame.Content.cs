// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/FfxGame.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: C ABI payloads and owned results.
#nullable enable
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using FFXU.Api;
using UnityEngine;
using static FFXU.Interop.NativeMethods;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        public bool ClassicOpen(string gameDir, string cacheDir) => ffxu_classic_open(_game, gameDir, cacheDir) != 0;
        public bool ClassicRequest(string kind, string name) => ffxu_classic_request(_game, kind, name) != 0;
        public ClassicResult[] ClassicFinished() => ParseArray<ClassicResult>(ReadText((b, n) => ffxu_classic_finished(_game, b, n)));
        public string DecodeText(byte[] text, string language) => ReadText((b, n) => ffxu_decode_text(_game, text, (uint)text.Length, language, b, n));
        public string KernelName(int id, string language) => ReadText((b, n) => ffxu_kernel_name(_game, id, language, b, n));
        private static bool _kernelHelpMissing;
        /// <summary>Lane B151: a kernel record's help description (NAME_HELP string index 2) in <paramref name="language"/>.</summary>
        public string KernelHelp(int id, string language)
        {
            if (_kernelHelpMissing) return "";
            try { return ReadText((b, n) => ffxu_kernel_help(_game, id, language, b, n)); }
            catch (EntryPointNotFoundException) { _kernelHelpMissing = true; return ""; }
        }
        public static long GearRecord(GearSpoil g) => g.Used ? g.NameId | (long)g.Character << 16 | (g.Kana ? 1L : 0L) << 24 : -1;
        public string WeaponName(long record, string language) => ReadText((b, n) => ffxu_weapon_name(_game, record, language, b, n));
        /// <summary>Lane B107: a piece of gear's 3D model id (0x4000 | n, weapon or armour) from <c>w_name.bin</c>; 0 if unavailable.</summary>
        public int WeaponModel(long record)
        {
            if (record < 0) return 0;
            try { return ffxu_weapon_model(_game, record); }
            catch (EntryPointNotFoundException) { return 0; }
        }
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_motion_clip([MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint motion, out NativeMethods.Buffer bytes);
        private static bool _motionClipMissing;
        /// <summary>
        /// Lane B145: the clip motion <paramref name="motion"/> (its number, such as <c>0x109e</c>) of character
        /// <paramref name="name"/> starts with, in <c>ReserveIdle.Clip.Parse</c>'s layout; empty if the
        /// archive is closed, the motion missing, or the library older. Static: it needs only the open archive.
        /// </summary>
        public static byte[] ClassicMotionClip(string name, int motion)
        {
            if (_motionClipMissing || motion < 0 || string.IsNullOrEmpty(name)) return Array.Empty<byte>();
            try { return Bytes(ffxu_classic_motion_clip(name, (uint)motion, out var bytes), bytes); }
            catch (EntryPointNotFoundException) { _motionClipMissing = true; return Array.Empty<byte>(); }
        }
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_motion_clip_for([MarshalAs(UnmanagedType.LPUTF8Str)] string model,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string owner, uint motion, out NativeMethods.Buffer bytes);
        private static bool _motionClipForMissing;
        /// <summary>
        /// <see cref="ClassicMotionClip"/> of <paramref name="owner"/> for the bones of <paramref name="model"/>, which borrows
        /// its motions (<c>n175</c> those of <c>k004</c>): a pose for each bone of the model in its own order, as its
        /// <c>.chr</c> says which channel moves which. Empty also when the model borrows nothing of the owner's, and with an
        /// older library: the owner's own order would twist a model that numbers its bones otherwise.
        /// </summary>
        public static byte[] ClassicMotionClipFor(string model, string owner, int motion)
        {
            if (_motionClipForMissing || motion < 0 || string.IsNullOrEmpty(model) || string.IsNullOrEmpty(owner)) return Array.Empty<byte>();
            try { return Bytes(ffxu_classic_motion_clip_for(model, owner, (uint)motion, out var bytes), bytes); }
            catch (EntryPointNotFoundException) { _motionClipForMissing = true; return Array.Empty<byte>(); }
        }
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_has_x2_archive();
        private static bool _hasX2ArchiveMissing;
        /// <summary>
        /// Lane B302: true when sibling <c>data/FFX2_Data.vbf</c> is present beside <c>FFX_Data.vbf</c> (and not hidden
        /// by <c>FFXU_DISABLE_X2_ARCHIVE</c>); false when closed, missing, or running an older library.
        /// </summary>
        public static bool ClassicHasX2Archive()
        {
            if (_hasX2ArchiveMissing) return false;
            try { return ffxu_classic_has_x2_archive() != 0; }
            catch (EntryPointNotFoundException) { _hasX2ArchiveMissing = true; return false; }
        }
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_battle_idle([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        private static bool _battleIdleMissing;
        /// <summary>
        /// Lane B252: model <paramref name="name"/>'s battle idle motion number (<c>c001</c> 0x109e, <c>s002</c>
        /// 0x1001) from its <c>.chr</c>; -1 when the archive is closed, the model names none, or the library is older.
        /// </summary>
        public static int ClassicBattleIdle(string name)
        {
            if (_battleIdleMissing || string.IsNullOrEmpty(name)) return -1;
            try { return ffxu_classic_battle_idle(name); }
            catch (EntryPointNotFoundException) { _battleIdleMissing = true; return -1; }
        }
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_classic_model_bases([MarshalAs(UnmanagedType.LPUTF8Str)] string name, ushort[] output, int cap);
        private static bool _modelBasesMissing;
        /// <summary>
        /// Lane B252: model <paramref name="name"/>'s base element per model (the element a rigid part's vertices are in:
        /// <c>w002</c> gives 2, 3) from its <c>.chr</c>; empty when the archive is closed, the model unknown, or the
        /// library older. Static: it needs only the open archive.
        /// </summary>
        public static ushort[] ClassicModelBases(string name)
        {
            if (_modelBasesMissing || string.IsNullOrEmpty(name)) return Array.Empty<ushort>();
            try
            {
                var buf = new ushort[16];
                int n = ffxu_classic_model_bases(name, buf, buf.Length);
                if (n <= 0) return Array.Empty<ushort>();
                if (n > buf.Length) { buf = new ushort[n]; n = ffxu_classic_model_bases(name, buf, buf.Length); }
                if (n <= 0 || n > buf.Length) return Array.Empty<ushort>();
                if (n < buf.Length) Array.Resize(ref buf, n);
                return buf;
            }
            catch (EntryPointNotFoundException) { _modelBasesMissing = true; return Array.Empty<ushort>(); }
        }
        private static bool _itemIconMissing;
        /// <summary>Lane B121: an item's 2D menu icon index (sheet 0x3dc0) from <c>item.bin</c> byte +0x14; -1 if unavailable or not an item.</summary>
        public int ItemIcon(int id)
        {
            if (_itemIconMissing || (id >> 12) != 2) return -1;
            try { return ffxu_item_icon(_game, id); }
            catch (EntryPointNotFoundException) { _itemIconMissing = true; return -1; }
        }
        public string LocText(int index, string language) => ReadText((b, n) => ffxu_loc_text(_game, index, language, b, n));
        public string LocTextUtf8(int index, string language) => ReadText((b, n) => ffxu_loc_text_utf8(_game, index, language, b, n));
        public string LocalizedText(uint index, string language, bool flash) =>
            ReadText((b, n) => ffxu_localized_text(_game, index, language, flash ? 1u : 0u, b, n));
        public string? MessageText(uint update, uint window, string language)
        {
            bool available = false;
            string text = ReadText((b, n) =>
            {
                int length = ffxu_message_text(_game, update, window, language, b, n);
                available = length >= 0;
                return Math.Max(0, length);
            });
            return available ? text : null;
        }
        public string FlashText(int index, string language) => FlashLines(index, language).Replace('\n', ' ');
        public string FlashLines(int index, string language) => string.Join("\n", LocalizedText((uint)index, language, true).Replace("\n", "@el@").Split("@el@").Select(s => s.Trim()));
        public string GridNodeName(int kind, string language) => ReadText((b, n) => ffxu_grid_node_name(_game, kind, language, b, n));
        public string PlaceName(int index, string language) => ReadText((b, n) => ffxu_place_name(_game, index, language, b, n));
        public byte[] ClassicTexture(string path, int face) => Bytes(ffxu_classic_texture(_game, path, face, out var b), b);
        public byte[] RuntimeTexture(string name) => Bytes(ffxu_runtime_texture(_game, name, out var b), b);
        public bool TextureRequest(long id, string kind, string name, int face) => ffxu_texture_request(_game, id, kind, name, face) != 0;
        public TextureResult[] TexturesFinished()
        {
            var results = ParseArray<TextureResult>(ReadText((b, n) => ffxu_textures_finished(_game, b, n)));
            foreach (var r in results)
                if (r.found) r.Pixels = Bytes(ffxu_texture_finished_pixels(_game, r.rgba_slot, out var b), b);
            return results;
        }
        public TextureResult TextureNow(string kind, string name, int face)
        {
            var (result, bytes) = ReadBinaryText<TextureResult>((out NativeMethods.Buffer p, byte[] b, uint n) =>
                ffxu_texture_now(_game, kind, name, face, out p, b, n));
            result.Pixels = bytes;
            return result;
        }
        public (string Level, int[] Maps, string[] Levels)? MapExits(int map)
        {
            var r = Parse<MapExitResult>(ReadText((b, n) => ffxu_map_exits(_game, map, b, n)));
            return r.ready ? (r.level, r.maps, r.levels) : null;
        }
        /// <summary>Lane B64: every catalogue room's script exits in one pass (null on an older native library).</summary>
        public string? ClassicAllMapExits()
        {
            try { return ReadText((b, n) => ffxu_classic_all_map_exits(_game, b, n)); }
            catch (EntryPointNotFoundException) { return null; }
        }
        public (int Map, (int Map, int Rate, string Level)[] Groups)? EncounterMaps()
        {
            var r = Parse<EncounterResult>(ReadText((b, n) => ffxu_encounter_maps(_game, b, n)));
            return r.ready ? (r.map, Array.ConvertAll(r.groups, g => (g.map, g.rate, g.level))) : null;
        }
        // The catalogue APIs intentionally keep gd-ffx's JSON output for their view-specific consumers.
        public string ClassicMapCatalogue(params string[] languages) => WithUtf8List(languages, p => ReadText((b, n) => ffxu_classic_map_catalogue(_game, p, (uint)p.Length, b, n)));
        public string ClassicCharacters(params string[] languages) => WithUtf8List(languages, p => ReadText((b, n) => ffxu_classic_characters(_game, p, (uint)p.Length, b, n)));
        public string ClassicCharacterSkeleton(string name) => ReadText((b, n) => ffxu_classic_character_skeleton(_game, name, b, n));
        /// <summary>Lane B28: model <paramref name="name"/>'s attachment points (empty without the archive or an older library).</summary>
        public CharacterPoint[] ClassicCharacterPoints(string name)
        {
            try { return ParseArray<CharacterPoint>(ReadText((b, n) => ffxu_classic_character_points(_game, name, b, n))); }
            catch (EntryPointNotFoundException) { return Array.Empty<CharacterPoint>(); }
        }
        /// <summary>Lane B208: model <paramref name="name"/>'s per-strand PS2 cloth parameters (empty without the archive or an older library).</summary>
        public ClothStrandParam[] ClassicClothParams(string name)
        {
            try { return ParseArray<ClothStrandParam>(ReadText((b, n) => ffxu_classic_cloth_params(_game, name, b, n))); }
            catch (EntryPointNotFoundException) { return Array.Empty<ClothStrandParam>(); }
        }
        public string ClassicTextureUses(string level) => ReadText((b, n) => ffxu_classic_texture_uses(_game, level, b, n));
        public string ClassicMapGameData(string level) => ReadText((b, n) => ffxu_classic_map_game_data(_game, level, b, n));
        public string[] ClassicEffectSwitches(string effect, string[] names) => WithUtf8List(names, p => ParseArray<string>(ReadText((b, n) => ffxu_classic_effect_switches(_game, effect, p, (uint)p.Length, b, n))));
        public bool ClassicTextureIsCube(string path) => ffxu_classic_texture_is_cube(_game, path) != 0;
        public string[] ClassicList(string needle) => ParseArray<string>(ReadText((b, n) => ffxu_classic_list(_game, needle, b, n)));
        public (int Save, int Map, int Entrance, int Scenario)[] ClassicDevSaves()
        {
            var words = Words(Bytes(ffxu_classic_dev_saves(_game, out var b), b));
            if (words.Length % 4 != 0) throw new FormatException("invalid developer save table");
            var results = new (int, int, int, int)[words.Length / 4];
            for (int i = 0; i < results.Length; i++) results[i] = (words[4 * i], words[4 * i + 1], words[4 * i + 2], words[4 * i + 3]);
            return results;
        }
        public ClassicSoundResult[] ClassicSounds(string kind, string language) => ParseArray<ClassicSoundResult>(ReadText((b, n) => ffxu_classic_sounds(_game, kind, language, b, n)));
        public (SoundInfo Metadata, byte[] Pcm) ClassicSound(string bank, int sample) =>
            ReadBinaryText<SoundInfo>((out NativeMethods.Buffer p, byte[] b, uint n) => ffxu_classic_sound_pcm(_game, bank, sample, out p, b, n));
        public int[] AudioEvents() => Words(Bytes(ffxu_audio_events(_game, out var b), b));
        public void SetAudioReplaced(int kind, int[] ids) => ffxu_set_audio_replaced(_game, kind, ids, (uint)ids.Length);
        public int[] AudioSeen(int kind) => Words(Bytes(ffxu_audio_seen(_game, kind, out var b), b));
        public MovieEvent[] MovieEvents()
        {
            var pool = System.Buffers.ArrayPool<byte>.Shared;
            var buffer = pool.Rent(1024);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = ffxu_movie_events(_game, buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native text call failed"));
                    if (length < buffer.Length)
                    {
                        if (length == 0 || (length == 2 && buffer[0] == (byte)'[' && buffer[1] == (byte)']'))
                            return Array.Empty<MovieEvent>();
                        return ParseArray<MovieEvent>(System.Text.Encoding.UTF8.GetString(buffer, 0, length));
                    }
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }
        /// <summary>Asks for the skip of the manager's movie (its player and open <c>seq</c>, from
        /// <see cref="MovieEvent"/>); a request never applies to a later movie on the same player.</summary>
        public bool RequestMovieSkip(uint player, uint seq) => ffxu_request_movie_skip(_game, player, seq) != 0;
        /// <summary>Extracts a stock movie to the classic cache on a worker; the task faults with the native
        /// reason (library not open, invalid name, not in the archive, cache not writable, or timed out waiting for
        /// another read). Never two reads of one file at a time (lane B229): a read of a file another read is still
        /// copying waits up to 30 s (lane B234) for that one to end.</summary>
        public System.Threading.Tasks.Task<string> ImportMovie(string name) => System.Threading.Tasks.Task.Run(
            () => ImportMovieNow(name));
        /// <summary><see cref="ImportMovie"/>'s work on the calling thread (lane B223: the movie view times the wait for
        /// a worker apart from the read).</summary>
        public string ImportMovieNow(string name) => ReadText((b, n) => ffxu_import_movie(name, b, n));
        private byte[]? _movieReadBuffer;
        private long _movieAsks;
        /// <summary>A number for the next watched stock movie read (<see cref="ImportMovieWatched"/>), never 0 and never one
        /// this game used (lane B226): the read is asked after and told to end by it.</summary>
        public ulong NextMovieAsk() => unchecked((ulong)System.Threading.Interlocked.Increment(ref _movieAsks));
        /// <summary><see cref="ImportMovieNow"/> as a read the caller watches by <paramref name="ask"/>, a number of
        /// <see cref="NextMovieAsk"/> (lane B226): <see cref="MovieRead"/> tells how far it is while it goes on, and
        /// <see cref="CancelMovieRead"/> ends it. A second watched ask for a movie another read, watched or not, is still
        /// copying fails at once ("already being read"): never two reads of one file at a time. Faults as <see cref="ImportMovieNow"/> does, and
        /// with "cancelled" for a read that was told to end.</summary>
        public string ImportMovieWatched(ulong ask, string name) =>
            ReadText((b, n) => ffxu_import_movie_watched(ask, name, b, n));
        /// <summary>How far the watched stock movie read <paramref name="ask"/> has got (lane B226): its bytes read and of
        /// how many, whether it is going on, how many stock movie reads are going on and the most there have been at once.
        /// An ask that was not made, or whose read has ended, is not going on. Nothing is allocated; the main thread only
        /// (the read itself runs on another thread).</summary>
        public MovieReadProgress MovieRead(ulong ask)
        {
            var buffer = _movieReadBuffer ??= new byte[96];
            buffer[0] = 0;
            int length = ask != 0 ? ffxu_movie_read(ask, buffer, (uint)buffer.Length) : 0;
            return length > 0 && length < buffer.Length
                ? MovieReadProgress.Parse(buffer, length)
                : default;
        }
        /// <summary>Tells the watched stock movie read <paramref name="ask"/> to end at its next block (that
        /// <see cref="ImportMovieWatched"/> then fails): false when it is not going on, so an old number ends nothing.</summary>
        public bool CancelMovieRead(ulong ask) => ask != 0 && ffxu_movie_read_cancel(ask) != 0;
        public MoviePlayback MovieState() => Parse<MoviePlayback>(ReadText((b, n) => ffxu_movie_state(_game, b, n)));
        public double AudioMixLevel() => ffxu_audio_mix_level(_game);
        public AudioHoldState AudioHolds() => Parse<AudioHoldState>(ReadText((b, n) => ffxu_audio_holds(_game, b, n)));
        public void SetMovieMuted(bool on) => ffxu_set_movie_muted(_game, Bit(on));
        public bool ParametersEnabled => ffxu_parameters_enabled(_game) != 0;
        public long RequestParameters(int action) => ffxu_parameters_request(_game, action);
        public long ParametersResult(long ticket) => ffxu_parameters_result(_game, ticket);
        public void CloseUnexpectedPcMenu() => ffxu_pc_menu_close(_game);
        /// <summary>The player's own level (0..100) for one volume, applied at the next native update through the
        /// game's settings commands; replacement holds stay on top. False for a kind or level out of range.</summary>
        public bool SetAudioVolume(AudioVolume kind, int level) => ffxu_set_audio_volume(_game, (int)kind, level) != 0;
        public void SetNativeOpening(bool on) => ffxu_set_native_opening(_game, Bit(on));
        public (bool Waiting, bool FinishSent, bool Ended, bool TimedOut) OpeningState()
        {
            var r = Parse<OpeningStatus>(ReadText((b, n) => ffxu_opening_state(_game, b, n)));
            return (r.waiting, r.finish_sent, r.ended, r.timed_out);
        }
        public void OpeningFinish() => ffxu_opening_finish(_game);
        private byte[] _flashMoviesRaw = Array.Empty<byte>();
        private int _flashMoviesRawLen = -1;
        private (string Name, int Seq, long Draws)[] _flashMoviesCache = Array.Empty<(string, int, long)>();

        private static readonly byte[] KFlashSeqKey = System.Text.Encoding.ASCII.GetBytes("seq");
        private static readonly byte[] KFlashNameKey = System.Text.Encoding.ASCII.GetBytes("name");
        private static readonly byte[] KChocoboSwf = System.Text.Encoding.ASCII.GetBytes("chocobo.swf");

        /// <summary>
        /// Scans active Flash movies for the highest sequence id and whether <c>chocobo.swf</c> appeared with
        /// <c>seq &gt; afterSeq</c>, without allocating strings or JSON objects per poll.
        /// </summary>
        public int PollFlashMovies(int afterSeq, out int chocoboSeq)
        {
            chocoboSeq = 0;
            var pool = System.Buffers.ArrayPool<byte>.Shared;
            var buffer = pool.Rent(1024);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = ffxu_flash_movies(_game, buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native text call failed"));
                    if (length < buffer.Length)
                        return ParseFlashMovies(buffer.AsSpan(0, length), afterSeq, out chocoboSeq);
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }

        public static int ParseFlashMovies(ReadOnlySpan<byte> span, int afterSeq, out int chocoboSeq)
        {
            chocoboSeq = 0;
            int newest = afterSeq;
            int pos = 0;
            while (pos < span.Length)
            {
                int objStart = NextUnquotedByte(span, pos, (byte)'{');
                if (objStart < 0) break;
                int objEnd = FindMatchingBrace(span, objStart);
                if (objEnd < 0) break;
                pos = objEnd + 1;

                bool hasSeq = false;
                int seq = 0;
                bool isChocobo = false;
                int p = objStart + 1;
                while (p < objEnd)
                {
                    while (p < objEnd && (IsJsonSpace(span[p]) || span[p] == (byte)',')) p++;
                    if (p >= objEnd) break;
                    if (span[p] != (byte)'"') break;
                    if (!ReadJsonString(span, objEnd, ref p, out var key)) break;
                    while (p < objEnd && IsJsonSpace(span[p])) p++;
                    if (p >= objEnd || span[p] != (byte)':') break;
                    p++;
                    while (p < objEnd && IsJsonSpace(span[p])) p++;
                    if (p >= objEnd) break;

                    if (key.SequenceEqual(KFlashSeqKey))
                    {
                        var tail = span.Slice(p, objEnd - p);
                        if (System.Buffers.Text.Utf8Parser.TryParse(tail, out int parsedSeq, out int consumed)
                            && consumed > 0
                            && (p + consumed == objEnd || IsJsonValueEnd(span[p + consumed])))
                        {
                            hasSeq = true;
                            seq = parsedSeq;
                            p += consumed;
                            continue;
                        }
                        break;
                    }
                    if (key.SequenceEqual(KFlashNameKey))
                    {
                        if (!ReadJsonString(span, objEnd, ref p, out var name)) break;
                        isChocobo = name.SequenceEqual(KChocoboSwf);
                        continue;
                    }
                    if (!SkipJsonValue(span, objEnd, ref p)) break;
                }
                if (hasSeq)
                {
                    if (seq > newest) newest = seq;
                    if (seq > afterSeq && isChocobo) chocoboSeq = seq;
                }
            }
            return newest;
        }

        private static int NextUnquotedByte(ReadOnlySpan<byte> span, int pos, byte target)
        {
            bool inStr = false;
            for (int i = pos; i < span.Length; i++)
            {
                byte b = span[i];
                if (inStr)
                {
                    if (b == (byte)'\\') { i++; continue; }
                    if (b == (byte)'"') inStr = false;
                }
                else
                {
                    if (b == (byte)'"') inStr = true;
                    else if (b == target) return i;
                }
            }
            return -1;
        }

        private static int FindMatchingBrace(ReadOnlySpan<byte> span, int openIndex)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = openIndex; i < span.Length; i++)
            {
                byte b = span[i];
                if (inStr)
                {
                    if (b == (byte)'\\') { i++; continue; }
                    if (b == (byte)'"') inStr = false;
                }
                else
                {
                    if (b == (byte)'"') inStr = true;
                    else if (b == (byte)'{') depth++;
                    else if (b == (byte)'}') { if (--depth == 0) return i; }
                }
            }
            return -1;
        }

        private static bool ReadJsonString(ReadOnlySpan<byte> span, int limit, ref int pos, out ReadOnlySpan<byte> content)
        {
            content = default;
            if (pos >= limit || span[pos] != (byte)'"') return false;
            int start = ++pos;
            while (pos < limit)
            {
                byte b = span[pos++];
                if (b == (byte)'\\')
                {
                    if (pos >= limit) return false;
                    pos++;
                    continue;
                }
                if (b == (byte)'"')
                {
                    content = span.Slice(start, pos - 1 - start);
                    return true;
                }
            }
            return false;
        }

        private static bool SkipJsonValue(ReadOnlySpan<byte> span, int limit, ref int pos)
        {
            if (pos >= limit) return false;
            byte b = span[pos];
            if (b == (byte)'"') return ReadJsonString(span, limit, ref pos, out _);
            if (b == (byte)'{' || b == (byte)'[')
            {
                byte open = b, close = b == (byte)'{' ? (byte)'}' : (byte)']';
                int depth = 0;
                bool inStr = false;
                while (pos < limit)
                {
                    byte c = span[pos++];
                    if (inStr)
                    {
                        if (c == (byte)'\\') { if (pos >= limit) return false; pos++; continue; }
                        if (c == (byte)'"') inStr = false;
                    }
                    else
                    {
                        if (c == (byte)'"') inStr = true;
                        else if (c == open) depth++;
                        else if (c == close && --depth == 0) return true;
                    }
                }
                return false;
            }
            while (pos < limit && span[pos] != (byte)',' && span[pos] != (byte)'}' && !IsJsonSpace(span[pos])) pos++;
            return true;
        }

        public (string Name, int Seq, long Draws)[] FlashMovies()
        {
            var pool = System.Buffers.ArrayPool<byte>.Shared;
            var buffer = pool.Rent(1024);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = ffxu_flash_movies(_game, buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native text call failed"));
                    if (length < buffer.Length)
                    {
                        if (length == _flashMoviesRawLen
                            && buffer.AsSpan(0, length).SequenceEqual(_flashMoviesRaw.AsSpan(0, length)))
                            return _flashMoviesCache;
                        if (_flashMoviesRaw.Length < length) _flashMoviesRaw = new byte[Math.Max(length, 256)];
                        if (length > 0) System.Buffer.BlockCopy(buffer, 0, _flashMoviesRaw, 0, length);
                        _flashMoviesRawLen = length;
                        if (length == 0 || (length == 2 && buffer[0] == (byte)'[' && buffer[1] == (byte)']'))
                            return _flashMoviesCache = Array.Empty<(string, int, long)>();
                        _flashMoviesCache = Array.ConvertAll(
                            ParseArray<FlashMovie>(System.Text.Encoding.UTF8.GetString(buffer, 0, length)),
                            r => (r.name, r.seq, r.draws));
                        return _flashMoviesCache;
                    }
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            finally { pool.Return(buffer); }
        }
        public int FlashCallsPending() => (int)ffxu_flash_calls_pending(_game);
        public FlashCall[] FlashCalls() => Parse<FlashCallBatch>(ReadText((b, n) => ffxu_flash_calls(_game, b, n))).calls;
        public (float Width, float Height, float Fps, int Frames)? FlashInfo(string movie)
        {
            var r = Parse<FlashMovieInfo>(ReadText((b, n) => ffxu_flash_info(_game, movie, b, n)));
            return r.width > 0 ? (r.width, r.height, r.fps, r.frames) : null;
        }
        /// <summary>Painter-ordered JSON draw commands, not raster pixels (see the ABI header).</summary>
        public string FlashRender(string movie, int id, int frame, Vector2 origin, int width, int height, float scale) =>
            Encoding.UTF8.GetString(Bytes(ffxu_flash_render(_game, movie, id, frame, origin.x, origin.y, width, height, scale, out var b), b));
        public FlashSymbol[] FlashSymbols(string movie) => ParseArray<FlashSymbol>(ReadText((b, n) => ffxu_flash_symbols(_game, movie, b, n)));
        public Rect FlashBounds(string movie, int id, int frame) => ffxu_flash_bounds(_game, movie, id, frame, out var r) != 0
            ? new Rect((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height) : default;
        public int FlashClass(string movie, string name) => (int)ffxu_flash_class(_game, movie, name);
        public int FlashLabel(string movie, int id, string label) => (int)ffxu_flash_label(_game, movie, id, label);
        public float[] FlashAlphas(string movie, int depth) => Array.ConvertAll(Words(Bytes(ffxu_flash_alphas(_game, movie, depth, out var b), b)), BitConverter.Int32BitsToSingle);
        public (BitmapInfo Metadata, byte[] Pixels) FlashBitmap(string movie, int id) =>
            ReadBinaryText<BitmapInfo>((out NativeMethods.Buffer p, byte[] b, uint n) => ffxu_flash_bitmap(_game, movie, id, out p, b, n));

        private static T WithUtf8List<T>(string[] words, Func<IntPtr[], T> action)
        {
            var pointers = new IntPtr[words.Length];
            try
            {
                for (int i = 0; i < words.Length; i++) pointers[i] = Marshal.StringToCoTaskMemUTF8(words[i]);
                return action(pointers);
            }
            finally { foreach (var p in pointers) Marshal.FreeCoTaskMem(p); }
        }
    }

#pragma warning disable CS0649 // Serialized fields populated by JsonUtility.
    [Serializable] public sealed class ClassicResult { public string kind = "", name = "", path = "", error = ""; }
    [Serializable] public sealed class TextureResult
    {
        public long id;
        public bool found;
        public int width, height, faces;
        public uint rgba_slot;
        public byte[] Pixels { get; internal set; } = Array.Empty<byte>();
    }
    [Serializable] internal sealed class MapExitResult { public bool ready; public string level = ""; public int[] maps = Array.Empty<int>(); public string[] levels = Array.Empty<string>(); }
    [Serializable] internal sealed class EncounterResult { public bool ready; public int map; public EncounterGroup[] groups = Array.Empty<EncounterGroup>(); }
    [Serializable] internal sealed class EncounterGroup { public int map, rate; public string level = ""; }
    [Serializable] public sealed class ClassicSoundResult { public int id, sample; public string name = "", bank = ""; }
    [Serializable] public sealed class SoundInfo { public bool found; public int rate, channels, loop_begin, loop_end; }
    [Serializable] public sealed class MovieEvent { public bool opened, looping; public string name = "", path = ""; public uint player, seq; }
    [Serializable] public sealed class MoviePlayback
    {
        public bool playing, paused, ended;
        public long frame;
        public uint player, id, seq;
        /// <summary>The skip asked for this open: waiting for the first frames, done, or refused.</summary>
        public bool skip_pending, skip_applied, skip_rejected;
        /// <summary>Game updates from the press to the movie's silence, to the skip writes, to its terminate (-1 not yet).</summary>
        public int skip_silenced_after = -1, skip_applied_after = -1, skip_ended_after = -1;
        /// <summary>Mixed frames dropped from the output queue at the press and at the update's flush; the
        /// movie's reads after the press and their peak RMS (0: silence).</summary>
        public int skip_held, skip_flushed, skip_reads;
        public float skip_read_peak, read_level, output_level;
    }
    /// <summary>What <see cref="FfxGame.MovieRead"/> tells of a watched stock movie read (lane B226).</summary>
    public struct MovieReadProgress : IEquatable<MovieReadProgress>
    {
        /// <summary>Bytes read so far and of how many. A file already in the cache counts whole at once (0 before its
        /// ask ends); both 0 for an ask that failed before its first block.</summary>
        public ulong Done, Total;
        /// <summary>The read is going on.</summary>
        public bool Going;
        /// <summary>How many stock movie reads are going on now, and the most there have been at once since the library
        /// opened: the movie view asks for one at a time, so both tell 1 at most.</summary>
        public int Running, Most;
        /// <summary>Nothing was read: no ask, or one that has not brought a byte.</summary>
        public bool Empty => Total == 0;
        public bool Equals(MovieReadProgress other) =>
            Done == other.Done && Total == other.Total && Going == other.Going && Running == other.Running && Most == other.Most;
        public override bool Equals(object? obj) => obj is MovieReadProgress other && Equals(other);
        public override int GetHashCode() => (Done, Total, Going, Running, Most).GetHashCode();
        public override string ToString() => $"{Done},{Total},{(Going ? 1 : 0)},{Running},{Most}";
        /// <summary>The native text "done,total,going,running,most" (ASCII digits and commas). Anything else reads as no
        /// read.</summary>
        public static MovieReadProgress Parse(byte[] text, int length)
        {
            var value = new MovieReadProgress();
            int field = 0;
            ulong number = 0;
            for (int i = 0; i <= length; i++)
            {
                byte c = i < length ? text[i] : (byte)',';
                if (c >= (byte)'0' && c <= (byte)'9')
                {
                    number = number * 10 + (uint)(c - (byte)'0');
                    continue;
                }
                if (c != (byte)',') return default;
                switch (field)
                {
                    case 0: value.Done = number; break;
                    case 1: value.Total = number; break;
                    case 2: value.Going = number != 0; break;
                    case 3: value.Running = (int)Math.Min(number, int.MaxValue); break;
                    case 4: value.Most = (int)Math.Min(number, int.MaxValue); break;
                    default: return default;
                }
                field++;
                number = 0;
            }
            return field == 5 ? value : default;
        }
    }
    [Serializable] public sealed class AudioHoldState
    {
        public double master, music, voice, sfx;
        public bool music_held, voice_held;
        /// <summary>The player's levels by <see cref="AudioVolume"/> (0..100); -1 where the game's settings rule.</summary>
        public int[] levels = Array.Empty<int>();
    }
    /// <summary>The volumes <see cref="FfxGame.SetAudioVolume"/> sets; numbered as the native call takes them
    /// (not as FFXU.Runtime.Media.AudioKind, which has no master).</summary>
    public enum AudioVolume { Master = 0, Music = 1, Voice = 2, Sfx = 3 }
    [Serializable] internal sealed class OpeningStatus { public bool waiting, finish_sent, ended, timed_out; }
    [Serializable] internal sealed class FlashMovie { public string name = ""; public int seq; public long draws; }
    [Serializable] internal sealed class FlashCallBatch { public FlashCall[] calls = Array.Empty<FlashCall>(); }
    [Serializable] internal sealed class FlashMovieInfo { public float width, height, fps; public int frames; }
    [Serializable] public sealed class FlashCall
    {
        [SerializeField] private string movie = "", function = "";
        [SerializeField] private int seq;
        [SerializeField] private string[] args = Array.Empty<string>();
        public string Movie => movie;
        public string Function => function;
        public int Seq => seq;
        public string[] Args => args;
        public string Arg(int index) => index >= 0 && index < Args.Length ? Args[index] : "";
    }
    [Serializable] public sealed class FlashSymbol { public int id, frames; public string kind = "", @class = ""; public FlashLabelInfo[] labels = Array.Empty<FlashLabelInfo>(); }
    [Serializable] public sealed class FlashLabelInfo { public string name = ""; public int frame; }
    [Serializable] public sealed class BitmapInfo { public int width, height; }
#pragma warning restore CS0649
}
