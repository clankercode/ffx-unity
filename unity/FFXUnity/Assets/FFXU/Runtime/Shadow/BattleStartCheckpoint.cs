// FFXU (lane C1, shadow-harness): the battle a request starts, from C0's tables, against the battle the game runs.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using FFXU.Game.Data;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Shadow
{
    /// <summary>
    /// <c>battleStart</c>: with <c>--battle=F,G,N</c>, asks for that battle once the field has control, then names its
    /// formation file with C0 (<see cref="EncounterTable.FormationFile"/>) and reads the file's monster slots
    /// (<see cref="FormationFile.MonsterSlots"/>), and once the battle runs compares them with the battle file the game
    /// loaded (the battle cameras' name) and the monsters taking part (the battle view's battlers from index 20).
    /// </summary>
    public sealed class BattleStartCheckpoint : IShadowCheckpoint
    {
        public const string Id = "battleStart";
        /// <summary>Updates of steady field control before the battle is asked for.</summary>
        public const int ControlUpdates = 36;
        /// <summary>Updates the battle may take to start and show its monsters.</summary>
        public const int StartLimit = 900;

        private enum Phase { Waiting, Asked, Done }
        private Phase _phase;
        private uint _controlSince, _askedAt;
        private bool _hadControl;
        private byte[] _view = new byte[4096];
        private readonly byte[] _cameras = new byte[464];
        private readonly BattleView _parsed = new();

        public string Name => Id;

        public bool Observe(ShadowContext c)
        {
            if (c.Battle is not { } b || _phase == Phase.Done) return false;
            var w = c.Snapshot.World;
            string resource = $"battle {b.Field},{b.Group},{b.Formation}";
            if (_phase == Phase.Waiting)
            {
                bool control = w.PlayerControl && !w.Battle && !w.MapChange;
                if (!control) { _hadControl = false; return false; }
                if (!_hadControl) { _hadControl = true; _controlSince = c.Update; }
                if (c.Update - _controlSince < ControlUpdates || c.Native == null) return false;
                if (!c.Native.RequestBattle(b.Field, b.Group, b.Formation))
                {
                    _phase = Phase.Done;
                    c.Report.Ran(Id);
                    c.Report.MissingSample(new ShadowSample(c.Update, Id, resource), "start", "the native side refused the battle");
                    return true;
                }
                _phase = Phase.Asked;
                _askedAt = c.Update;
                c.Report.Note($"battleStart: asked for {resource} at update {c.Update}");
                return true;
            }
            if (!w.Battle || c.Native == null)
            {
                if (c.Update - _askedAt <= StartLimit) return false;
                _phase = Phase.Done;
                c.Report.Ran(Id);
                c.Report.MissingSample(new ShadowSample(c.Update, Id, resource), "start", $"no battle within {StartLimit} updates");
                return true;
            }
            int camLength = c.Native.BattleCameras(_cameras);
            string native = camLength >= 68 && _cameras[6] != 0 ? CameraFileName(_cameras) : "";
            int viewLength = c.Native.BattleView(ref _view);
            // the view must be of this snapshot's update, so both answers describe the same moment
            bool view = viewLength > 0 && _parsed.Parse(_view, viewLength) && _parsed.InBattle && _parsed.Update == c.Update
                && Monsters(_parsed).Count > 0;
            if (native.Length == 0 || !view)
            {
                // the battle's file and monsters appear a few updates after the status turns on
                if (c.Update - _askedAt <= StartLimit) return false;
                _phase = Phase.Done;
                c.Report.Ran(Id);
                var miss = new ShadowSample(c.Update, Id, resource);
                if (native.Length == 0) c.Report.MissingSample(miss, "file", "the battle cameras named no file");
                if (!view) c.Report.MissingSample(miss, "monsters", "the battle view listed no monsters");
                return true;
            }
            _phase = Phase.Done;
            c.Report.Ran(Id);
            Compare(c.Report, c.Update, c.Sources, b, native, Monsters(_parsed));
            return true;
        }

        public void Finish(ShadowContext c)
        {
            if (c.Battle is not { } b || _phase == Phase.Done) return;
            c.Report.MissingSample(new ShadowSample(c.Update, Id, $"battle {b.Field},{b.Group},{b.Formation}"), "start",
                _phase == Phase.Waiting ? "the field never had control long enough to ask" : "the run ended before the battle");
        }

        /// <summary>C0's formation against the battle the game runs: its file name and its monsters' ids.</summary>
        public static void Compare(ShadowReport r, uint update, ShadowSources sources, (int Field, int Group, int Formation) b,
            string nativeFile, IReadOnlyList<int> nativeMonsters)
        {
            string? name = sources.Encounters.FormationFile(b.Field, b.Group, b.Formation);
            var at = new ShadowSample(update, Id, name ?? $"battle {b.Field},{b.Group},{b.Formation}");
            r.Compare(at, "file", name ?? "none", nativeFile);
            if (name == null) return;
            FormationFile file;
            try { file = FormationFile.Parse(sources.Read(EncounterTable.FormationPath(name))); }
            catch (Exception e)
            {
                r.Compare(at, "parse", "parsed", e.GetType().Name + ": " + e.Message);
                return;
            }
            var slots = file.MonsterSlots;
            if (slots == null)
            {
                r.Compare(at, "monsters", "a formation section", "none");
                return;
            }
            r.Compare(at, "monsters", MonsterList(slots), MonsterList(nativeMonsters));
        }

        /// <summary>The formation's monsters as the battle carries them (<c>0x1000 | n</c>), in slot order.</summary>
        public static string MonsterList(IReadOnlyList<ushort?> slots)
        {
            var ids = new List<int>();
            foreach (var s in slots) if (s is { } id) ids.Add(id);
            return MonsterList(ids);
        }

        public static string MonsterList(IReadOnlyList<int> ids)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < ids.Count; i++)
                sb.Append(i == 0 ? "" : ",").Append(ids[i].ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>The battle view's monster battlers' ids, in index order (index 20 is the formation's first slot).</summary>
        public static List<int> Monsters(BattleView v)
        {
            var list = new List<(int Index, int Id)>();
            for (int i = 0; i < v.BattlerCount; i++)
                if (v.Battlers[i].Monster) list.Add((v.Battlers[i].Index, v.Battlers[i].Id));
            list.Sort((a, b) => a.Index.CompareTo(b.Index));
            var ids = new List<int>(list.Count);
            foreach (var m in list) ids.Add(m.Id);
            return ids;
        }

        /// <summary>The battle file's name in the battle cameras' header (bytes 56..67, 0-padded).</summary>
        public static string CameraFileName(byte[] fxbc)
        {
            int end = 56;
            while (end < 68 && fxbc[end] != 0) end++;
            return Encoding.ASCII.GetString(fxbc, 56, end - 56);
        }
    }
}
