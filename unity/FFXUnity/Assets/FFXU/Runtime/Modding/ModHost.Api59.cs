// FFXU (lane B599, mp-field-read): mod API 59 — the field as a multiplayer mod needs it. ffxu.state.leader gains the
// facing, ffxu.state.scene says what the player is in the middle of (the Pose message's state bits). Read-only and
// ungated: all of it is on the screen already. The leader's numbers change on every update while the player walks, so
// each is one kept value rewritten in place: a walking leader allocates nothing.
#nullable enable
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            /// <summary><c>ffxu.state.scene</c>'s data (null below API 59).</summary>
            internal Table? Scene;
            /// <summary>The kept numbers of <c>ffxu.state.leader</c>.</summary>
            internal DynValue? LeaderX, LeaderY, LeaderZ, LeaderYaw, LeaderSpeed, LeaderGait, LeaderMotion;
        }

        /// <summary>Adds <c>ffxu.state.scene</c>, before <c>ffxu.state</c> is wrapped.</summary>
        private void Api59Tables(Mod m)
        {
            m.Scene = new Table(m.Script);
            m.State.Set("scene", ReadOnly(m, m.Scene, "ffxu.state.scene"));
        }

        /// <summary>What <c>ffxu.field.actors()</c> charges: once, and for each character it gives.</summary>
        public const int ActorsSteps = 16, ActorSteps = 40;
        private readonly List<ModActor> _actors = new List<ModActor>(ModFieldActors.Max);

        /// <summary>Adds <c>ffxu.field.actors</c> to the table of <see cref="Api38"/>.</summary>
        private void Api59Field(Mod m, Table field)
        {
            field.Set("actors", DynValue.NewCallback((c, a) => FieldActorsCall(m), "actors"));
        }

        /// <summary><c>ffxu.field.actors()</c>: a new read-only array of the field's characters, empty outside a field.</summary>
        private DynValue FieldActorsCall(Mod m)
        {
            m.Budget.Charge(ActorsSteps);
            _actors.Clear();
            (_services as IModFieldActors)?.FieldActors(_actors);
            int count = _actors.Count < ModFieldActors.Max ? _actors.Count : ModFieldActors.Max;
            m.Budget.Charge((long)count * ActorSteps);
            m.Budget.BeginHost();
            try
            {
                var list = new Table(m.Script);
                for (int i = 0; i < count; i++)
                {
                    var a = _actors[i];
                    var t = new Table(m.Script);
                    t.Set("slot", DynValue.NewNumber(a.Slot));
                    t.Set("id", DynValue.NewNumber(a.Id));
                    t.Set("model", DynValue.NewString(a.Model ?? ""));
                    t.Set("x", DynValue.NewNumber(a.X));
                    t.Set("y", DynValue.NewNumber(a.Y));
                    t.Set("z", DynValue.NewNumber(a.Z));
                    t.Set("yaw", DynValue.NewNumber(a.Yaw));
                    t.Set("motion", DynValue.NewNumber(a.Motion));
                    t.Set("frame", DynValue.NewNumber(a.Frame));
                    t.Set("hidden", Bool(a.Hidden));
                    t.Set("player", Bool(a.Player));
                    list.Set(i + 1, ReadOnly(m, t, "ffxu.field.actors()[]"));
                }
                return ReadOnly(m, list, "ffxu.field.actors()");
            }
            finally { m.Budget.EndHost(); }
        }

        private void StopApi59(Mod m)
        {
            m.Scene = null;
            m.LeaderX = m.LeaderY = m.LeaderZ = m.LeaderYaw = m.LeaderSpeed = m.LeaderGait = m.LeaderMotion = null;
        }

        /// <summary>
        /// Writes a number that changes nearly every update: the table keeps one value and only its number changes.
        /// <paramref name="place"/>: the key itself must be written (the first push, or it came or went).
        /// </summary>
        private static void Cell(Table t, string key, ref DynValue? cell, bool has, double value, bool place)
        {
            if (!has)
            {
                if (place) t.Set(key, DynValue.Nil);
                return;
            }
            if (cell == null)
            {
                cell = DynValue.NewNumber(value);
                place = true;
            }
            else cell.SetNumber(value);
            if (place) t.Set(key, cell);
        }

        /// <summary>The leader's position (every API), written before <see cref="PushState59"/> reads what was pushed.</summary>
        private static void PushLeader(Mod m, ModState s, ModState p, bool all)
        {
            bool place = all || p.HasLeader != s.HasLeader;
            if (!place && p.LeaderX == s.LeaderX && p.LeaderY == s.LeaderY && p.LeaderZ == s.LeaderZ) return;
            p.LeaderX = s.LeaderX; p.LeaderY = s.LeaderY; p.LeaderZ = s.LeaderZ;
            Cell(m.Leader, "x", ref m.LeaderX, s.HasLeader, s.LeaderX, place);
            Cell(m.Leader, "y", ref m.LeaderY, s.HasLeader, s.LeaderY, place);
            Cell(m.Leader, "z", ref m.LeaderZ, s.HasLeader, s.LeaderZ, place);
        }

        /// <summary>API 59's part of the state; <paramref name="hadLeader"/> is what the last push said.</summary>
        private void PushState59(Mod m, bool all, bool hadLeader)
        {
            var s = _state;
            var p = m.Pushed;
            bool place = all || hadLeader != s.HasLeader;
            if (place || p.LeaderYaw != s.LeaderYaw)
            {
                p.LeaderYaw = s.LeaderYaw;
                Cell(m.Leader, "yaw", ref m.LeaderYaw, s.HasLeader, s.LeaderYaw, place);
            }
            if (place || p.LeaderSpeed != s.LeaderSpeed)
            {
                p.LeaderSpeed = s.LeaderSpeed;
                Cell(m.Leader, "speed", ref m.LeaderSpeed, s.HasLeader, s.LeaderSpeed, place);
            }
            if (place || p.LeaderGait != s.LeaderGait)
            {
                p.LeaderGait = s.LeaderGait;
                Cell(m.Leader, "gait", ref m.LeaderGait, s.HasLeader, s.LeaderGait, place);
            }
            if (place || p.LeaderMotion != s.LeaderMotion)
            {
                p.LeaderMotion = s.LeaderMotion;
                Cell(m.Leader, "motion", ref m.LeaderMotion, s.HasLeader, s.LeaderMotion, place);
            }
            if (place || p.LeaderKey != s.LeaderKey || !string.Equals(p.LeaderModel, s.LeaderModel, System.StringComparison.Ordinal))
            {
                p.LeaderModel = s.LeaderModel;
                p.LeaderKey = s.LeaderKey;
                m.Leader.Set("model", s.HasLeader ? DynValue.NewString(s.LeaderModel ?? "") : DynValue.Nil);
                m.Leader.Set("model_id", s.HasLeader && s.LeaderKey != 0 ? DynValue.NewNumber(s.LeaderKey) : DynValue.Nil);
            }
            if ((all || p.SceneBits != s.SceneBits) && m.Scene is { } scene)
            {
                p.SceneBits = s.SceneBits;
                // before the game was read there is no player to speak of
                int bits = s.SceneBits < 0 ? ModScene.NoPlayer : s.SceneBits;
                scene.Set("bits", DynValue.NewNumber(bits));
                scene.Set("free", Bool(bits == 0));
                scene.Set("battle", Bool((bits & ModScene.Battle) != 0));
                scene.Set("menu", Bool((bits & ModScene.Menu) != 0));
                scene.Set("cutscene", Bool((bits & ModScene.Cutscene) != 0));
                scene.Set("dialog", Bool((bits & ModScene.Dialog) != 0));
                scene.Set("loading", Bool((bits & ModScene.Loading) != 0));
                scene.Set("no_player", Bool((bits & ModScene.NoPlayer) != 0));
            }
        }

        /// <summary>The scene bits at the last <see cref="PollScene"/>; -1 none yet.</summary>
        private int _sceneBits = -1;

        /// <summary>Each frame: <c>scene_changed(bits, old_bits)</c> when the bits are not the last frame's. The first
        /// bits read after mods were turned on are what they loaded in, and say nothing.</summary>
        public void PollScene()
        {
            int now = _state.SceneBits, old = _sceneBits;
            if (now == old) return;
            _sceneBits = now;
            if (old >= 0 && now >= 0 && Handles(ModEvent.SceneChanged))
                Fire(ModEvent.SceneChanged, DynValue.NewNumber(now), DynValue.NewNumber(old), DynValue.Nil, 2);
        }

        private static DynValue Bool(bool b) => b ? DynValue.True : DynValue.False;
    }
}
