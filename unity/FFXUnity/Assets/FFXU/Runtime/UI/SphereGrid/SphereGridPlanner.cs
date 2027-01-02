#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FFXU.Runtime.UI.SphereGrid
{
    /// <summary>Result of planning a single Move along the Sphere Grid.</summary>
    internal sealed class MovePlan
    {
        internal bool Reachable;
        internal bool Already;
        internal int SlvCost;
        internal int SlvHave;
        internal int Units;
        internal int[] Path = Array.Empty<int>();
        internal int[] PathLinks = Array.Empty<int>();
        internal int NewLinkCount;
        internal string Refusal = "";
        internal int BlockingLockNode = -1;
        internal int BlockingLockLevel;
        internal int RequiredSlv;

        internal static MovePlan Refuse(string reason, int slvHave = 0, int requiredSlv = 0, int units = 0,
            int blockingLockNode = -1, int blockingLockLevel = 0)
        {
            return new MovePlan
            {
                Reachable = false,
                Already = false,
                SlvCost = 0,
                SlvHave = slvHave,
                Units = units,
                Path = Array.Empty<int>(),
                PathLinks = Array.Empty<int>(),
                NewLinkCount = 0,
                Refusal = reason,
                BlockingLockNode = blockingLockNode,
                BlockingLockLevel = blockingLockLevel,
                RequiredSlv = requiredSlv,
            };
        }
    }

    /// <summary>One basic node activation scheduled during a sweep.</summary>
    internal sealed class SweepLight
    {
        internal int Node;
        internal int SphereItemId;
        internal int StandNode;
        internal bool OnRoute;
        internal string EffectLabel = "";

        internal SweepLight(int node, int sphereItemId, int standNode, bool onRoute, string effectLabel)
        {
            Node = node;
            SphereItemId = sphereItemId;
            StandNode = standNode;
            OnRoute = onRoute;
            EffectLabel = effectLabel;
        }
    }

    /// <summary>One stop along a sweep: optional Move segment to <see cref="Node"/> followed by activations from it.</summary>
    internal sealed class SweepStop
    {
        internal int Node;
        internal int[] MovePath;
        internal int SlvCost;
        internal readonly List<SweepLight> Lights = new List<SweepLight>();

        internal SweepStop(int node, int[] movePath, int slvCost)
        {
            Node = node;
            MovePath = movePath;
            SlvCost = slvCost;
        }
    }

    /// <summary>Total stock required vs. held for one ordinary activator sphere kind in a sweep.</summary>
    internal sealed class SweepSphereNeed
    {
        internal int ItemId;
        internal int Need;
        internal int Held;
        internal bool IsShort => Need > Held;

        internal SweepSphereNeed(int itemId, int need, int held)
        {
            ItemId = itemId;
            Need = need;
            Held = held;
        }
    }

    /// <summary>A basic gain on or beside the sweep route that could not be activated.</summary>
    internal sealed class SweepSkipped
    {
        internal int Node;
        internal int SphereItemId;
        internal string Reason;

        internal SweepSkipped(int node, int sphereItemId, string reason)
        {
            Node = node;
            SphereItemId = sphereItemId;
            Reason = reason;
        }
    }

    /// <summary>Full plan for sweeping along a route and activating basic gains without ever crossing or opening locks.</summary>
    internal class SweepPlan
    {
        internal bool Reachable;
        internal bool CanAfford;
        internal string Refusal = "";
        internal int Chr;
        internal int Target;
        internal int[] Route = Array.Empty<int>();
        internal int[] RouteLinks = Array.Empty<int>();
        internal readonly List<SweepStop> Stops = new List<SweepStop>();
        internal readonly List<SweepLight> AllLights = new List<SweepLight>();
        internal readonly List<SweepSphereNeed> SphereNeeds = new List<SweepSphereNeed>();
        internal readonly List<SweepSkipped> SkippedDark = new List<SweepSkipped>();
        internal int TotalSlv;
        internal int OneMoveSlv;
        internal int SlvHave;
        internal int SplitSegments;
        internal bool HaltedBeforeSkip;
        internal int HaltNode = -1;
        internal int FirstSkippedNode = -1;
        internal int FirstSkippedSphereItemId;

        internal bool HasShortSpheres
        {
            get
            {
                for (int i = 0; i < SphereNeeds.Count; i++)
                    if (SphereNeeds[i].IsShort) return true;
                return false;
            }
        }
    }

    /// <summary>Eligibility result for activating (removing) a Level Lock node with a matching Key Sphere.</summary>
    internal readonly struct LockActivationPlan
    {
        internal readonly bool IsLock;
        internal readonly bool CanActivate;
        internal readonly bool Adjacent;
        internal readonly int LockLevel;
        internal readonly int KeyItemId;
        internal readonly int HeldCount;
        internal readonly string Reason;

        internal LockActivationPlan(bool isLock, bool canActivate, bool adjacent, int lockLevel,
            int keyItemId, int heldCount, string reason)
        {
            IsLock = isLock;
            CanActivate = canActivate;
            Adjacent = adjacent;
            LockLevel = lockLevel;
            KeyItemId = keyItemId;
            HeldCount = heldCount;
            Reason = reason;
        }
    }

    /// <summary>One aggregated entry in a grouped sweep preview (e.g. "4× HP (+900)", "6× Defense (+15)", or "Sentinel").</summary>
    internal readonly struct SweepLightGroup
    {
        internal readonly bool IsAbility;
        internal readonly ushort StatBit;
        internal readonly string Label;
        internal readonly int Count;
        internal readonly int TotalAmount;

        internal SweepLightGroup(bool isAbility, ushort statBit, string label, int count, int totalAmount)
        {
            IsAbility = isAbility;
            StatBit = statBit;
            Label = label;
            Count = count;
            TotalAmount = totalAmount;
        }

        internal string Format()
        {
            if (!IsAbility && TotalAmount > 0)
                return string.Format(CultureInfo.InvariantCulture, "{0}× {1} (+{2})", Count, Label, TotalAmount);
            return Count > 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}× {1}", Count, Label)
                : Label;
        }
    }

    /// <summary>
    /// One directional tap step produced by the d-pad tap-graph router. Lane B417: <see cref="Mid"/> is the node the
    /// cursor passes on a step planned for a game that repeats a held key (the step then ends two nodes on); -1 when
    /// the step is one node long.
    /// </summary>
    internal readonly struct CursorTapStep
    {
        internal readonly int Scan1;
        internal readonly int Scan2;
        internal readonly int From;
        internal readonly int To;
        internal readonly int Mid;

        internal bool IsDiagonal => Scan2 != 0;

        internal CursorTapStep(int scan1, int scan2, int from, int to, int mid = -1)
        {
            Scan1 = scan1;
            Scan2 = scan2;
            From = from;
            To = to;
            Mid = mid;
        }
    }

    /// <summary>
    /// Pure Sphere Grid algorithms ported from ff33: move cost walk (<c>AbmapCalcMoveCosts</c>), path tie-break
    /// (<c>AbmapFindNextConnectingNode</c>), joint stop DP (<c>PlanStopsPriced</c>), lock-skipping basic-gain sweep
    /// planner (<c>PlanSweep</c>), local one-click activation check, and exact f32 cursor predictor + 4/8-dir tap router.
    /// </summary>
    internal static partial class SphereGridPlanner
    {
        /// <summary>Maximum multi-run combinations tried by <see cref="PlanStopsPriced"/>.</summary>
        internal const int RunCombosMax = 64;

        private readonly struct TapDir
        {
            internal readonly int Scan1;
            internal readonly int Scan2;
            internal readonly float Dx;
            internal readonly float Dy;

            internal TapDir(int scan1, int scan2, float dx, float dy)
            {
                Scan1 = scan1;
                Scan2 = scan2;
                Dx = dx;
                Dy = dy;
            }
        }

        private static readonly TapDir[] s_axisDirs = new TapDir[]
        {
            new TapDir(SphereGridDriver.ScanUp, 0, 0f, -1f),
            new TapDir(SphereGridDriver.ScanDown, 0, 0f, 1f),
            new TapDir(SphereGridDriver.ScanLeft, 0, -1f, 0f),
            new TapDir(SphereGridDriver.ScanRight, 0, 1f, 0f),
        };

        private static readonly TapDir[] s_allDirs = new TapDir[]
        {
            new TapDir(SphereGridDriver.ScanUp, 0, 0f, -1f),
            new TapDir(SphereGridDriver.ScanDown, 0, 0f, 1f),
            new TapDir(SphereGridDriver.ScanLeft, 0, -1f, 0f),
            new TapDir(SphereGridDriver.ScanRight, 0, 1f, 0f),
            new TapDir(SphereGridDriver.ScanUp, SphereGridDriver.ScanLeft, -1f, -1f),
            new TapDir(SphereGridDriver.ScanUp, SphereGridDriver.ScanRight, 1f, -1f),
            new TapDir(SphereGridDriver.ScanDown, SphereGridDriver.ScanLeft, -1f, 1f),
            new TapDir(SphereGridDriver.ScanDown, SphereGridDriver.ScanRight, 1f, 1f),
        };

        /// <summary>True when a node cannot be traversed during Move (missing/unused or any Level Lock).</summary>
        internal static bool BlocksMove(SphereGridBoard board, int node)
        {
            if (node < 0 || node >= board.NodeCount) return true;
            ushort kind = board.Nodes[node].Kind;
            if (kind == 0xffff || kind == 0xff) return true;
            if (board.KindCount > 0 && board.TryGetKind(kind, out BoardKind info) && info.IsLock) return true;
            return false;
        }

        /// <summary>
        /// Shared lock/key census (lane B508, extracted for lane B515): remaining locks per level
        /// (1..4) in <paramref name="locks"/> and Key Spheres held per level in <paramref name="held"/>.
        /// Arrays are indexed 1..4 (slot 0 unused); both are fully overwritten.
        /// </summary>
        internal static void CountLocksAndKeys(SphereGridBoard board, out int[] locks, out int[] held)
        {
            locks = new int[5];
            held = new int[5];
            if (board == null) return;
            for (int i = 0; i < board.SphereCount; i++)
            {
                var sp = board.Spheres[i];
                if (sp.IsKeySphere) held[sp.Special] += sp.Count;
            }
            for (int i = 0; i < board.NodeCount; i++)
            {
                if (!board.Nodes[i].Valid) continue;
                if (!board.TryGetExactKind(board.Nodes[i].Kind, out var info)) continue;
                if (info.IsLock)
                {
                    int level = info.LockLevel;
                    if (level > 0) locks[level]++;
                }
            }
        }

        /// <summary>True for ordinary basic activators (Power, Mana, Speed, Ability, Fortune — never Keys/Warp/Clear/Master/Creation).</summary>
        internal static bool IsOrdinaryActivator(BoardSphere sp) =>
            sp.Special == 0 && sp.Behaviour == 1 && sp.Range != 0x20;

        /// <summary>
        /// True when <paramref name="node"/> holds an unactivated basic stat or ability gain for <paramref name="chr"/>.
        /// Level locks are ALWAYS excluded.
        /// </summary>
        internal static bool HasBasicGain(SphereGridBoard board, int chr, int node, out BoardKind info, byte[]? actMaskOverride = null)
        {
            info = default;
            if (node < 0 || node >= board.NodeCount) return false;
            ushort kind = board.Nodes[node].Kind;
            if (kind == 0xffff || kind == 0xff) return false;
            if (!board.TryGetExactKind(kind, out info)) return false;
            if (info.IsLock) return false;
            if ((info.Bits & 0x07ff) == 0) return false;
            if (!info.IsAbility && info.Amount <= 0) return false;
            byte mask = actMaskOverride != null && node < actMaskOverride.Length
                ? actMaskOverride[node]
                : board.Nodes[node].ActMask;
            if (chr >= 0 && chr < SphereGridBoard.MaxCharacters && (mask & (1 << chr)) != 0) return false;
            return true;
        }

        /// <summary>
        /// Exact port of <c>AbmapCalcMoveCosts</c>: Dijkstra walk costing 1 unit per travelled link and 4 units per
        /// unlit link, skipping any link touching a lock or unused node, pruned at <paramref name="limit"/>.
        /// </summary>
        internal static int[] Walk(SphereGridBoard board, int chr, int limit,
            byte[]? linkTravelledOverride = null, int? homeOverride = null)
        {
            board.RebuildAdjacencyIfNeeded();
            int n = board.NodeCount;
            int[] cost = new int[n];
            for (int i = 0; i < n; i++) cost[i] = int.MaxValue;
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || n <= 0) return cost;

            int home = homeOverride.HasValue ? homeOverride.Value : (int)board.Characters[chr].Node;
            if (home < 0 || home >= n) return cost;

            bool[] isLock = new bool[n];
            for (int i = 0; i < n; i++) isLock[i] = BlocksMove(board, i);

            cost[home] = 0;
            byte chrBit = (byte)(1 << chr);
            var heap = new IntMinHeap(Math.Max(16, n));
            heap.Enqueue(home, 0);

            while (heap.TryDequeue(out int u, out int cu))
            {
                if (cu != cost[u]) continue;
                if (isLock[u]) continue;
                int deg = board.NeighborLinkCount(u);
                for (int k = 0; k < deg; k++)
                {
                    int linkIdx = board.NeighborLinkAt(u, k);
                    int v = board.OtherEnd(linkIdx, u);
                    if (v < 0 || v >= n || v == u || isLock[v]) continue;
                    byte trav = linkTravelledOverride != null && linkIdx < linkTravelledOverride.Length
                        ? linkTravelledOverride[linkIdx]
                        : board.Links[linkIdx].Travelled;
                    int step = (trav & chrBit) != 0 ? 1 : 4;
                    long ncLong = (long)cu + step;
                    if (ncLong > limit) continue;
                    int nc = (int)ncLong;
                    if (nc < cost[v])
                    {
                        cost[v] = nc;
                        heap.Enqueue(v, nc);
                    }
                }
            }

            return cost;
        }

        /// <summary>
        /// Exact port of <c>AbmapFindNextConnectingNode</c>: walks backward from <paramref name="target"/> to
        /// <paramref name="home"/> by taking the neighbor with strictly smallest cost mark (first link in ascending
        /// link-index order on ties). Returns null if the cost field cannot reach <paramref name="home"/>.
        /// </summary>
        internal static (int[] Path, int[] Links)? WalkedPath(SphereGridBoard board, int[] cost, int home, int target)
        {
            board.RebuildAdjacencyIfNeeded();
            int n = board.NodeCount;
            if (home < 0 || home >= n || target < 0 || target >= n || target >= cost.Length) return null;
            if (cost[target] == int.MaxValue) return null;
            if (target == home) return (new int[] { home }, Array.Empty<int>());

            var down = new List<int>(16);
            var links = new List<int>(16);
            down.Add(target);
            int cur = target;
            int guard = n + 1;

            while (cur != home)
            {
                if (down.Count > guard) return null;
                int bestNode = -1;
                int bestLink = -1;
                int bestCost = int.MaxValue;

                // CSR adjacency preserves strictly ascending link index order.
                int deg = board.NeighborLinkCount(cur);
                for (int k = 0; k < deg; k++)
                {
                    int linkIdx = board.NeighborLinkAt(cur, k);
                    int nb = board.OtherEnd(linkIdx, cur);
                    if (nb < 0 || nb >= cost.Length) continue;
                    int m = cost[nb];
                    if (m < bestCost)
                    {
                        bestCost = m;
                        bestNode = nb;
                        bestLink = linkIdx;
                    }
                }

                if (bestNode < 0 || bestCost == int.MaxValue) return null;
                down.Add(bestNode);
                links.Add(bestLink);
                cur = bestNode;
            }

            down.Reverse();
            links.Reverse();
            return (down.ToArray(), links.ToArray());
        }

        /// <summary>
        /// Reconstructs the exact path the game will walk in <c>ChooseMoveTarget</c> directly from
        /// <see cref="BoardNode.MoveCost"/> using the <c>AbmapFindNextConnectingNode</c> tie-break rule.
        /// Returns an empty array when unreachable.
        /// </summary>
        internal static int[] ReconstructGameMovePath(SphereGridBoard board, int home, int target)
        {
            return TryReconstructGameMovePath(board, home, target, out int[] path, out _)
                ? path
                : Array.Empty<int>();
        }

        /// <summary>Reconstructs both node path and link indices from <see cref="BoardNode.MoveCost"/>.</summary>
        internal static bool TryReconstructGameMovePath(SphereGridBoard board, int home, int target,
            out int[] path, out int[] links)
        {
            path = Array.Empty<int>();
            links = Array.Empty<int>();
            board.RebuildAdjacencyIfNeeded();
            int n = board.NodeCount;
            if (home < 0 || home >= n || target < 0 || target >= n) return false;
            if (target == home)
            {
                path = new int[] { home };
                return true;
            }
            if (board.Nodes[target].MoveCost == 0xffff) return false;

            var down = new List<int>(16);
            var linkList = new List<int>(16);
            down.Add(target);
            int cur = target;
            int guard = n + 1;

            while (cur != home)
            {
                if (down.Count > guard) return false;
                int bestNode = -1;
                int bestLink = -1;
                int bestCost = int.MaxValue;

                int deg = board.NeighborLinkCount(cur);
                for (int k = 0; k < deg; k++)
                {
                    int linkIdx = board.NeighborLinkAt(cur, k);
                    int nb = board.OtherEnd(linkIdx, cur);
                    if (nb < 0 || nb >= n) continue;
                    ushort raw = board.Nodes[nb].MoveCost;
                    int m = raw == 0xffff ? int.MaxValue : (int)raw;
                    if (m < bestCost)
                    {
                        bestCost = m;
                        bestNode = nb;
                        bestLink = linkIdx;
                    }
                }

                if (bestNode < 0 || bestCost == int.MaxValue) return false;
                down.Add(bestNode);
                linkList.Add(bestLink);
                cur = bestNode;
            }

            down.Reverse();
            linkList.Reverse();
            path = down.ToArray();
            links = linkList.ToArray();
            return true;
        }

        /// <summary>Plans a single Move for <paramref name="chr"/> to <paramref name="target"/>, never crossing locks.</summary>
        internal static MovePlan PlanMove(SphereGridBoard board, int chr, int target,
            byte[]? linkTravelledOverride = null, int? homeOverride = null, int? slvOverride = null)
        {
            board.RebuildAdjacencyIfNeeded();
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters)
                return MovePlan.Refuse("Invalid character");
            if (!board.IsJoined(chr))
                return MovePlan.Refuse("Character has not joined");

            int slv = slvOverride.HasValue ? slvOverride.Value : (int)board.Characters[chr].SlvAvail;
            int n = board.NodeCount;
            if (target < 0 || target >= n || board.Nodes[target].Kind == 0xffff || board.Nodes[target].Kind == 0xff)
                return MovePlan.Refuse("No node at target", slvHave: slv);

            int home = homeOverride.HasValue ? homeOverride.Value : (int)board.Characters[chr].Node;
            if (home < 0 || home >= n)
                return MovePlan.Refuse("Character position is out of range", slvHave: slv);

            if (target == home)
            {
                return new MovePlan
                {
                    Reachable = true,
                    Already = true,
                    SlvCost = 0,
                    SlvHave = slv,
                    RequiredSlv = 0,
                    Units = 0,
                    Path = new int[] { home },
                    PathLinks = Array.Empty<int>(),
                    NewLinkCount = 0,
                    Refusal = "",
                };
            }

            int limit = slv <= 0 ? 0 : (slv > (int.MaxValue >> 2) ? int.MaxValue : (slv << 2));
            int[] cost = Walk(board, chr, limit, linkTravelledOverride, home);
            if (cost[target] != int.MaxValue)
            {
                var walked = WalkedPath(board, cost, home, target);
                if (walked.HasValue)
                {
                    int[] pLinks = walked.Value.Links;
                    byte chrBit = (byte)(1 << chr);
                    int newCount = 0;
                    for (int i = 0; i < pLinks.Length; i++)
                    {
                        int linkIdx = pLinks[i];
                        byte trav = linkTravelledOverride != null && linkIdx < linkTravelledOverride.Length
                            ? linkTravelledOverride[linkIdx]
                            : board.Links[linkIdx].Travelled;
                        if ((trav & chrBit) == 0) newCount++;
                    }

                    int slvCost = (cost[target] + 3) >> 2;
                    return new MovePlan
                    {
                        Reachable = true,
                        Already = false,
                        SlvCost = slvCost,
                        SlvHave = slv,
                        RequiredSlv = slvCost,
                        Units = cost[target],
                        Path = walked.Value.Path,
                        PathLinks = pLinks,
                        NewLinkCount = newCount,
                        Refusal = "",
                    };
                }
                return MovePlan.Refuse("No path to node", slvHave: slv);
            }

            // Unbounded walk to distinguish insufficient S.Lv from lock-wall / disconnected graph.
            int[] free = Walk(board, chr, int.MaxValue, linkTravelledOverride, home);
            if (free[target] != int.MaxValue)
            {
                int need = (free[target] + 3) >> 2;
                string msg = string.Format(CultureInfo.InvariantCulture, "Needs {0} S.Lv (have {1})", need, slv);
                return MovePlan.Refuse(msg, slvHave: slv, requiredSlv: need, units: free[target]);
            }

            // Find the boundary lock nearest the target (deterministic, matching ff33).
            int lockNode = -1;
            int lockLevel = 0;
            double bestDistSq = double.MaxValue;
            double tx = board.Nodes[target].X;
            double ty = board.Nodes[target].Y;

            for (int j = 0; j < board.LinkCount; j++)
            {
                int a = board.Links[j].A;
                int b = board.Links[j].B;
                if (a == b || a >= n || b >= n) continue;
                bool ra = free[a] != int.MaxValue;
                bool rb = free[b] != int.MaxValue;
                if (ra == rb) continue;
                int far = ra ? b : a;
                if (!board.TryGetKind(board.Nodes[far].Kind, out BoardKind info) || !info.IsLock) continue;
                double dx = board.Nodes[far].X - tx;
                double dy = board.Nodes[far].Y - ty;
                double dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    lockNode = far;
                    lockLevel = info.LockLevel;
                }
            }

            if (lockNode >= 0)
            {
                string lockMsg = lockLevel > 0
                    ? string.Format(CultureInfo.InvariantCulture, "Blocked by Lv.{0} Lock at #{1}", lockLevel, lockNode)
                    : string.Format(CultureInfo.InvariantCulture, "Blocked by Lock at #{0}", lockNode);
                return MovePlan.Refuse(lockMsg, slvHave: slv, blockingLockNode: lockNode, blockingLockLevel: lockLevel);
            }

            return MovePlan.Refuse("No path to node", slvHave: slv);
        }

        /// <summary>
        /// Exact suffix DP from ff33: chooses stops along route indices 0..m to cover every gain in
        /// <paramref name="usable"/> at least S.Lv, then fewest moves, then latest next stop; tries up to
        /// <see cref="RunCombosMax"/> multi-run combinations via an odometer.
        /// </summary>
        internal static (int Slv, List<int> Stops, int[] UsedAt) PlanStopsPriced(
            int m, Func<int, int, int> units, List<List<int>> usable)
        {
            int gainCount = usable.Count;
            int[] usedAt = new int[gainCount];
            if (m <= 0)
            {
                for (int g = 0; g < gainCount; g++)
                {
                    bool atZero = false;
                    var list = usable[g];
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (list[k] == 0) { atZero = true; break; }
                    }
                    usedAt[g] = atZero ? 0 : -1;
                }
                return (0, new List<int>(), usedAt);
            }

            var runs = new List<IntRange>?[gainCount];
            var hit = new bool[m + 1];
            var at = new List<int>();

            for (int g = 0; g < gainCount; g++)
            {
                at.Clear();
                var ug = usable[g];
                for (int k = 0; k < ug.Count; k++)
                {
                    int x = ug[k];
                    if (x >= 0 && x <= m && !hit[x])
                    {
                        hit[x] = true;
                        at.Add(x);
                    }
                }
                for (int k = 0; k < at.Count; k++) hit[at[k]] = false;
                at.Sort();

                if (at.Count == 0) { usedAt[g] = -1; continue; }
                if (at[0] == 0) { usedAt[g] = 0; continue; }
                if (at[at.Count - 1] == m) { usedAt[g] = m; continue; }

                var rs = new List<IntRange>();
                int lo = at[0];
                int hi = at[0];
                for (int k = 1; k < at.Count; k++)
                {
                    if (at[k] == hi + 1)
                    {
                        hi = at[k];
                        continue;
                    }
                    rs.Add(new IntRange(lo, hi));
                    lo = hi = at[k];
                }
                rs.Add(new IntRange(lo, hi));
                runs[g] = rs;
            }

            hit[m] = true;
            for (int g = 0; g < gainCount; g++)
            {
                var rs = runs[g];
                if (rs == null) continue;
                for (int r = 0; r < rs.Count; r++)
                {
                    for (int k = rs[r].Lo; k <= rs[r].Hi; k++) hit[k] = true;
                }
            }

            var idxList = new List<int>();
            for (int k = 1; k <= m; k++)
            {
                if (hit[k]) idxList.Add(k);
            }
            int[] idx = idxList.ToArray();
            int c = idx.Length;
            var pos = new int[m + 1];
            for (int q = 0; q < c; q++) pos[idx[q]] = q;
            var priceCache = new int[(c + 1) * c];

            int SegPrice(int i, int j)
            {
                int slot = (i == 0 ? c : pos[i]) * c + pos[j];
                int p = priceCache[slot];
                if (p == 0)
                {
                    p = ((units(i, j) + 3) >> 2) + 1;
                    priceCache[slot] = p;
                }
                return p - 1;
            }

            var multi = new List<int>();
            var pick = new int[gainCount];
            for (int g = 0; g < gainCount; g++)
            {
                var rs = runs[g];
                if (rs == null) continue;
                pick[g] = rs.Count - 1;
                if (rs.Count > 1) multi.Add(g);
            }

            bool hasBest = false;
            int bestSlv = int.MaxValue;
            int bestMoves = int.MaxValue;
            List<int>? bestStops = null;
            int[]? bestPick = null;

            for (int combo = 0; combo < RunCombosMax; combo++)
            {
                RunSuffixDp(m, idx, SegPrice, runs, pick, out int slv, out int moves, out List<int> stops);
                if (!hasBest || slv < bestSlv
                    || (slv == bestSlv && (moves < bestMoves || (moves == bestMoves && IsLaterStopList(stops, bestStops!)))))
                {
                    hasBest = true;
                    bestSlv = slv;
                    bestMoves = moves;
                    bestStops = stops;
                    bestPick = (int[])pick.Clone();
                }

                int d = 0;
                for (; d < multi.Count; d++)
                {
                    int g = multi[d];
                    if (pick[g] > 0)
                    {
                        pick[g]--;
                        break;
                    }
                    pick[g] = runs[g]!.Count - 1;
                }
                if (d == multi.Count) break;
            }

            for (int g = 0; g < gainCount; g++)
            {
                var rs = runs[g];
                if (rs == null) continue;
                int lo = rs[bestPick![g]].Lo;
                int chosen = m;
                for (int k = 0; k < bestStops!.Count; k++)
                {
                    if (bestStops[k] >= lo) { chosen = bestStops[k]; break; }
                }
                usedAt[g] = chosen;
            }

            return (bestSlv, bestStops ?? new List<int>(), usedAt);
        }

        private readonly struct IntRange
        {
            internal readonly int Lo;
            internal readonly int Hi;

            internal IntRange(int lo, int hi)
            {
                Lo = lo;
                Hi = hi;
            }
        }

        private static bool IsLaterStopList(List<int> a, List<int> b)
        {
            int count = Math.Min(a.Count, b.Count);
            for (int k = 0; k < count; k++)
            {
                if (a[k] != b[k]) return a[k] > b[k];
            }
            return false;
        }

        private static void RunSuffixDp(int m, int[] idx, Func<int, int, int> seg,
            List<IntRange>?[] runs, int[] pick, out int totalSlv, out int totalMoves, out List<int> stops)
        {
            int c = idx.Length;
            var bestSlv = new int[c + 1];
            var bestMoves = new int[c + 1];
            var next = new int[c + 1];
            bestSlv[c - 1] = 0;
            bestMoves[c - 1] = 0;
            next[c - 1] = -1;

            for (int p = c - 2; p >= -1; p--)
            {
                int i = p < 0 ? 0 : idx[p];
                int limit = m;
                for (int g = 0; g < runs.Length; g++)
                {
                    var rs = runs[g];
                    if (rs != null && rs[pick[g]].Lo > i)
                    {
                        int hi = rs[pick[g]].Hi;
                        if (hi < limit) limit = hi;
                    }
                }

                int bSlv = int.MaxValue;
                int bMoves = int.MaxValue;
                int nx = -1;
                for (int q = p + 1; q < c && idx[q] <= limit; q++)
                {
                    int candSlv = bestSlv[q] + seg(i, idx[q]);
                    int candMoves = bestMoves[q] + 1;
                    if (candSlv < bSlv || (candSlv == bSlv && candMoves <= bMoves))
                    {
                        bSlv = candSlv;
                        bMoves = candMoves;
                        nx = q;
                    }
                }

                int slot = p < 0 ? c : p;
                bestSlv[slot] = bSlv;
                bestMoves[slot] = bMoves;
                next[slot] = nx;
            }

            stops = new List<int>();
            for (int p = next[c]; p >= 0 && p < c; p = next[p])
            {
                stops.Add(idx[p]);
                if (idx[p] == m) break;
            }
            totalSlv = bestSlv[c];
            totalMoves = bestMoves[c];
        }

        private sealed class SweepGainCandidate
        {
            internal int Node;
            internal BoardKind Kind;
            internal int MatchedItemId;
            internal List<int> Usable;
            internal bool OnRoute;

            internal SweepGainCandidate(int node, BoardKind kind, List<int> usable, bool onRoute)
            {
                Node = node;
                Kind = kind;
                MatchedItemId = 0;
                Usable = usable;
                OnRoute = onRoute;
            }
        }

        private readonly struct SimMoveSeg
        {
            internal readonly int Node;
            internal readonly int[] Path;
            internal readonly int[] Links;
            internal readonly int SlvCost;

            internal SimMoveSeg(int node, int[] path, int[] links, int slvCost)
            {
                Node = node;
                Path = path;
                Links = links;
                SlvCost = slvCost;
            }
        }

        /// <summary>
        /// Plans a forward sweep for <paramref name="chr"/> to <paramref name="target"/>: activates every unactivated
        /// basic gain (stat or ability) ON or ADJACENT to the route in forward order using ordinary activator spheres
        /// only. Strictly skips Level Locks and never crosses locks.
        /// When <paramref name="stopBeforeSkipped"/> is true and stock runs short, the sweep halts right before the
        /// first skipped node (activating only earlier gains while preserving full-route <see cref="SweepPlan.SphereNeeds"/>
        /// so short spheres remain visible).
        /// </summary>
        internal static SweepPlan PlanSweep(SphereGridBoard board, int chr, int target,
            bool standOnTarget = true, bool leaveDark = true, bool stopBeforeSkipped = false)
        {
            board.RebuildAdjacencyIfNeeded();
            int slvHave = chr >= 0 && chr < SphereGridBoard.MaxCharacters ? (int)board.Characters[chr].SlvAvail : 0;

            var basePlan = new SweepPlan
            {
                Reachable = false,
                CanAfford = false,
                Chr = chr,
                Target = target,
                SlvHave = slvHave,
            };

            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters)
            {
                basePlan.Refusal = "Invalid character";
                return basePlan;
            }
            if (!board.IsJoined(chr))
            {
                basePlan.Refusal = "Character has not joined";
                return basePlan;
            }
            if (target < 0 || target >= board.NodeCount || !board.Nodes[target].Valid)
            {
                basePlan.Refusal = "No node at target";
                return basePlan;
            }

            int home = board.Characters[chr].Node;
            if (home < 0 || home >= board.NodeCount)
            {
                basePlan.Refusal = "Character position is out of range";
                return basePlan;
            }

            // Plan Move route with lifted S.Lv so we can still price the route (and check short-landing affordability)
            // while strictly refusing lock walls / disconnected targets.
            int liftedSlv = Math.Max(slvHave, Math.Max(1, board.NodeCount) * 4);
            MovePlan mp = PlanMove(board, chr, target, null, home, liftedSlv);
            if (!mp.Reachable)
            {
                basePlan.Refusal = mp.Refusal;
                return basePlan;
            }

            int[] fullRoute = mp.Path;
            int[] fullRouteLinks = mp.PathLinks;
            int fullM = fullRoute.Length - 1;

            // Ordinary basic activators sorted by Count descending, then ItemId ascending (matching ff33).
            List<BoardSphere> catalog = BuildOrdinaryCatalog(board);

            // Collect every basic unactivated gain ON or ADJACENT to every node along fullRoute in forward order.
            var gains = new List<SweepGainCandidate>();
            var seen = new HashSet<int>();
            var onRouteSet = new HashSet<int>();
            for (int i = 0; i <= fullM; i++) onRouteSet.Add(fullRoute[i]);

            for (int i = 0; i <= fullM; i++)
            {
                int u = fullRoute[i];
                TryCollectGain(board, chr, u, fullRoute, onRouteSet, seen, gains);
                int deg = board.NeighborLinkCount(u);
                for (int k = 0; k < deg; k++)
                {
                    int linkIdx = board.NeighborLinkAt(u, k);
                    int nb = board.OtherEnd(linkIdx, u);
                    if (nb >= 0) TryCollectGain(board, chr, nb, fullRoute, onRouteSet, seen, gains);
                }
            }

            // Match each gain to an ordinary activator in forward order, tracking remaining stock.
            var remaining = new Dictionary<int, int>();
            var heldByItem = new Dictionary<int, int>();
            for (int i = 0; i < catalog.Count; i++)
            {
                int id = catalog[i].ItemId;
                remaining[id] = catalog[i].Count;
                heldByItem[id] = catalog[i].Count;
            }

            var needByItem = new Dictionary<int, int>();
            var lightable = new List<int>();
            var skippedBase = new List<SweepSkipped>();
            int firstSkippedGainIdx = -1;

            for (int g = 0; g < gains.Count; g++)
            {
                SweepGainCandidate cand = gains[g];
                int fitWithStock = -1;
                int fitAny = -1;
                for (int s = 0; s < catalog.Count; s++)
                {
                    if ((catalog[s].Activates & cand.Kind.Bits) == 0) continue;
                    int id = catalog[s].ItemId;
                    if (fitAny < 0) fitAny = id;
                    if (remaining[id] > 0) { fitWithStock = id; break; }
                }

                if (fitAny < 0)
                {
                    if (firstSkippedGainIdx < 0) firstSkippedGainIdx = g;
                    skippedBase.Add(new SweepSkipped(cand.Node, 0, "No ordinary sphere fits"));
                    continue;
                }

                int chosenId = fitWithStock >= 0 ? fitWithStock : fitAny;
                if (needByItem.TryGetValue(chosenId, out int curNeed)) needByItem[chosenId] = curNeed + 1;
                else needByItem[chosenId] = 1;

                if (fitWithStock < 0)
                {
                    if (firstSkippedGainIdx < 0) firstSkippedGainIdx = g;
                    skippedBase.Add(new SweepSkipped(cand.Node, chosenId, "Out of spheres"));
                    continue;
                }

                remaining[chosenId] = remaining[chosenId] - 1;
                cand.MatchedItemId = chosenId;
                lightable.Add(g);
            }

            var sphereNeeds = new List<SweepSphereNeed>();
            foreach (var kv in needByItem)
            {
                int held = heldByItem.TryGetValue(kv.Key, out int h) ? h : 0;
                sphereNeeds.Add(new SweepSphereNeed(kv.Key, kv.Value, held));
            }
            sphereNeeds.Sort((a, b) => a.ItemId.CompareTo(b.ItemId));

            // Precompute game_units pricing closure from initial board state.
            int[] homeCost = Walk(board, chr, int.MaxValue, null, home);
            Func<int, int, int> units = BuildGameUnits(board, chr, fullRoute, fullRouteLinks, homeCost);
            int oneMoveFullSlv = fullM > 0 ? ((units(0, fullM) + 3) >> 2) : 0;

            if (skippedBase.Count > 0 && !leaveDark)
            {
                basePlan.Reachable = true;
                basePlan.CanAfford = false;
                basePlan.Route = fullRoute;
                basePlan.RouteLinks = fullRouteLinks;
                basePlan.OneMoveSlv = oneMoveFullSlv;
                basePlan.SphereNeeds.AddRange(sphereNeeds);
                basePlan.SkippedDark.AddRange(skippedBase);
                basePlan.Refusal = string.Format(CultureInfo.InvariantCulture,
                    "Short of spheres ({0} node(s) skipped)", skippedBase.Count);
                return basePlan;
            }

            if (skippedBase.Count > 0 && stopBeforeSkipped && firstSkippedGainIdx >= 0)
            {
                SweepGainCandidate firstSkip = gains[firstSkippedGainIdx];
                int haltIdx = Math.Clamp(firstSkip.Usable[0], 0, fullM);
                int haltNode = fullRoute[haltIdx];
                int firstSkipItem = skippedBase[0].SphereItemId;

                var keptLightable = new List<int>(lightable.Count);
                for (int k = 0; k < lightable.Count; k++)
                {
                    if (lightable[k] < firstSkippedGainIdx)
                        keptLightable.Add(lightable[k]);
                }

                if (keptLightable.Count == 0)
                {
                    basePlan.Reachable = true;
                    basePlan.CanAfford = false;
                    basePlan.HaltedBeforeSkip = true;
                    basePlan.HaltNode = haltNode;
                    basePlan.FirstSkippedNode = firstSkip.Node;
                    basePlan.FirstSkippedSphereItemId = firstSkipItem;
                    basePlan.Route = fullRoute;
                    basePlan.RouteLinks = fullRouteLinks;
                    basePlan.OneMoveSlv = oneMoveFullSlv;
                    basePlan.SphereNeeds.AddRange(sphereNeeds);
                    basePlan.SkippedDark.AddRange(skippedBase);
                    basePlan.Refusal = "Stops before skipped node (short of spheres)";
                    return basePlan;
                }

                SweepPlan halted = SimulateSweep(board, chr, haltNode, home, slvHave, liftedSlv, fullRoute,
                    fullRouteLinks, haltIdx, units, gains, keptLightable, sphereNeeds, skippedBase, heldByItem);
                halted.Target = target;
                halted.HaltedBeforeSkip = true;
                halted.HaltNode = haltNode;
                halted.FirstSkippedNode = firstSkip.Node;
                halted.FirstSkippedSphereItemId = firstSkipItem;

                if (!string.IsNullOrEmpty(halted.Refusal))
                {
                    halted.CanAfford = false;
                    return halted;
                }

                halted.Reachable = true;
                if (halted.TotalSlv <= slvHave)
                {
                    halted.CanAfford = true;
                    halted.Refusal = "";
                }
                else
                {
                    halted.CanAfford = false;
                    halted.Refusal = string.Format(CultureInfo.InvariantCulture,
                        "Needs {0} S.Lv (have {1})", halted.TotalSlv, slvHave);
                }
                return halted;
            }

            SweepPlan landing = SimulateSweep(board, chr, target, home, slvHave, liftedSlv, fullRoute, fullRouteLinks,
                fullM, units, gains, lightable, sphereNeeds, skippedBase, heldByItem);
            SweepPlan best = landing;

            if (!standOnTarget && fullM > 0 && string.IsNullOrEmpty(landing.Refusal)
                && IsTargetInLightable(gains, lightable, target))
            {
                int mMin = 0;
                for (int k = 0; k < lightable.Count; k++)
                {
                    int firstUsable = gains[lightable[k]].Usable[0];
                    if (firstUsable > mMin) mMin = firstUsable;
                }
                for (int k = fullM - 1; k >= mMin; k--)
                {
                    SweepPlan candidate = SimulateSweep(board, chr, target, home, slvHave, liftedSlv, fullRoute,
                        fullRouteLinks, k, units, gains, lightable, sphereNeeds, skippedBase, heldByItem);
                    if (string.IsNullOrEmpty(candidate.Refusal) && candidate.TotalSlv < best.TotalSlv)
                        best = candidate;
                }
            }

            if (!string.IsNullOrEmpty(best.Refusal))
            {
                best.CanAfford = false;
                return best;
            }

            best.Reachable = true;
            if (best.TotalSlv <= slvHave)
            {
                best.CanAfford = true;
                best.Refusal = "";
            }
            else
            {
                best.CanAfford = false;
                best.Refusal = string.Format(CultureInfo.InvariantCulture,
                    "Needs {0} S.Lv (have {1})", best.TotalSlv, slvHave);
            }
            return best;
        }

        private static bool IsTargetInLightable(List<SweepGainCandidate> gains, List<int> lightable, int target)
        {
            for (int k = 0; k < lightable.Count; k++)
            {
                if (gains[lightable[k]].Node == target) return true;
            }
            return false;
        }

        private static List<BoardSphere> BuildOrdinaryCatalog(SphereGridBoard board)
        {
            var list = new List<BoardSphere>(board.SphereCount);
            for (int i = 0; i < board.SphereCount; i++)
            {
                BoardSphere sp = board.Spheres[i];
                if (IsOrdinaryActivator(sp)) list.Add(sp);
            }
            list.Sort((a, b) =>
            {
                int c = b.Count.CompareTo(a.Count);
                return c != 0 ? c : a.ItemId.CompareTo(b.ItemId);
            });
            return list;
        }

        private static void TryCollectGain(SphereGridBoard board, int chr, int node, int[] route,
            HashSet<int> onRouteSet, HashSet<int> seen, List<SweepGainCandidate> gains)
        {
            if (!seen.Add(node)) return;
            if (!HasBasicGain(board, chr, node, out BoardKind info)) return;

            var usable = new List<int>(4);
            for (int idx = 0; idx < route.Length; idx++)
            {
                if (route[idx] == node || board.AreLinked(route[idx], node)) usable.Add(idx);
            }
            if (usable.Count == 0) return;

            gains.Add(new SweepGainCandidate(node, info, usable, onRouteSet.Contains(node)));
        }

        private static Func<int, int, int> BuildGameUnits(SphereGridBoard board, int chr, int[] route,
            int[] routeLinks, int[] homeCost)
        {
            byte chrBit = (byte)(1 << chr);
            int m = routeLinks.Length;
            int[] suffix = new int[route.Length];
            for (int k = m - 1; k >= 0; k--)
            {
                int step = (board.Links[routeLinks[k]].Travelled & chrBit) != 0 ? 1 : 4;
                suffix[k] = suffix[k + 1] + step;
            }

            var cache = new Dictionary<int, int[]>();
            return (int i, int j) =>
            {
                if (i == 0) return homeCost[route[j]];
                if (!cache.TryGetValue(i, out int[]? d))
                {
                    d = Walk(board, chr, suffix[i], null, route[i]);
                    cache[i] = d;
                }
                int v = d[route[j]];
                return v == int.MaxValue ? suffix[i] - suffix[j] : v;
            };
        }

        private static SweepPlan SimulateSweep(SphereGridBoard board, int chr, int target, int home, int slvHave,
            int liftedSlv, int[] fullRoute, int[] fullRouteLinks, int m, Func<int, int, int> units,
            List<SweepGainCandidate> gains, List<int> lightable, List<SweepSphereNeed> sphereNeeds,
            List<SweepSkipped> skippedBase, Dictionary<int, int> initialHeld)
        {
            int[] route = new int[m + 1];
            Array.Copy(fullRoute, route, m + 1);
            int[] routeLinks = m > 0 ? new int[m] : Array.Empty<int>();
            if (m > 0) Array.Copy(fullRouteLinks, routeLinks, m);

            var plan = new SweepPlan
            {
                Reachable = true,
                CanAfford = false,
                Chr = chr,
                Target = target,
                Route = route,
                RouteLinks = routeLinks,
                OneMoveSlv = m > 0 ? ((units(0, m) + 3) >> 2) : 0,
                SlvHave = slvHave,
            };
            plan.SphereNeeds.AddRange(sphereNeeds);
            plan.SkippedDark.AddRange(skippedBase);

            var usable = new List<List<int>>(lightable.Count);
            for (int k = 0; k < lightable.Count; k++) usable.Add(gains[lightable[k]].Usable);

            var dpRes = PlanStopsPriced(m, units, usable);
            var atIndex = new SortedDictionary<int, List<int>>();
            for (int k = 0; k < lightable.Count; k++)
            {
                int idx = dpRes.UsedAt[k] < 0 ? m : dpRes.UsedAt[k];
                if (!atIndex.TryGetValue(idx, out List<int>? list))
                {
                    list = new List<int>();
                    atIndex[idx] = list;
                }
                list.Add(lightable[k]);
            }

            var standIndices = new SortedSet<int>(dpRes.Stops);
            standIndices.Add(m);
            foreach (int idx in atIndex.Keys) standIndices.Add(idx);

            // Evolving simulation state (never touches live board arrays).
            var simTravelled = new byte[board.LinkCount];
            for (int j = 0; j < board.LinkCount; j++) simTravelled[j] = board.Links[j].Travelled;
            var simAct = new byte[board.NodeCount];
            for (int i = 0; i < board.NodeCount; i++) simAct[i] = board.Nodes[i].ActMask;
            var simStock = new Dictionary<int, int>(initialHeld);
            byte chrBit = (byte)(1 << chr);

            int simHome = home;
            int spent = 0;
            int splits = 0;
            int cur = 0;

            foreach (int idx in standIndices)
            {
                var segs = new List<SimMoveSeg>();
                if (idx > cur)
                {
                    MovePlan seg = PlanMove(board, chr, route[idx], simTravelled, simHome, liftedSlv);
                    if (seg.Reachable && PathMatchesSlice(seg.Path, route, cur, idx))
                    {
                        segs.Add(new SimMoveSeg(route[idx], seg.Path, seg.PathLinks, seg.SlvCost));
                    }
                    else
                    {
                        splits++;
                        var oneTrav = (byte[])simTravelled.Clone();
                        int oneHome = simHome;
                        for (int k = cur + 1; k <= idx; k++)
                        {
                            MovePlan hop = PlanMove(board, chr, route[k], oneTrav, oneHome, liftedSlv);
                            if (!hop.Reachable || hop.Path.Length != 2
                                || hop.Path[0] != route[k - 1] || hop.Path[1] != route[k])
                            {
                                plan.SplitSegments = splits;
                                plan.TotalSlv = spent;
                                plan.Refusal = string.Format(CultureInfo.InvariantCulture,
                                    "Game would not walk route #{0} -> #{1}", route[k - 1], route[k]);
                                return plan;
                            }
                            segs.Add(new SimMoveSeg(route[k], hop.Path, hop.PathLinks, hop.SlvCost));
                            for (int l = 0; l < hop.PathLinks.Length; l++)
                                oneTrav[hop.PathLinks[l]] |= chrBit;
                            oneHome = route[k];
                        }
                    }
                }

                for (int s = 0; s < segs.Count; s++)
                {
                    SimMoveSeg seg = segs[s];
                    for (int l = 0; l < seg.Links.Length; l++)
                        simTravelled[seg.Links[l]] |= chrBit;
                    simHome = seg.Node;
                    spent += seg.SlvCost;
                    if (seg.Node != route[idx])
                    {
                        plan.Stops.Add(new SweepStop(seg.Node, seg.Path, seg.SlvCost));
                    }
                }

                int[] finalPath = segs.Count > 0 ? segs[segs.Count - 1].Path : new int[] { route[idx] };
                int finalSlv = segs.Count > 0 ? segs[segs.Count - 1].SlvCost : 0;
                var stop = new SweepStop(route[idx], finalPath, finalSlv);

                if (atIndex.TryGetValue(idx, out List<int>? gainsHere))
                {
                    for (int i = 0; i < gainsHere.Count; i++)
                    {
                        SweepGainCandidate cand = gains[gainsHere[i]];
                        int itemId = cand.MatchedItemId;
                        bool inRange = cand.Node == simHome || board.AreLinked(simHome, cand.Node);
                        bool hasStock = simStock.TryGetValue(itemId, out int rem) && rem > 0;
                        bool stillGain = HasBasicGain(board, chr, cand.Node, out BoardKind liveInfo, simAct);
                        if (!inRange || !hasStock || !stillGain)
                        {
                            plan.SkippedDark.Add(new SweepSkipped(cand.Node, itemId, "Not activatable at stop"));
                            continue;
                        }

                        var light = new SweepLight(cand.Node, itemId, route[idx], cand.OnRoute, liveInfo.EffectLabel());
                        stop.Lights.Add(light);
                        plan.AllLights.Add(light);
                        simAct[cand.Node] |= chrBit;
                        simStock[itemId] = rem - 1;
                    }
                }

                if (stop.Lights.Count > 0 || idx == m || segs.Count > 0)
                    plan.Stops.Add(stop);

                cur = idx;
            }

            plan.TotalSlv = spent;
            plan.SplitSegments = splits;
            return plan;
        }

        private static bool PathMatchesSlice(int[] path, int[] route, int startIdx, int endIdx)
        {
            int expectedLen = endIdx - startIdx + 1;
            if (path.Length != expectedLen) return false;
            for (int k = 0; k < expectedLen; k++)
            {
                if (path[k] != route[startIdx + k]) return false;
            }
            return true;
        }

        /// <summary>
        /// True when <paramref name="targetNode"/> is on or linked to <paramref name="chr"/>'s current node, holds an
        /// unactivated basic gain (never a lock), and an ordinary activator sphere with Count &gt; 0 fits it.
        /// </summary>
        internal static bool TryPlanActivateNow(SphereGridBoard board, int chr, int targetNode, out int sphereItemId)
        {
            sphereItemId = 0;
            board.RebuildAdjacencyIfNeeded();
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || !board.IsJoined(chr)) return false;
            if (targetNode < 0 || targetNode >= board.NodeCount) return false;

            int home = board.Characters[chr].Node;
            if (targetNode != home && !board.AreLinked(home, targetNode)) return false;
            if (!HasBasicGain(board, chr, targetNode, out BoardKind info)) return false;

            int bestItem = 0;
            int bestCount = 0;
            for (int i = 0; i < board.SphereCount; i++)
            {
                BoardSphere sp = board.Spheres[i];
                if (!IsOrdinaryActivator(sp) || sp.Count == 0) continue;
                if ((sp.Activates & info.Bits) == 0) continue;
                if (sp.Count > bestCount || (sp.Count == bestCount && (bestItem == 0 || sp.ItemId < bestItem)))
                {
                    bestCount = sp.Count;
                    bestItem = sp.ItemId;
                }
            }

            if (bestItem == 0) return false;
            sphereItemId = bestItem;
            return true;
        }

        /// <summary>
        /// Whether sphere <paramref name="itemId"/> can land on <paramref name="node"/> for <paramref name="chr"/>:
        /// the sphere's kind against the node's kind and activation, the question the game asks before it accepts a
        /// confirm. A reachable cursor node is not enough (a lock for a power sphere, a node already activated).
        /// <paramref name="why"/> is a short toast when it cannot.
        /// </summary>
        internal static bool SphereCanLand(SphereGridBoard board, int chr, int itemId, int node, out string why)
        {
            why = "";
            if (board == null || node < 0 || node >= board.NodeCount || !board.Nodes[node].Valid)
            {
                why = "Node is not a valid target";
                return false;
            }
            if (!board.TryFindSphere(itemId, out int sphereIndex) || board.Spheres[sphereIndex].Count <= 0)
            {
                why = "Sphere is not held";
                return false;
            }
            if (!board.TryGetExactKind(board.Nodes[node].Kind, out BoardKind info))
            {
                why = "Unknown node";
                return false;
            }

            BoardSphere sp = board.Spheres[sphereIndex];
            bool activated = chr >= 0 && chr < SphereGridBoard.MaxCharacters && board.Nodes[node].IsActivatedBy(chr);

            if (sp.IsKeySphere)
            {
                if (!info.IsLock)
                {
                    why = "Key sphere only opens a lock";
                    return false;
                }
                if (info.LockLevel != sp.Special)
                {
                    why = info.LockLevel >= 1 && info.LockLevel <= 4
                        ? string.Format(CultureInfo.InvariantCulture, "Needs a Lv.{0} Key", info.LockLevel)
                        : "Unknown lock";
                    return false;
                }
                return true;
            }

            if (sp.IsEmptyNodeFillSphere)
            {
                if (!info.IsEmpty || info.Glyph != 0x01)
                {
                    why = "That sphere only fills an empty node";
                    return false;
                }
                return true;
            }

            // Clear (sphere.bin special 23): removes a node this character has already activated.
            if (sp.Behaviour == 2 && sp.Special == 23)
            {
                if (!activated)
                {
                    why = "Nothing to clear here";
                    return false;
                }
                return true;
            }

            // Return / Friend / Teleport / Warp: a move, not a kind match. Any node the cursor can rest on is legal.
            if (sp.Behaviour == 2 && sp.Special >= 12 && sp.Special <= 15)
                return true;

            if (sp.Behaviour == 1 || sp.IsOrdinaryActivator)
            {
                if (info.IsLock)
                {
                    why = "This sphere cannot open a lock";
                    return false;
                }
                if (info.IsEmpty)
                {
                    why = "This sphere cannot fill an empty node";
                    return false;
                }
                if (activated)
                {
                    why = "Already activated";
                    return false;
                }
                // Ordinary activators must match the node's stat or ability bits. Other behaviour-1 spheres (Master,
                // Skill, attribute) refuse a recorded mask that does not overlap; an empty mask is not a known rule.
                if (sp.IsOrdinaryActivator && (sp.Activates & info.Bits) == 0)
                {
                    why = "Sphere does not match this node";
                    return false;
                }
                if (!sp.IsOrdinaryActivator && sp.Activates != 0 && (sp.Activates & info.Bits) == 0)
                {
                    why = "Sphere does not match this node";
                    return false;
                }
                return true;
            }

            return true;
        }

        /// <summary>
        /// Evaluates whether <paramref name="chr"/> can remove a Level Lock at <paramref name="targetNode"/> right
        /// now using a held Key Sphere (<see cref="BoardSphere.Special"/> == lock level 1..4), or returns the exact
        /// reason why not (not adjacent, missing Key Sphere, unknown lock, or character not joined).
        /// </summary>
        internal static LockActivationPlan EvaluateLockActivation(SphereGridBoard board, int chr, int targetNode)
        {
            board.RebuildAdjacencyIfNeeded();
            if (targetNode < 0 || targetNode >= board.NodeCount || !board.Nodes[targetNode].Valid)
                return new LockActivationPlan(false, false, false, 0, 0, 0, "");
            if (!board.TryGetKind(board.Nodes[targetNode].Kind, out BoardKind info) || !info.IsLock)
                return new LockActivationPlan(false, false, false, 0, 0, 0, "");

            int lockLevel = info.LockLevel;
            int keyItemId = 0;
            int heldCount = 0;
            if (lockLevel >= 1 && lockLevel <= 4)
            {
                for (int i = 0; i < board.SphereCount; i++)
                {
                    BoardSphere sp = board.Spheres[i];
                    if (!sp.IsKeySphere || sp.Special != lockLevel) continue;
                    if (keyItemId == 0 || sp.Count > heldCount || (sp.Count == heldCount && sp.ItemId < keyItemId))
                    {
                        keyItemId = sp.ItemId;
                        heldCount = sp.Count;
                    }
                }
            }

            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || !board.IsJoined(chr))
                return new LockActivationPlan(true, false, false, lockLevel, keyItemId, heldCount, "Character has not joined");

            int home = board.Characters[chr].Node;
            bool adjacent = targetNode == home || board.AreLinked(home, targetNode);

            if (lockLevel < 1 || lockLevel > 4)
                return new LockActivationPlan(true, false, adjacent, 0, 0, 0, "Unknown lock");
            if (!adjacent)
                return new LockActivationPlan(true, false, false, lockLevel, keyItemId, heldCount, "Not adjacent");
            if (keyItemId == 0 || heldCount <= 0)
            {
                string reason = string.Format(CultureInfo.InvariantCulture, "Need Lv.{0} Key", lockLevel);
                return new LockActivationPlan(true, false, true, lockLevel, keyItemId, heldCount, reason);
            }

            return new LockActivationPlan(true, true, true, lockLevel, keyItemId, heldCount, "");
        }

        /// <summary>
        /// True when <paramref name="targetNode"/> is an Empty node on or linked to <paramref name="chr"/>'s current node.
        /// </summary>
        internal static bool IsEmptyNodeInRange(SphereGridBoard board, int chr, int targetNode)
        {
            board.RebuildAdjacencyIfNeeded();
            if (chr < 0 || chr >= SphereGridBoard.MaxCharacters || !board.IsJoined(chr)) return false;
            if (targetNode < 0 || targetNode >= board.NodeCount || !board.Nodes[targetNode].Valid) return false;
            if (!board.TryGetKind(board.Nodes[targetNode].Kind, out BoardKind info) || !info.IsEmpty || info.Glyph != 0x01) return false;
            int home = board.Characters[chr].Node;
            return targetNode == home || board.AreLinked(home, targetNode);
        }

        /// <summary>
        /// Collects all held (<c>Count &gt; 0</c>) fill spheres usable on an adjacent or current Empty node
        /// (HP, MP, Strength, Defense, Magic, Magic Def, Agility, Evasion, Accuracy, Luck — never Clear, Key, or
        /// ordinary activators) into <paramref name="dst"/> in deterministic HUD stat order.
        /// </summary>
        internal static int CollectEmptyNodeFillSpheres(SphereGridBoard board, int chr, int targetNode,
            SphereStockEntry[] dst)
        {
            if (board == null || dst == null || dst.Length == 0) return 0;
            if (!IsEmptyNodeInRange(board, chr, targetNode)) return 0;

            int count = 0;
            int n = Math.Min(board.SphereCount, SphereGridBoard.MaxSpheres);
            for (int i = 0; i < n && count < dst.Length; i++)
            {
                BoardSphere sp = board.Spheres[i];
                if (sp.Count == 0 || !sp.IsEmptyNodeFillSphere) continue;
                if (!SphereGridStock.TryGetEmptyFillVisual(sp.Special, out byte order, out UnityEngine.Color col))
                    continue;
                dst[count++] = new SphereStockEntry
                {
                    Sphere = sp,
                    Group = SphereStockGroup.Attribute,
                    GroupOrder = order,
                    Color = col,
                };
            }

            for (int i = 1; i < count; i++)
            {
                SphereStockEntry cur = dst[i];
                int j = i - 1;
                while (j >= 0 && (dst[j].GroupOrder > cur.GroupOrder
                    || (dst[j].GroupOrder == cur.GroupOrder && dst[j].Sphere.ItemId > cur.Sphere.ItemId)))
                {
                    dst[j + 1] = dst[j];
                    j--;
                }
                dst[j + 1] = cur;
            }
            return count;
        }

        private static readonly ushort[] s_hudStatBits = new ushort[]
        {
            0x0100, // HP
            0x0200, // MP
            0x0001, // Strength
            0x0002, // Defense
            0x0004, // Magic
            0x0008, // Magic Def
            0x0010, // Agility
            0x0020, // Luck
            0x0040, // Evasion
            0x0080, // Accuracy
        };

        private static readonly string[] s_hudStatNames = new string[]
        {
            "HP", "MP", "Strength", "Defense", "Magic", "Magic Def", "Agility", "Luck", "Evasion", "Accuracy",
        };

        /// <summary>
        /// Aggregates <paramref name="lights"/> by stat type (in HUD stat order) with total stat increments
        /// (e.g. "4× HP (+900)", "6× Defense (+15)"), followed by ability activations grouped by label.
        /// </summary>
        internal static List<SweepLightGroup> SummarizeSweepLights(SphereGridBoard board,
            IReadOnlyList<SweepLight> lights, Func<ushort, BoardKind, string>? abilityNameResolver = null)
        {
            var result = new List<SweepLightGroup>();
            if (board == null || lights == null || lights.Count == 0) return result;

            int[] statCounts = new int[s_hudStatBits.Length];
            int[] statTotals = new int[s_hudStatBits.Length];
            var abilityOrder = new List<string>();
            var abilityCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < lights.Count; i++)
            {
                int nodeIdx = lights[i].Node;
                if ((uint)nodeIdx >= (uint)board.NodeCount) continue;
                BoardNode nd = board.Nodes[nodeIdx];
                if (!board.TryGetKind(nd.Kind, out BoardKind kind)) continue;

                if (!kind.IsAbility && (kind.Bits & 0x03ff) != 0 && kind.Amount > 0)
                {
                    int slot = -1;
                    for (int s = 0; s < s_hudStatBits.Length; s++)
                    {
                        if ((kind.Bits & s_hudStatBits[s]) != 0) { slot = s; break; }
                    }
                    if (slot >= 0)
                    {
                        statCounts[slot]++;
                        statTotals[slot] += kind.DisplayAmount;
                        continue;
                    }
                }

                string label = abilityNameResolver != null ? abilityNameResolver(nd.Kind, kind) : kind.EffectLabel();
                if (string.IsNullOrEmpty(label)) label = "Ability";
                if (abilityCounts.TryGetValue(label, out int c))
                    abilityCounts[label] = c + 1;
                else
                {
                    abilityCounts[label] = 1;
                    abilityOrder.Add(label);
                }
            }

            for (int s = 0; s < s_hudStatBits.Length; s++)
            {
                if (statCounts[s] <= 0) continue;
                result.Add(new SweepLightGroup(false, s_hudStatBits[s], s_hudStatNames[s], statCounts[s], statTotals[s]));
            }

            for (int i = 0; i < abilityOrder.Count; i++)
            {
                string label = abilityOrder[i];
                result.Add(new SweepLightGroup(true, 0x0400, label, abilityCounts[label], 0));
            }

            return result;
        }

        /// <summary>Formats <see cref="SummarizeSweepLights"/> into a comma-separated summary string with no "+N more" truncation.</summary>
        internal static string FormatSweepSummary(SphereGridBoard board, IReadOnlyList<SweepLight> lights,
            Func<ushort, BoardKind, string>? abilityNameResolver = null)
        {
            List<SweepLightGroup> groups = SummarizeSweepLights(board, lights, abilityNameResolver);
            if (groups.Count == 0) return "";
            var sb = new System.Text.StringBuilder(groups.Count * 16);
            for (int i = 0; i < groups.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(groups[i].Format());
            }
            return sb.ToString();
        }

        /// <summary>
        /// Exact single-precision port of <c>AbmapFindNodeInDirection</c> (ff33 <c>GridCursor.find_in_direction</c>):
        /// nodes with <c>Kind != 0xffff</c> passing <paramref name="filter"/> whose offset satisfies
        /// <c>dot &gt; 0.5f</c> and <c>len &gt; 0f</c>; first strictly greatest <c>(float)(dot / ((double)len * len))</c> wins.
        /// </summary>
        internal static int FindNodeInDirection(SphereGridBoard board, float px, float py, float dx, float dy,
            Func<int, bool>? filter = null)
        {
            int found = -1;
            float best = 0f;
            int n = board.NodeCount;
            for (int i = 0; i < n; i++)
            {
                if (board.Nodes[i].Kind == 0xffff) continue;
                if (filter != null && !filter(i)) continue;
                float ox = board.Nodes[i].X - px;
                float oy = board.Nodes[i].Y - py;
                float dot = ox * dx + oy * dy;
                if (dot <= 0.5f) continue;
                float len = (float)Math.Sqrt(ox * ox + oy * oy);
                if (len <= 0f) continue;
                float score = (float)(dot / ((double)len * len));
                if (score > best)
                {
                    best = score;
                    found = i;
                }
            }
            return found;
        }

        /// <summary>Node nearest (<paramref name="px"/>, <paramref name="py"/>), first index on ties; -1 if none.</summary>
        internal static int FindNearestNode(SphereGridBoard board, float px, float py, Func<int, bool>? filter = null)
        {
            int found = -1;
            double best = double.MaxValue;
            int n = board.NodeCount;
            for (int i = 0; i < n; i++)
            {
                if (board.Nodes[i].Kind == 0xffff) continue;
                if (filter != null && !filter(i)) continue;
                double ox = board.Nodes[i].X - px;
                double oy = board.Nodes[i].Y - py;
                double d = ox * ox + oy * oy;
                if (d < best)
                {
                    best = d;
                    found = i;
                }
            }
            return found;
        }

        /// <summary>
        /// Shortest d-pad tap route from <paramref name="from"/> to <paramref name="to"/> using the exact cursor
        /// predictor: 4-axis cardinal BFS first, falling back to 8-direction (cardinal + diagonal) BFS if needed.
        /// Lane B417: with <paramref name="repeated"/>, every tap is planned for a game that repeats the key it was
        /// handed for a long frame (the cursor goes on from the first node in the same direction, by the game's own
        /// rule), so each step is two nodes long and the last one still ends on <paramref name="to"/>.
        /// </summary>
        internal static List<CursorTapStep>? TapGraphRoute(SphereGridBoard board, int from, int to,
            Func<int, bool>? filter = null, bool repeated = false)
        {
            return TapGraphBfs(board, from, to, filter, s_axisDirs, repeated)
                ?? TapGraphBfs(board, from, to, filter, s_allDirs, repeated);
        }

        /// <summary>
        /// Lane B417: the node the game's cursor lands on from <paramref name="from"/> with the key
        /// <paramref name="scan1"/>/<paramref name="scan2"/>: one lookup with the exact cursor predictor or, with
        /// <paramref name="repeated"/>, the same direction looked up again from the node just reached (FFX's own repeat
        /// of a key that a long frame kept down). -1 when nothing lies on that way.
        /// </summary>
        internal static int KeyLanding(SphereGridBoard board, int from, int scan1, int scan2, bool repeated,
            Func<int, bool>? filter = null)
        {
            if (from < 0 || from >= board.NodeCount) return -1;
            float dx = 0f, dy = 0f;
            if (scan1 == SphereGridDriver.ScanUp || scan2 == SphereGridDriver.ScanUp) dy -= 1f;
            if (scan1 == SphereGridDriver.ScanDown || scan2 == SphereGridDriver.ScanDown) dy += 1f;
            if (scan1 == SphereGridDriver.ScanLeft || scan2 == SphereGridDriver.ScanLeft) dx -= 1f;
            if (scan1 == SphereGridDriver.ScanRight || scan2 == SphereGridDriver.ScanRight) dx += 1f;
            int first = FindNodeInDirection(board, board.Nodes[from].X, board.Nodes[from].Y, dx, dy, filter);
            if (!repeated || first < 0) return first;
            int on = FindNodeInDirection(board, board.Nodes[first].X, board.Nodes[first].Y, dx, dy, filter);
            return on >= 0 ? on : first;
        }

        private static List<CursorTapStep>? TapGraphBfs(SphereGridBoard board, int from, int to,
            Func<int, bool>? filter, TapDir[] dirs, bool repeated)
        {
            int n = board.NodeCount;
            if (from < 0 || from >= n || to < 0 || to >= n) return null;
            if (from == to) return new List<CursorTapStep>();

            var prev = new int[n];
            var scan1 = new int[n];
            var scan2 = new int[n];
            var mids = new int[n];
            for (int i = 0; i < n; i++) prev[i] = -2;
            prev[from] = -1;

            var queue = new Queue<int>();
            queue.Enqueue(from);

            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                float ux = board.Nodes[u].X;
                float uy = board.Nodes[u].Y;
                for (int d = 0; d < dirs.Length; d++)
                {
                    TapDir dir = dirs[d];
                    int v = FindNodeInDirection(board, ux, uy, dir.Dx, dir.Dy, filter);
                    int mid = -1;
                    if (repeated && v >= 0)
                    {
                        // The game's own repeat: the same direction is looked up again from the node just reached.
                        int on = FindNodeInDirection(board, board.Nodes[v].X, board.Nodes[v].Y, dir.Dx, dir.Dy, filter);
                        if (on >= 0) { mid = v; v = on; }
                    }
                    if (v < 0 || prev[v] != -2) continue;
                    prev[v] = u;
                    scan1[v] = dir.Scan1;
                    scan2[v] = dir.Scan2;
                    mids[v] = mid;
                    if (v == to)
                    {
                        var steps = new List<CursorTapStep>();
                        for (int c = to; prev[c] >= 0; c = prev[c])
                            steps.Add(new CursorTapStep(scan1[c], scan2[c], prev[c], c, mids[c]));
                        steps.Reverse();
                        return steps;
                    }
                    queue.Enqueue(v);
                }
            }

            return null;
        }
    }
}
