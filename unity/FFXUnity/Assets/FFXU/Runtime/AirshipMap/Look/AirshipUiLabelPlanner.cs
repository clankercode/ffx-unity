// FFXU (lane B586, airship-glass-mouse): non-overlapping map label placement and slow rotation scheduler for the
// airship destination screen. Every place whose tag fits without overlapping another tag, a mark, a panel, a plugin
// window or the bug report gets its tag immediately. Crowded places that compete for space take turns across slow
// epochs (RotationSeconds each): places blocked in the previous epoch go first in the next turn, while isolated
// places keep fitting in every epoch and stay steadily shown. A hovered map mark always gets top priority so hovering
// any point on the map brings up its name tag right away. Pure and allocation-free per call (reusable scratch arrays).
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>One candidate place fed to <see cref="AirshipUiLabelPlanner.Plan"/>.</summary>
    internal struct LabelPlanItem
    {
        /// <summary>Mark is in front of the camera, on screen and clear of panels/windows.</summary>
        public bool Clear;
        /// <summary>Mark centre in 1080p panel units.</summary>
        public Vector2 At;
        /// <summary>Measured plate size in 1080p panel units (width/height &lt;= 1 means layout pending).</summary>
        public Vector2 Size;
        /// <summary>Designed leader/side pose for this place.</summary>
        public LabelPose Home;
        /// <summary>Current pose index (<see cref="AirshipUiLabels.None"/> if not placed yet).</summary>
        public int CurrentPose;
        /// <summary>True when this place was selected to show on the previous plan.</summary>
        public bool WasShown;
        /// <summary>0 = hovered on map, 1 = selected/chosen row, 2 = normal background place.</summary>
        public int Priority;
    }

    /// <summary>Placement verdict for one candidate place.</summary>
    internal struct LabelPlanOut
    {
        public bool WantShown;
        public int WantPose;
    }

    /// <summary>
    /// Greedy non-overlapping label planner with fair turn-taking rotation across epochs.
    /// </summary>
    internal sealed class AirshipUiLabelPlanner
    {
        /// <summary>How long each rotation batch stays up before crowded places rotate turns (seconds).</summary>
        internal const float RotationSeconds = 4.5f;

        /// <summary>Half-size of the mark-avoidance square around each visible destination point (panel units).</summary>
        internal const float MarkClearance = 14f;

        private int _lastEpoch = int.MinValue;
        private int[] _waitEpochs = Array.Empty<int>();
        private bool[] _shownInEpoch = Array.Empty<bool>();
        private bool[] _shownPrevEpoch = Array.Empty<bool>();
        private int[] _order = Array.Empty<int>();
        private Rect[] _workAvoid = Array.Empty<Rect>();
        private int[] _markAvoidSlot = Array.Empty<int>();

        internal void Reset()
        {
            _lastEpoch = int.MinValue;
            Array.Clear(_waitEpochs, 0, _waitEpochs.Length);
            Array.Clear(_shownInEpoch, 0, _shownInEpoch.Length);
            Array.Clear(_shownPrevEpoch, 0, _shownPrevEpoch.Length);
        }

        /// <summary>
        /// Chooses a pairwise non-overlapping set of labels for <paramref name="itemCount"/> candidates, clear of
        /// <paramref name="screen"/> edges, <paramref name="fixedAvoid"/> (panels, plugin windows, bug report, ship),
        /// and every visible destination mark. Returns true if any clear item is still waiting for layout size.
        /// </summary>
        internal bool Plan(
            LabelPlanItem[] items,
            int itemCount,
            Rect screen,
            Rect[] fixedAvoid,
            int fixedAvoidCount,
            int epoch,
            LabelPlanOut[] output)
        {
            EnsureCapacity(itemCount, fixedAvoidCount);

            bool newEpoch = epoch != _lastEpoch;
            if (newEpoch)
            {
                bool hadPrev = _lastEpoch != int.MinValue;
                _lastEpoch = epoch;
                for (int i = 0; i < itemCount; i++)
                {
                    if (!hadPrev)
                    {
                        _shownPrevEpoch[i] = false;
                        _waitEpochs[i] = 0;
                    }
                    else if (!items[i].Clear)
                    {
                        _shownPrevEpoch[i] = false;
                    }
                    else if (_shownInEpoch[i])
                    {
                        _shownPrevEpoch[i] = true;
                        _waitEpochs[i] = 0;
                    }
                    else
                    {
                        _shownPrevEpoch[i] = false;
                        _waitEpochs[i]++;
                    }
                    _shownInEpoch[i] = false;
                }
            }

            bool pending = false;
            int orderCount = 0;
            for (int i = 0; i < itemCount; i++)
            {
                output[i] = new LabelPlanOut { WantShown = false, WantPose = AirshipUiLabels.None };
                _markAvoidSlot[i] = -1;
                if (!items[i].Clear) continue;
                if (!float.IsFinite(items[i].At.x) || !float.IsFinite(items[i].At.y)) continue;
                if (!(items[i].Size.x > 1f) || !(items[i].Size.y > 1f))
                {
                    pending = true;
                    continue;
                }
                _order[orderCount++] = i;
            }

            // Stable insertion sort on small N (<= 32): priority first, then fair rotation on epoch boundaries or
            // hysteresis within an epoch so shown labels stay steady until displaced or rotated.
            for (int i = 1; i < orderCount; i++)
            {
                int key = _order[i];
                int j = i - 1;
                while (j >= 0 && CompareOrder(items, key, _order[j], newEpoch) < 0)
                {
                    _order[j + 1] = _order[j];
                    j--;
                }
                _order[j + 1] = key;
            }

            int avoidCount = 0;
            for (int i = 0; i < fixedAvoidCount; i++) _workAvoid[avoidCount++] = fixedAvoid[i];
            for (int i = 0; i < itemCount; i++)
            {
                if (!items[i].Clear) continue;
                Vector2 at = items[i].At;
                if (!float.IsFinite(at.x) || !float.IsFinite(at.y)) continue;
                _markAvoidSlot[i] = avoidCount;
                _workAvoid[avoidCount++] = new Rect(
                    at.x - MarkClearance, at.y - MarkClearance,
                    2f * MarkClearance, 2f * MarkClearance);
            }

            for (int k = 0; k < orderCount; k++)
            {
                int idx = _order[k];
                var item = items[idx];
                int ownSlot = _markAvoidSlot[idx];
                Rect savedOwn = default;
                if (ownSlot >= 0)
                {
                    savedOwn = _workAvoid[ownSlot];
                    // Exclude this mark's own circle while choosing its label pose.
                    _workAvoid[ownSlot] = new Rect(-100000f, -100000f, 0f, 0f);
                }

                bool ok = AirshipUiLabels.TryChooseClear(
                    item.At, item.Size, item.Home, item.CurrentPose, screen, _workAvoid, avoidCount, out int pose);

                if (ownSlot >= 0) _workAvoid[ownSlot] = savedOwn;

                if (ok)
                {
                    output[idx] = new LabelPlanOut { WantShown = true, WantPose = pose };
                    _shownInEpoch[idx] = true;
                    _workAvoid[avoidCount++] = AirshipUiLabels.PoseOf(pose, item.Home).Plate(item.At, item.Size);
                }
            }

            return pending;
        }

        private int CompareOrder(LabelPlanItem[] items, int a, int b, bool newEpoch)
        {
            int pa = items[a].Priority, pb = items[b].Priority;
            if (pa != pb) return pa.CompareTo(pb);
            if (newEpoch)
            {
                // Places that were hidden last epoch go first so crowded clusters take turns fairly.
                bool sa = _shownPrevEpoch[a], sb = _shownPrevEpoch[b];
                if (sa != sb) return sa ? 1 : -1;
            }
            else
            {
                // Within an epoch, keep currently visible labels ahead of hidden ones to avoid mid-epoch churn.
                bool wa = items[a].WasShown, wb = items[b].WasShown;
                if (wa != wb) return wa ? -1 : 1;
            }
            int waitCmp = _waitEpochs[b].CompareTo(_waitEpochs[a]);
            if (waitCmp != 0) return waitCmp;
            return a.CompareTo(b);
        }

        private void EnsureCapacity(int itemCount, int fixedAvoidCount)
        {
            if (_waitEpochs.Length < itemCount)
            {
                int cap = Math.Max(32, itemCount);
                Array.Resize(ref _waitEpochs, cap);
                Array.Resize(ref _shownInEpoch, cap);
                Array.Resize(ref _shownPrevEpoch, cap);
                Array.Resize(ref _order, cap);
                Array.Resize(ref _markAvoidSlot, cap);
            }
            int neededAvoid = fixedAvoidCount + 2 * itemCount + 8;
            if (_workAvoid.Length < neededAvoid)
                _workAvoid = new Rect[Math.Max(64, neededAvoid)];
        }
    }
}
