// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/MapPrefetch.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: bounded native archive lookahead, MapChange preload, and cutscene exits.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Interop;

namespace FFXU.Runtime
{
    internal sealed class MapPrefetch
    {
        private readonly List<string> _queue = new();
        private int _queueIndex;
        private string _queuedForLevel = "";
        private string _inflightExit = "";
        private string _preloadedLevel = "";
        private bool _encountersQueued;

        internal static bool IsMapLevel(string level) => level.StartsWith("/map/", StringComparison.Ordinal)
            || level.StartsWith("/btlmap/", StringComparison.Ordinal);

        /// <summary>
        /// Maps a game event name (<c>pt/ptkl0100</c> or <c>bsil0200</c>) to its likely classic level path
        /// (<c>/map/ptkl/ptkl01/</c>), matching <c>ffx_import::exits::event_level</c>. Empty when unrecognized.
        /// </summary>
        internal static string EventToLevel(string eventName)
        {
            if (string.IsNullOrWhiteSpace(eventName)) return "";
            string trimmed = eventName.Trim();
            int slash = trimmed.LastIndexOf('/');
            string name = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
            if (name.Length < 6) return "";
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (!ok) return "";
            }
            string lower = name.ToLowerInvariant();
            return "/map/" + lower.Substring(0, 4) + "/" + lower.Substring(0, 6) + "/";
        }

        internal void Tick(ClassicLibrary library, FfxGame game, Snapshot s, string shown, string parkedLevel = "")
        {
            var w = s.World;

            // 1. As soon as MapChange names the destination map (1.5-2.2s before World.Level flips),
            // start importing its .glb/.map2d immediately and begin glTFast read once cached on disk.
            if (w.MapChange && w.Map > 0)
            {
                string next = game.MapExits(w.Map)?.Level ?? "";
                if (IsMapLevel(next) && next != shown)
                {
                    string? path = library.Path("map", next, quiet: true);
                    library.Path("map2d", next, quiet: true);
                    if (path != null && next != parkedLevel)
                    {
                        library.Load("map", next, quiet: true);
                        _preloadedLevel = next;
                    }
                    if (library.HasPath("map2d", next))
                        library.Load("map2d", next, quiet: true);
                }
                return;
            }

            if (w.Level != shown || !IsMapLevel(shown)) return;

            // Release any preloaded asset if a MapChange was cancelled before switching to that room.
            if (_preloadedLevel.Length > 0)
            {
                if (_preloadedLevel == shown || _preloadedLevel == parkedLevel
                    || library.Unload("map", _preloadedLevel))
                    _preloadedLevel = "";
            }

            // 2. Once the current room is shown (including during cutscenes like ptkl00 -> ptkl01),
            // query its exits immediately (no 90-frame stall while async MapExits completes) and import
            // one exit at a time so speculative imports never starve an active transition.
            if (_queuedForLevel != shown)
            {
                if (game.MapExits(w.Map) is not { } exits) return;
                _queuedForLevel = shown;
                _queue.Clear();
                _queueIndex = 0;
                _inflightExit = "";
                _encountersQueued = false;
                int added = 0;
                foreach (var level in exits.Levels)
                {
                    if (!IsMapLevel(level) || level == shown || _queue.Contains(level)) continue;
                    _queue.Add(level);
                    if (++added >= 3) break;
                }
            }

            if (!_encountersQueued && w.PlayerControl && game.EncounterMaps() is { } encounters)
            {
                _encountersQueued = true;
                int added = 0;
                foreach (var entry in encounters.Groups)
                {
                    if (!IsMapLevel(entry.Level) || entry.Level == shown || _queue.Contains(entry.Level)) continue;
                    _queue.Add(entry.Level);
                    if (++added >= 2) break;
                }
            }

            if (_inflightExit.Length > 0)
            {
                if (!library.HasPath("map", _inflightExit) && !library.Failed("map", _inflightExit))
                    return;
                _inflightExit = "";
            }

            while (_queueIndex < _queue.Count)
            {
                string next = _queue[_queueIndex++];
                if (library.HasPath("map", next) || library.Failed("map", next)) continue;
                library.Path("map", next, quiet: true);
                if (next.StartsWith("/map/", StringComparison.Ordinal))
                    library.Path("map2d", next, quiet: true);
                _inflightExit = next;
                break;
            }
        }
    }
}
