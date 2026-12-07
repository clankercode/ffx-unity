// FFXU (lane B138, kernel-text-editor): the C ABI binding of the editors on the shared backend
// (native/include/ffx_unity_editors.h): one JSON request in, one JSON answer out.
#nullable enable
using System;
using System.Runtime.InteropServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_editor_call(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string gameDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? modsDir,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string language,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson,
            [Out] byte[]? buf,
            uint cap);

        /// <summary>One editor request (<c>{"op": "kernel.rows", "table": "item"}</c> …, see
        /// <c>ffx_unity_editors.h</c>); the answer's JSON. Throws <see cref="InvalidOperationException"/> with the
        /// native error. <paramref name="modsDir"/> may be null for the read-only ops (then the archive's data).</summary>
        public static string EditorCall(string gameDir, string? modsDir, string language, JObject request) =>
            EditorCallJson(gameDir, modsDir, language, request.ToString(Formatting.None));

        /// <summary><see cref="EditorCall"/> with the request already as JSON text.</summary>
        public static string EditorCallJson(string gameDir, string? modsDir, string language, string requestJson) =>
            CallEditor((b, n) => ffxu_editor_call(gameDir, modsDir, language ?? "en", requestJson, b, n));
    }
}
