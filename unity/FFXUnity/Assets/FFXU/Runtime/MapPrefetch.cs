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
        private readonly bool _skipSpeculative = IsBenchOrShotArgs(Environment.GetCommandLineArgs());
        private readonly List<string> _queue = new();
        private readonly List<(string Kind, string Level)> _stalePreloads = new();
        private int _queueIndex;
        private string _queuedForLevel = "";
        private string _inflightExit = "";
        private int _mapChangeMap = -1;
        private string _mapChangeLevel = "";
        private string _preloadedMap = "";
        private string _preloadedLayers = "";
        private bool _encountersChecked;

        internal static bool IsMapLevel(string level) => level.StartsWith("/map/", StringComparison.Ordinal)
            || level.StartsWith("/btlmap/", StringComparison.Ordinal);

        /// <summary>
        /// True for timing benchmarks, cost runs and reference shots, where speculative background exit imports would
        /// add unrelated CPU load while timings are measured. Matched by the flag's name (<c>--bench</c>,
        /// <c>--host-cost</c>, <c>--fx-cost</c>, <c>--map-shots</c>, <c>--look-shot</c>, <c>--world-frame-times</c>
        /// and the many lanes' <c>--*-cost</c>/<c>--*-bench</c>/<c>--*-shots</c>), so a new bench needs no entry here.
        /// </summary>
        internal static bool IsBenchOrShotArgs(string[] args)
        {
            foreach (var arg in args)
            {
                if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
                int end = arg.IndexOf('=');
                string name = end < 0 ? arg.Substring(2) : arg.Substring(2, end - 2);
                if (name.Contains("bench", StringComparison.Ordinal)
                    || name.Contains("cost", StringComparison.Ordinal)
                    || name.Contains("shot", StringComparison.Ordinal)
                    || name.Contains("frame-times", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        internal void Tick(ClassicLibrary library, FfxGame game, Snapshot s, string shown, string shownAssetLevel = "", string parkedAssetLevel = "")
        {
            var w = s.World;
            string shownAsset = shownAssetLevel.Length > 0 ? shownAssetLevel : LocalizedAssets.MapLevel(shown, w.Language);

            // 1. As soon as MapChange names the destination map (1.5-2.2s before World.Level flips),
            // start importing its .glb/.map2d immediately and begin glTFast read once cached on disk.
            if (w.MapChange && w.Map > 0)
            {
                if (_mapChangeMap != w.Map)
                {
                    _mapChangeMap = w.Map;
                    _mapChangeLevel = "";
                }
                if (_mapChangeLevel.Length == 0 && game.MapExits(w.Map) is { } dest && IsMapLevel(dest.Level))
                    _mapChangeLevel = dest.Level;

                string next = LocalizedAssets.MapLevel(_mapChangeLevel, w.Language);
                if (next.Length > 0 && next != shownAsset)
                {
                    string? path = library.Path("map", next, quiet: true);
                    library.Path("map2d", next, quiet: true);
                    if (path != null && next != parkedAssetLevel)
                    {
                        if (_preloadedMap.Length > 0 && _preloadedMap != next)
                            RememberStale("map", _preloadedMap);
                        library.Load("map", next, quiet: true);
                        _preloadedMap = next;
                    }
                    if (library.HasPath("map2d", next))
                    {
                        if (_preloadedLayers.Length > 0 && _preloadedLayers != next)
                            RememberStale("map2d", _preloadedLayers);
                        library.Load("map2d", next, quiet: true);
                        _preloadedLayers = next;
                    }
                }
                return;
            }

            _mapChangeMap = -1;
            _mapChangeLevel = "";

            if (w.Level != shown || !IsMapLevel(shown)) return;

            // Release any preloaded asset if a MapChange was cancelled or redirected before switching to that room.
            if (_preloadedMap.Length > 0)
            {
                if (_preloadedMap != shownAsset && _preloadedMap != parkedAssetLevel)
                    RememberStale("map", _preloadedMap);
                _preloadedMap = "";
            }
            if (_preloadedLayers.Length > 0)
            {
                if (_preloadedLayers != shownAsset)
                    RememberStale("map2d", _preloadedLayers);
                _preloadedLayers = "";
            }
            DrainStale(library, shownAsset, parkedAssetLevel);

            if (_skipSpeculative) return;

            // 2. Once the current room is shown (including during cutscenes like ptkl00 -> ptkl01),
            // query its exits once (no 90-frame stall while async MapExits completes) and import
            // one exit at a time so speculative imports never starve an active transition.
            if (_queuedForLevel != shownAsset)
            {
                if (game.MapExits(w.Map) is not { } exits) return;
                _queuedForLevel = shownAsset;
                _queue.Clear();
                _queueIndex = 0;
                _inflightExit = "";
                _encountersChecked = false;
                int added = 0;
                foreach (var level in exits.Levels)
                {
                    string asset = LocalizedAssets.MapLevel(level, w.Language);
                    if (!IsMapLevel(asset) || asset == shownAsset || _queue.Contains(asset)) continue;
                    _queue.Add(asset);
                    if (++added >= 3) break;
                }
            }

            // Query EncounterMaps at most once per room after PlayerControl arrives (avoids per-frame P/Invoke
            // in towns/docks/interiors where EncounterMaps returns null).
            if (!_encountersChecked && w.PlayerControl)
            {
                _encountersChecked = true;
                if (game.EncounterMaps() is { } encounters)
                {
                    int added = 0;
                    foreach (var entry in encounters.Groups)
                    {
                        string asset = LocalizedAssets.MapLevel(entry.Level, w.Language);
                        if (!IsMapLevel(asset) || asset == shownAsset || _queue.Contains(asset)) continue;
                        _queue.Add(asset);
                        if (++added >= 2) break;
                    }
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

        private void RememberStale(string kind, string level)
        {
            var item = (kind, level);
            if (!_stalePreloads.Contains(item)) _stalePreloads.Add(item);
        }

        private void DrainStale(ClassicLibrary library, string shown, string parkedLevel)
        {
            for (int i = _stalePreloads.Count - 1; i >= 0; i--)
            {
                var (kind, level) = _stalePreloads[i];
                if (level == shown || (kind == "map" && level == parkedLevel) || library.Unload(kind, level))
                    _stalePreloads.RemoveAt(i);
            }
        }
    }
}
