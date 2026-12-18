// FFXU (lane B463a, airship-world-map): step-3 calibration probe (--airship-map-probe). On the NavMap room it logs
// the room's actors once, then the game's red route arrow (the blended card model f176, B459) each time it settles
// somewhere new, so a row walk (e.g. --selftest-airship-lang --airship-rows=1,2,...) measures where on the game's own
// world map each list row points; the stage parts' bounds come from AirshipMapSelfTest under the same flag.
// Logs only: nothing is kept or saved (METHOD.md, "Place coordinates").
#nullable enable
using System.Globalization;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1131)]
    internal sealed class AirshipMapArrowProbe : MonoBehaviour
    {
        internal const string ArrowModel = "f176";
        private const float SettleSeconds = 0.8f, MoveEpsilon = 0.5f;

        private Vector3 _last = new Vector3(float.NaN, 0f, 0f), _candidate;
        private double _candidateAt = -1;
        private bool _loggedActors;
        private int _logged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("airship-map-probe"))
                new GameObject("Airship map arrow probe").AddComponent<AirshipMapArrowProbe>();
        }

        /// <summary>The arrow's field position in a snapshot, false when it is not there.</summary>
        internal static bool ArrowAt(Snapshot s, out Vector3 at)
        {
            foreach (var a in s.Actors)
                if (a.Model == ArrowModel) { at = a.Position; return true; }
            at = default;
            return false;
        }

        private void Update()
        {
            if (GameHost.Instance is not { Started: true } host || host.View.Current is not { } s) return;
            if (s.World.Map != AirshipMapData.NavMapRoom || s.World.MapChange || s.World.SceneLoading) { _loggedActors = false; return; }
            if (!_loggedActors)
            {
                _loggedActors = true;
                foreach (var a in s.Actors)
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ffx airship-map probe: actor id={0} kind={1} model={2} pos=({3:F1},{4:F1},{5:F1}) hidden={6}",
                        a.Id, a.Kind, a.Model, a.Position.x, a.Position.y, a.Position.z, a.Hidden));
            }
            if (!ArrowAt(s, out Vector3 at)) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_candidateAt < 0 || (at - _candidate).magnitude > MoveEpsilon) { _candidate = at; _candidateAt = now; return; }
            if (now - _candidateAt < SettleSeconds) return;
            if (!float.IsNaN(_last.x) && (at - _last).magnitude <= MoveEpsilon) return;
            _last = at;
            _logged++;
            Vector3 w = GameStateView.FieldPoint(at);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx airship-map probe: arrow #{0} settled at field=({1:F1},{2:F1},{3:F1}) world=({4:F2},{5:F2},{6:F2})",
                _logged, at.x, at.y, at.z, w.x, w.y, w.z));
        }
    }
}
