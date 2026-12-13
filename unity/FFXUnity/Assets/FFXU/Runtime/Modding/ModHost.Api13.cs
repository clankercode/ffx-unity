// FFXU (lane B291, capture-helper): mod API 13, the monster arena's captures and list, the first three party
// members' Capture weapons and each enemy's arena fiend. Lane B289 (arena-ui) reads the same state.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- ffxu.state.arena, ffxu.state.capture, ffxu.area_progress, API 13 ---------------------------------------

        private void Api13Tables(Mod m, Table ffxu)
        {
            var script = m.Script;
            m.Arena = new Table(script);
            m.ArenaCaptures = new Table(script);
            m.ArenaAreas = new Table(script);
            m.ArenaSpecies = new Table(script);
            m.Arena.Set("captures", ReadOnly(m, m.ArenaCaptures, "ffxu.state.arena.captures"));
            m.Arena.Set("areas", ReadOnly(m, m.ArenaAreas, "ffxu.state.arena.areas"));
            m.Arena.Set("species", ReadOnly(m, m.ArenaSpecies, "ffxu.state.arena.species"));
            m.Arena.Set("max", DynValue.NewNumber(FFXU.Interop.FfxGame.CaptureMax));
            m.State.Set("arena", ReadOnly(m, m.Arena, "ffxu.state.arena"));
            m.Capture = new Table(script);
            m.CaptureMembers = new Table(script);
            m.CaptureWeapons = new Table(script);
            m.Capture.Set("members", ReadOnly(m, m.CaptureMembers, "ffxu.state.capture.members"));
            m.Capture.Set("weapons", ReadOnly(m, m.CaptureWeapons, "ffxu.state.capture.weapons"));
            m.State.Set("capture", ReadOnly(m, m.Capture, "ffxu.state.capture"));
            // done, total = ffxu.area_progress(area): the game's Area Conquest count for one area
            ffxu.Set("area_progress", DynValue.NewCallback((c, a) =>
            {
                int area = (int)a.AsType(0, "area_progress", DataType.Number).Number;
                var (done, total) = _state.AreaProgress(area);
                return DynValue.NewTuple(DynValue.NewNumber(done), DynValue.NewNumber(total));
            }, "area_progress"));
        }

        /// <summary>
        /// Copies <see cref="ModState"/>'s arena and Capture fields into the mod's read-only tables, only where a value
        /// changed: the 139-row arrays only when <see cref="ModState.ArenaVersion"/> moved.
        /// </summary>
        private void PushState13(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.ArenaKnown != s.ArenaKnown)
            {
                p.ArenaKnown = s.ArenaKnown;
                m.Arena.Set("known", DynValue.NewBoolean(s.ArenaKnown));
            }
            if (all || p.ArenaVersion != s.ArenaVersion)
            {
                p.ArenaVersion = s.ArenaVersion;
                PushRows(m.ArenaCaptures, p.ArenaCaptures, s.ArenaCaptures, s.ArenaKnown, all);
                PushRows(m.ArenaAreas, p.ArenaAreas, s.ArenaAreas, s.ArenaKnown, all);
                PushRows(m.ArenaSpecies, p.ArenaSpecies, s.ArenaSpecies, s.ArenaKnown, all);
            }
            if (all || p.CaptureReady != s.CaptureReady)
            {
                p.CaptureReady = s.CaptureReady;
                m.Capture.Set("ready", DynValue.NewBoolean(s.CaptureReady));
            }
            for (int i = 0; i < s.CaptureMembers.Length; i++)
            {
                if (!all && p.CaptureMembers[i] == s.CaptureMembers[i] && p.CaptureWeapons[i] == s.CaptureWeapons[i]) continue;
                p.CaptureMembers[i] = s.CaptureMembers[i];
                p.CaptureWeapons[i] = s.CaptureWeapons[i];
                m.CaptureMembers.Set(i + 1, s.CaptureMembers[i] >= 0 ? DynValue.NewNumber(s.CaptureMembers[i]) : DynValue.False);
                m.CaptureWeapons.Set(i + 1, DynValue.NewBoolean(s.CaptureWeapons[i]));
            }
        }

        /// <summary>One arena array: rows 1..139 while the list is known, empty otherwise; only changed rows are set.</summary>
        private static void PushRows(Table t, int[] pushed, int[] now, bool known, bool all)
        {
            for (int i = 0; i < now.Length; i++)
            {
                bool wasSet = t.RawGet(i + 1) != null;
                if (!known)
                {
                    if (wasSet) t.Remove(i + 1);
                    pushed[i] = 0;
                    continue;
                }
                if (!all && wasSet && pushed[i] == now[i]) continue;
                pushed[i] = now[i];
                t.Set(i + 1, DynValue.NewNumber(now[i]));
            }
        }

        /// <summary>A battler's <c>arena_id</c> (0-based arena list row) and <c>captures</c>, nil for party members and
        /// for enemies that aren't arena fiends; written only when they change.</summary>
        private static void BattlerArena(Table t, in ModBattler b, in ModBattler was, bool all)
        {
            bool has = b.Enemy && b.ArenaId >= 0, had = was.Enemy && was.ArenaId >= 0;
            if (!all && has == had && b.ArenaId == was.ArenaId && b.Captures == was.Captures) return;
            t.Set("arena_id", has ? DynValue.NewNumber(b.ArenaId) : DynValue.Nil);
            t.Set("captures", has ? DynValue.NewNumber(b.Captures) : DynValue.Nil);
        }
    }
}
