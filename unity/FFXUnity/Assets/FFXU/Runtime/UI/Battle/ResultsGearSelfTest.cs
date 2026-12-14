#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B360's live check: <c>--selftest-results-gear --devsave=79 --battle=17,0,1</c>. Fights a battle that drops
    /// equipment (17,0,1 Luca Garuda: an Ice Brand; no <c>--battle-win</c>, whose forced end rolls no drops), waits for
    /// the results screen and logs each row of "Equipment won"
    /// as text: its name, slot dots, sell value, owner, whether it runs on two lines, and the boxes of its parts.
    /// It passes when every row shows the dots and the sell value its native record says (loaded from
    /// <c>arms_rate.bin</c> at boot, so no shop visit is needed; an unknown sell price fails the check), both worked
    /// out here from the record's own bytes (apart from the game's readers), and no part leaves its row.
    /// <list type="bullet">
    /// <item><c>--results-gear-hold=SECONDS</c>: keeps the results screen up this long before the check (to watch it).</item>
    /// <item><c>--results-gear-shot</c>: saves one picture, <c>results-gear.png</c> in the run's data folder.</item>
    /// </list>
    /// </summary>
    internal sealed class ResultsGearSelfTest : MonoBehaviour
    {
        private const int ConfirmKey = 0x1c, SettleFrames = 30;
        private readonly List<string> _problems = new();
        private double _started, _entered, _nextTap, _readySince = -1, _holdUntil, _shotAt;
        private double _limit;
        private int _phase, _settleFrames, _flips;
        private uint _lastUpdate;
        private bool _seenUpdate;
        private bool _finish, _shotDone, _countedFlips;
        private string _lastMode = "";
        private (int field, int group, int formation) _battle = (17, 0, 1);
        private string _shotPath = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-results-gear")) return;
            new GameObject("Results gear check").AddComponent<ResultsGearSelfTest>();
        }

        private void Awake()
        {
            _started = Time.realtimeSinceStartupAsDouble;
            _limit = GameSettings.Int("selftest-timeout", 280);
            string[] parts = (GameSettings.Arg("battle") ?? "17,0,1").Split(',');
            if (parts.Length == 3 && int.TryParse(parts[0], out int f) && int.TryParse(parts[1], out int g)
                && int.TryParse(parts[2], out int n))
                _battle = (f, g, n);
            double.TryParse(GameSettings.Arg("results-gear-hold"), NumberStyles.Float, CultureInfo.InvariantCulture, out double hold);
            _holdUntil = hold;
            if (GameSettings.Flag("results-gear-shot")) _shotPath = Path.Combine(Paths.Data, "results-gear.png");
        }

        // The record's bytes, read here apart from the game's readers: u16 id, u16 name, u8 owner, u8 kind, u8 formula,
        // u8 power, u8 crit, u8 slots, four u16 abilities, u16 spare, then (24-byte records) the u32 sell price.
        private static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;

        /// <summary>One dot a slot, filled for an ability (the game marks one by its 0x8000 bit) and hollow for a free slot.</summary>
        private static string DotsOf(byte[] b, int o)
        {
            int slots = b[o + 9], last = 0, filled = 0;
            for (int i = 0; i < 4; i++)
                if ((U16(b, o + 10 + 2 * i) & 0xf000) == 0x8000) { filled++; last = i + 1; }
            int n = Math.Min(4, Math.Max(slots, last));
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++) sb.Append(i < Math.Min(filled, n) ? '●' : '○');
            return sb.ToString();
        }

        /// <summary>
        /// The value as the owner asked (whole numbers under 10,000 with digit groups; thousands as <c>123k</c>; millions
        /// as <c>1.2M</c>), rounded half away from zero in floating point here where the game's rows round in integers.
        /// </summary>
        private static string ValueOf(uint gil)
        {
            const string c = "G";
            if (gil == 0 || gil == uint.MaxValue) return "";
            if (gil < 10_000) return gil.ToString("N0", CultureInfo.InvariantCulture) + " " + c;
            if (gil < 999_500)
                return Math.Round(gil / 1000.0, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "k " + c;
            double millions = Math.Round(gil / 100_000.0, MidpointRounding.AwayFromZero) / 10.0;
            return millions.ToString("0.#", CultureInfo.InvariantCulture) + "M " + c;
        }

        private static string Box(VisualElement e)
        {
            Rect r = e.worldBound;
            return "[" + r.x.ToString("0", CultureInfo.InvariantCulture) + "," + r.y.ToString("0", CultureInfo.InvariantCulture) + " "
                + r.width.ToString("0", CultureInfo.InvariantCulture) + "x" + r.height.ToString("0", CultureInfo.InvariantCulture) + "]";
        }

        private bool FieldReady(Snapshot s, double now)
        {
            bool ready = s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && s.World.PlayerControl && StateView3D.Instance?.MapLevel == s.World.Level;
            if (!ready) { _readySince = -1; return false; }
            if (_readySince < 0) _readySince = now;
            return now - _readySince > 0.6;
        }

        private void LateUpdate()
        {
            if (_finish || Ui.Instance is not { } ui || GameHost.Instance is not { } host) return;
            if (host.Error.Length != 0) { Finish(false, host.Error); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _started > _limit) { Finish(false, $"timed out in phase {_phase}"); return; }
            if (host.Game == null || host.View.Current is not { } s) return;
            if (!_seenUpdate || s.Update != _lastUpdate) { _seenUpdate = true; _lastUpdate = s.Update; if (_phase < 2) _entered = now; }
            else if (_phase < 2 && now - _entered > 8.0) { Finish(false, $"game update stalled at {s.Update} in phase {_phase}"); return; }

            var end = s.Menus.BattleEnd;
            var view = ui.Battle.End;
            switch (_phase)
            {
                case 0 when FieldReady(s, now) && Time.frameCount > 30:
                    if (!host.Game.RequestBattle(_battle.field, _battle.group, _battle.formation))
                    { Finish(false, "cannot queue battle"); break; }
                    _phase = 1;
                    _entered = now;
                    break;
                case 1 when end.Open && view.Open:
                    _phase = 2;
                    _entered = now;
                    break;
                case 1 when s.World.Battle && now >= _nextTap:
                    host.TapUpdates(ConfirmKey);
                    _nextTap = now + 0.3;
                    break;
                case 2:
                    Check(s, host, ui, view, now);
                    break;
                case 3 when !_shotDone && (File.Exists(_shotPath) || now - _shotAt > 2.0):
                    _shotDone = true;
                    Finish(true, _summary);
                    break;
            }
        }

        private string _summary = "";

        /// <summary>
        /// Phase 2: once the gear rows are there and still, log them and judge them (every box under the row but the
        /// row itself and the facts box around the dots and the value).
        /// </summary>
        private void Check(Snapshot s, GameHost host, Ui ui, BattleEndView view, double now)
        {
            var spoils = s.Menus.BattleEnd.GearSpoils;
            int wanted = 0;
            for (int i = 0; i < spoils.Count; i++) if (spoils[i].Used) wanted++;
            if (wanted == 0) { if (now - _entered > 12.0) Finish(false, "the battle dropped no equipment"); return; }
            if (now - _entered < _holdUntil) return;

            var list = ui.OverlayRoot.Query(name: "spoils-gear").First();
            var rows = new List<VisualElement>();
            list?.Query(className: "ui-row").ToList(rows);
            rows.RemoveAll(r => r.resolvedStyle.display == DisplayStyle.None);
            if (rows.Count < wanted) return;

            // still: the same rows on the same lines for a while (a row that kept changing would never settle)
            var mode = new StringBuilder();
            foreach (var row in rows) mode.Append(row.ClassListContains("br-gear-two-line") ? '2' : '1');
            if (mode.ToString() != _lastMode)
            {
                if (_lastMode.Length == mode.Length) _flips++;
                _lastMode = mode.ToString();
                _settleFrames = 0;
            }
            else if (++_settleFrames < SettleFrames) return;
            if (!_countedFlips)
            {
                _countedFlips = true;
                // the first lines may still be finding their widths while the panel fades in; what must not happen is a change after this
                _flips = 0;
                _settleFrames = 0;
                Debug.Log($"ffx results-gear: {rows.Count} gear rows laid out, lines '{_lastMode}', watching for {SettleFrames} frames");
                return;
            }
            if (_flips > 0) _problems.Add($"the rows changed between one and two lines {_flips} time(s) after settling");

            int stride = Interop.FfxGame.EndGearRecord;
            var buffer = new byte[stride * (wanted + 1)];
            int count = host.Game.BattleEndGear(buffer);
            int known = 0, twoLine = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var name = row.Q<Label>(className: "ui-copy");
                var dots = row.Q<Label>(className: "equip-row-dots");
                var value = row.Q<Label>(className: "br-gear-value");
                var owner = row.Q<Label>(className: "ui-count");
                var probe = row.Q<Label>(className: "br-gear-probe");
                string dotsText = dots != null && dots.resolvedStyle.display != DisplayStyle.None ? dots.text : "";
                string valueText = value != null && value.resolvedStyle.display != DisplayStyle.None ? value.text : "";
                bool isTwo = row.ClassListContains("br-gear-two-line");
                if (isTwo) twoLine++;

                // the row's record, found by the spoil's id
                int id = -1;
                for (int k = 0, seen = 0; k < spoils.Count; k++) if (spoils[k].Used && seen++ == i) id = spoils[k].Id;
                int at = -1;
                for (int k = 0; k < count && (k + 1) * stride <= buffer.Length; k++) if (U16(buffer, k * stride) == id) at = k * stride;
                string wantDots = at >= 0 ? DotsOf(buffer, at) : "?";
                uint sell = uint.MaxValue;
                if (at >= 0 && stride >= 24) sell = BitConverter.ToUInt32(buffer, at + 20);
                string wantValue = ValueOf(sell);
                if (sell != uint.MaxValue && sell > 0) known++;
                string record = at >= 0 ? (sell == uint.MaxValue ? "price unknown" : "sells for " + sell.ToString("N0", CultureInfo.InvariantCulture))
                    : "no record";
                Debug.Log($"ffx results-gear: row {i} '{name?.text}' dots='{dotsText}' value='{valueText}' owner='{owner?.text}' "
                    + $"twoLine={(isTwo ? "True" : "False")} record={record} row={Box(row)} name={Box(name)} dots={(dots != null ? Box(dots) : "none")} "
                    + $"value={(value != null ? Box(value) : "none")} owner={(owner != null ? Box(owner) : "none")}");

                string tag = $"row {i} '{name?.text}': ";
                if (at < 0) { _problems.Add(tag + "has no native record"); continue; }
                if (sell == uint.MaxValue) _problems.Add(tag + "sell price is unknown (arms_rate.bin not loaded)");
                if (dots == null || dotsText != wantDots) _problems.Add(tag + $"dots '{dotsText}' should be '{wantDots}'");
                if (valueText != wantValue) _problems.Add(tag + $"value '{valueText}' should be '{wantValue}'");

                // nothing shown may leave the row's content box, and the name is whole (not cut with an ellipsis)
                float scale = row.layout.width > 0f ? row.worldBound.width / row.layout.width : 1f;
                var rs = row.resolvedStyle;
                float left = row.worldBound.xMin + (rs.paddingLeft + rs.borderLeftWidth) * scale;
                float right = row.worldBound.xMax - (rs.paddingRight + rs.borderRightWidth) * scale;
                foreach (var child in row.Query<VisualElement>().ToList())
                {
                    if (child == row || child.ClassListContains("br-gear-probe") || child.ClassListContains("br-gear-facts")
                        || child.resolvedStyle.display == DisplayStyle.None)
                        continue;
                    Rect b = child.worldBound;
                    if (b.xMin < left - 0.5f || b.xMax > right + 0.5f)
                        _problems.Add(tag + $"{string.Join(" ", child.GetClasses())} {Box(child)} leaves the row's content [{left:0}, {right:0}]");
                    if (isTwo && child == dots && name != null && b.yMin < name.worldBound.yMax - 0.5f)
                        _problems.Add(tag + "the dots overlap the name's line");
                }
                if (probe != null && name != null && name.layout.width + 0.5f < probe.layout.width)
                    _problems.Add(tag + $"the name is cut ({name.layout.width:0} of {probe.layout.width:0} wide)");
            }
            Debug.Log($"ffx results-gear: {rows.Count} rows, {twoLine} on two lines, {known} with a known price, "
                + $"{_problems.Count} problem(s){(_problems.Count > 0 ? ": " + string.Join("; ", _problems) : "")}");
            _summary = $"{rows.Count} gear rows, {twoLine} on two lines, {known} with a known price";

            if (_problems.Count > 0) { Finish(false, string.Join("; ", _problems)); return; }
            if (_shotPath.Length > 0 && !_shotDone)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_shotPath)!);
                ScreenCapture.CaptureScreenshot(_shotPath);
                _shotAt = now;
                _phase = 3;
                return;
            }
            Finish(true, _summary);
        }

        private void Finish(bool pass, string reason)
        {
            if (_finish) return;
            _finish = true;
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} ({reason})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
