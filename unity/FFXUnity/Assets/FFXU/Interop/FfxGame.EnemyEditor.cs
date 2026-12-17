// FFXU (lane B134, enemy-editor): native file mods, live overrides, and Enemies/Formations
// editor C ABI bindings (native/include/ffx_unity_mods.h, native/include/ffx_unity_enemy_editor.h;
// ffxu_editor_arena_help is lane B506's keeper-screens read, the same header).
#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_configure_mods(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? rootsJson,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? enabledIdsJson,
            int allowLiveOverlay);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_file_mods_summary([Out] byte[]? buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mod_override_file(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string owner,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string archivePath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string hostPath,
            [Out] byte[]? error,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mod_clear_override(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string owner,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string archivePath);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mod_clear_owner_overrides(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string owner);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_monsters_list(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_monster_get(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            uint monsterId,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_monster_save(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            uint monsterId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string changesJson,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_monster_revert(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            uint monsterId,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_mod_revert_all(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_fields_list(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            int currentMap,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_field_get(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            uint fieldIndex,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_group_save(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string argsJson,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_formation_save(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string argsJson,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_formation_revert(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_arena_help(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [Out] byte[]? buf,
            uint cap);

        private static bool _noModsAbi;
        private static bool _noEditorAbi;

        private static string JsonStringArray(IReadOnlyList<string>? items)
        {
            if (items == null || items.Count == 0) return "[]";
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"');
                var s = items[i] ?? "";
                for (int j = 0; j < s.Length; j++)
                {
                    char c = s[j];
                    if (c == '\\') sb.Append("\\\\");
                    else if (c == '"') sb.Append("\\\"");
                    else if (c == '\n') sb.Append("\\n");
                    else if (c == '\r') sb.Append("\\r");
                    else if (c == '\t') sb.Append("\\t");
                    else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                }
                sb.Append('"');
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>Configures boot-time file mods before <see cref="Start"/>.</summary>
        public static bool ConfigureMods(IReadOnlyList<string>? roots, IReadOnlyList<string>? enabledIds, bool allowLiveOverlay)
        {
            if (_noModsAbi) return false;
            try
            {
                return ffxu_configure_mods(JsonStringArray(roots), JsonStringArray(enabledIds), Bit(allowLiveOverlay)) != 0;
            }
            catch (EntryPointNotFoundException) { _noModsAbi = true; return false; }
        }

        /// <summary>Summary of loaded boot-time file mods and live overrides as JSON.</summary>
        public static string FileModsSummary()
        {
            if (_noModsAbi) return "";
            try { return ReadText((b, n) => ffxu_file_mods_summary(b, n)); }
            catch (EntryPointNotFoundException) { _noModsAbi = true; return ""; }
        }

        /// <summary>Registers a live file override owned by a Lua mod. Returns null on success, else error message.</summary>
        public static string? ModOverrideFile(string owner, string archivePath, string hostPath)
        {
            if (_noModsAbi) return "native plugin lacks file override support";
            var err = ArrayPool<byte>.Shared.Rent(1024);
            try
            {
                err[0] = 0;
                int rc = ffxu_mod_override_file(owner, archivePath, hostPath, err, (uint)err.Length);
                return rc > 0 ? null : ErrorText(err, "failed to register file override");
            }
            catch (EntryPointNotFoundException) { _noModsAbi = true; return "native plugin lacks file override support"; }
            finally { ArrayPool<byte>.Shared.Return(err); }
        }

        /// <summary>Removes one live file override owned by a Lua mod.</summary>
        public static bool ModClearOverride(string owner, string archivePath)
        {
            if (_noModsAbi) return false;
            try { return ffxu_mod_clear_override(owner, archivePath) != 0; }
            catch (EntryPointNotFoundException) { _noModsAbi = true; return false; }
        }

        /// <summary>Removes every live file override owned by a Lua mod.</summary>
        public static int ModClearOwnerOverrides(string owner)
        {
            if (_noModsAbi) return 0;
            try { return ffxu_mod_clear_owner_overrides(owner); }
            catch (EntryPointNotFoundException) { _noModsAbi = true; return 0; }
        }

        private static string CallEditor(TextResult call)
        {
            if (_noEditorAbi) throw new InvalidOperationException("native plugin lacks enemy editor support");
            var pool = ArrayPool<byte>.Shared;
            var buffer = pool.Rent(65536);
            try
            {
                while (true)
                {
                    buffer[0] = 0;
                    int length = call(buffer, (uint)buffer.Length);
                    if (length < 0) throw new InvalidOperationException(ErrorText(buffer, "native editor call failed"));
                    if (length < buffer.Length) return Encoding.UTF8.GetString(buffer, 0, length);
                    var larger = pool.Rent(checked(length + 1));
                    pool.Return(buffer);
                    buffer = larger;
                }
            }
            catch (EntryPointNotFoundException)
            {
                _noEditorAbi = true;
                throw new InvalidOperationException("native plugin lacks enemy editor support");
            }
            finally { pool.Return(buffer); }
        }

        public static string EditorMonstersList(string gameDir, string modsDir, string language = "en") =>
            CallEditor((b, n) => ffxu_editor_monsters_list(gameDir, modsDir, language ?? "en", b, n));

        public static string EditorMonsterGet(string gameDir, string modsDir, string language, int monsterId) =>
            CallEditor((b, n) => ffxu_editor_monster_get(gameDir, modsDir, language ?? "en", checked((uint)monsterId), b, n));

        public static string EditorMonsterSave(string gameDir, string modsDir, string language, int monsterId, string changesJson) =>
            CallEditor((b, n) => ffxu_editor_monster_save(gameDir, modsDir, language ?? "en", checked((uint)monsterId), changesJson, b, n));

        public static string EditorMonsterRevert(string gameDir, string modsDir, string language, int monsterId) =>
            CallEditor((b, n) => ffxu_editor_monster_revert(gameDir, modsDir, language ?? "en", checked((uint)monsterId), b, n));

        public static string EditorModRevertAll(string gameDir, string modsDir, string language = "en") =>
            CallEditor((b, n) => ffxu_editor_mod_revert_all(gameDir, modsDir, language ?? "en", b, n));

        public static string EditorFieldsList(string gameDir, string modsDir, string language, int currentMap) =>
            CallEditor((b, n) => ffxu_editor_fields_list(gameDir, modsDir, language ?? "en", currentMap, b, n));

        public static string EditorFieldGet(string gameDir, string modsDir, string language, int fieldIndex) =>
            CallEditor((b, n) => ffxu_editor_field_get(gameDir, modsDir, language ?? "en", checked((uint)fieldIndex), b, n));

        public static string EditorGroupSave(string gameDir, string modsDir, string language, string argsJson) =>
            CallEditor((b, n) => ffxu_editor_group_save(gameDir, modsDir, language ?? "en", argsJson, b, n));

        public static string EditorFormationSave(string gameDir, string modsDir, string language, string argsJson) =>
            CallEditor((b, n) => ffxu_editor_formation_save(gameDir, modsDir, language ?? "en", argsJson, b, n));

        public static string EditorFormationRevert(string gameDir, string modsDir, string language, string name) =>
            CallEditor((b, n) => ffxu_editor_formation_revert(gameDir, modsDir, language ?? "en", name, b, n));

        public static string EditorArenaHelp(string gameDir, string modsDir, string language = "en") =>
            CallEditor((b, n) => ffxu_editor_arena_help(gameDir, modsDir, language ?? "en", b, n));
    }
}
