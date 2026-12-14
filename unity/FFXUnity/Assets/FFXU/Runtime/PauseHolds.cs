// FFXU (lane B31, ops-close): who holds the game at its frame boundary.
#nullable enable
using System.Collections.Generic;
using System.Text;

namespace FFXU.Runtime
{
    /// <summary>
    /// The owners holding the game paused (the native pause is one shared flag). The flag goes on when the first owner
    /// holds and off only when the last lets go, so one view never unpauses another's hold. Pure, for the tests;
    /// <see cref="GameHost.HoldPause(object, bool)"/> applies its answer to the game.
    /// </summary>
    internal sealed class PauseHolds
    {
        /// <summary>An owner with a name, for "still held by ..." (anonymous owners count as "another view").</summary>
        internal sealed class Owner
        {
            public readonly string Name;
            public Owner(string name) { Name = name; }
            public override string ToString() => Name;
        }

        private readonly HashSet<object> _owners = new HashSet<object>();

        /// <summary>
        /// Adds or removes <paramref name="owner"/>. Returns whether the set changed; <paramref name="flip"/> says the
        /// native flag must now be set to <paramref name="on"/> (the first hold, or the last release).
        /// </summary>
        public bool Set(object owner, bool on, out bool flip)
        {
            bool changed = on ? _owners.Add(owner) : _owners.Remove(owner);
            flip = changed && (on ? _owners.Count == 1 : _owners.Count == 0);
            return changed;
        }

        /// <summary>Someone holds the game.</summary>
        public bool Held => _owners.Count != 0;
        public int Count => _owners.Count;
        public bool HeldBy(object owner) => _owners.Contains(owner);

        /// <summary>
        /// Every owner lets go at once, without asking them (lane B322 review: the host failed, so no view ticks to let
        /// go of its auto-input hold). Returns whether anything was held.
        /// </summary>
        public bool Clear()
        {
            bool held = _owners.Count != 0;
            _owners.Clear();
            return held;
        }

        /// <summary>
        /// Who holds it apart from <paramref name="except"/>: the named owners in no fixed order, then "another view" (or
        /// "N other views") for anonymous ones; "" when nobody else does.
        /// </summary>
        public string Others(object? except)
        {
            var text = new StringBuilder();
            int anonymous = 0;
            foreach (var owner in _owners)
            {
                if (ReferenceEquals(owner, except)) continue;
                if (owner is Owner named) { if (text.Length > 0) text.Append(", "); text.Append(named.Name); }
                else anonymous++;
            }
            if (anonymous > 0)
            {
                if (text.Length > 0) text.Append(", ");
                text.Append(anonymous == 1 ? "another view" : anonymous + " other views");
            }
            return text.ToString();
        }
    }
}
