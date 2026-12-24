// FFXU (lane ui-api66-foundations): mod API 66: whether the Lua that runs now is a handler the player caused.
using System;

namespace FFXU.Modding
{
    /// <summary>
    /// Some calls are the player's to allow: a question that takes the input (<see cref="ModUiConfirm"/>), a write to the
    /// clipboard (<see cref="ModClipboardGate"/>). They work only while a handler runs that the player caused: a click, a
    /// change, a key or a menu row, never <c>update</c> or an event of the game. The host wraps those handlers in
    /// <see cref="Enter"/>, and nothing else. One for the whole host, made with it.
    /// </summary>
    public sealed class ModPlayerHandler
    {
        private string _mod;

        /// <summary>Whether a handler of <paramref name="modId"/>'s that the player caused is running now. Another mod's, or an
        /// event the game raises from inside it (<c>Enter(null)</c>), is not.</summary>
        public bool Inside(string modId) => modId != null && _mod == modId;

        /// <summary>For the time of a <c>using</c>, however the handler ends.</summary>
        public Scope Enter(string modId)
        {
            var scope = new Scope(this, _mod);
            _mod = modId;
            return scope;
        }

        public readonly struct Scope : IDisposable
        {
            private readonly ModPlayerHandler _of;
            private readonly string _before;
            internal Scope(ModPlayerHandler of, string before) { _of = of; _before = before; }
            public void Dispose() { if (_of != null) _of._mod = _before; }
        }
    }
}
