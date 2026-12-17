#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.UI.SphereGrid
{
    internal enum AutoFillStop { NothingReachable, Levels, Stock }

    internal sealed class AutoFillPlan : SweepPlan
    {
        internal AutoFillStop Stop;
        internal int MissingItem;
        // Indexed by lock level (1..4). Keys are Use ops in Stops, not gains in AllLights.
        internal readonly int[] Locks = new int[5], Held = new int[5], KeysUsed = new int[5];
        internal readonly List<int> Opened = new List<int>();
        internal readonly List<ulong> Checkpoints = new List<ulong>();

        // Stable state only: cursor, camera, menu, VFX and selection flags change during a tap.
        internal static ulong Stamp(SphereGridBoard b, int chr, int pendingCost = 0)
        {
            ulong h = 14695981039346656037UL;
            void Add(int value) => h = unchecked((h ^ (uint)value) * 1099511628211UL);
            Add(b.GridKind); Add(b.JoinedMask); Add(b.NodeCount); Add(b.LinkCount); Add(b.SphereCount);
            Add(b.Characters[chr].Node); Add(b.Characters[chr].SlvAvail - pendingCost);
            for (int i = 0; i < b.NodeCount; i++) Add(b.Nodes[i].Kind | b.Nodes[i].ActMask << 16);
            for (int i = 0; i < b.LinkCount; i++)
            {
                var link = b.Links[i];
                Add(link.A | link.B << 16); Add(link.Travelled);
            }
            for (int i = 0; i < b.SphereCount; i++)
            {
                var sp = b.Spheres[i];
                Add(sp.ItemId | sp.Count << 16 | sp.Special << 24);
                Add(sp.Activates | sp.Behaviour << 16); Add(sp.Range);
            }
            return h;
        }
    }

    internal static partial class SphereGridPlanner
    {
        // The live reader reuses its arrays. Take the snapshot on the UI thread, never in the worker.
        internal static SphereGridBoard CopyBoard(SphereGridBoard board)
        {
            var copy = new SphereGridBoard();
            var bytes = new byte[SphereGridBoard.Bytes];
            copy.Parse(bytes, board.Encode(bytes));
            return copy;
        }

        internal static AutoFillPlan PlanAutoFill(SphereGridBoard board, int chr)
        {
            if (!board.IsJoined(chr) || BlocksMove(board, board.Characters[chr].Node))
                return new AutoFillPlan { Chr = chr, Refusal = "No character on the grid" };

            var allowed = new bool[board.NodeCount];
            var best = new FillSearch(board, chr, allowed).Run();
            for (int i = 0; i < board.NodeCount; i++)
            {
                if (!board.TryGetExactKind(board.Nodes[i].Kind, out var kind)) continue;
                int level = kind.LockLevel;
                allowed[i] = level > 0 && best.Held[level] >= best.Locks[level];
            }
            if (Array.IndexOf(allowed, true) < 0) return best;

            // Compare complete, budgeted runs, not just distances. Even a much shorter path is
            // not a reason to spend a key if the detour lights as many nodes. Try dropping each
            // used key independently, without introducing any new locks in the alternative.
            var keyed = new FillSearch(board, chr, allowed).Run();
            if (keyed.AllLights.Count <= best.AllLights.Count) return best;
            best = keyed;
            for (int i = 0; i < best.Opened.Count;)
            {
                Array.Clear(allowed, 0, allowed.Length);
                foreach (int node in best.Opened) allowed[node] = true;
                allowed[best.Opened[i]] = false;
                var around = new FillSearch(board, chr, allowed).Run();
                if (around.AllLights.Count >= best.AllLights.Count) { best = around; i = 0; }
                else i++;
            }
            return best;
        }


        /// <summary>
        /// B529 census: how many basic gains that Move &amp; Sweep (a forward <see cref="PlanSweep"/> pass)
        /// would take are left dark by <paramref name="plan"/> although they lie on or next to its route.
        /// A gain counts as left when it is still dark at the end of the plan, it lies on or next to a
        /// route node, and at the first route node where the walk could reach it an ordinary activator
        /// that fits it still had stock left (counting only the plan's own activations up to that node).
        /// Gains dark only because every fitting sphere ran out are not counted.
        /// </summary>
        internal static int AutoFillLeftOnRoute(SphereGridBoard board, int chr, AutoFillPlan plan)
        {
            if (plan == null || plan.Route == null || plan.Route.Length == 0) return 0;
            var lit = new HashSet<int>();
            foreach (var l in plan.AllLights) lit.Add(l.Node);
            var stock = new Dictionary<int, int>();
            for (int i = 0; i < board.SphereCount; i++)
                if (board.Spheres[i].IsOrdinaryActivator) stock[board.Spheres[i].ItemId] = board.Spheres[i].Count;
            // Plan activations grouped by the route index of the stand they were used from.
            var byRouteIdx = new Dictionary<int, List<SweepLight>>();
            var routeIdx = new Dictionary<int, int>();
            for (int i = 0; i < plan.Route.Length; i++)
                if (!routeIdx.ContainsKey(plan.Route[i])) routeIdx[plan.Route[i]] = i;
            foreach (var stop in plan.Stops)
            {
                int at = routeIdx.TryGetValue(stop.Node, out int ri) ? ri : plan.Route.Length - 1;
                if (!byRouteIdx.TryGetValue(at, out var list)) { list = new List<SweepLight>(); byRouteIdx[at] = list; }
                list.AddRange(stop.Lights);
            }
            var left = new HashSet<int>();
            var seen = new HashSet<int>();
            for (int i = 0; i < plan.Route.Length; i++)
            {
                int u = plan.Route[i];
                // Gains reachable from u with the stock state BEFORE this node's own activations.
                Consider(board, chr, u, lit, stock, seen, left);
                for (int k = 0; k < board.NeighborLinkCount(u); k++)
                    Consider(board, chr, board.OtherEnd(board.NeighborLinkAt(u, k), u), lit, stock, seen, left);
                if (byRouteIdx.TryGetValue(i, out var lights))
                    foreach (var l in lights)
                        if (stock.TryGetValue(l.SphereItemId, out int rem) && rem > 0) stock[l.SphereItemId] = rem - 1;
            }
            return left.Count;
        }

        private static void Consider(SphereGridBoard board, int chr, int node, HashSet<int> lit,
            Dictionary<int, int> stock, HashSet<int> seen, HashSet<int> left)
        {
            if (node < 0 || node >= board.NodeCount || !seen.Add(node)) return;
            if (lit.Contains(node)) return;
            if (!HasBasicGain(board, chr, node, out var info)) return;
            for (int i = 0; i < board.SphereCount; i++)
            {
                var sp = board.Spheres[i];
                if (!sp.IsOrdinaryActivator) continue;
                if ((sp.Activates & info.Bits) == 0) continue;
                if (stock.TryGetValue(sp.ItemId, out int rem) && rem > 0) { left.Add(node); return; }
            }
        }

        private sealed class FillSearch
        {
            private readonly SphereGridBoard _source, _sim;
            private readonly int _chr;
            private readonly AutoFillPlan _plan;
            private readonly List<int> _route = new List<int>(), _links = new List<int>();
            private readonly int[] _keyLevel, _gain, _parent, _cost, _seen, _used;
            private readonly IntMinHeap _heap;
            private int _stamp;
            private readonly ushort _empty;
            private int Home => _sim.Characters[_chr].Node;
            private int Left => _sim.Characters[_chr].SlvAvail;

            internal FillSearch(SphereGridBoard source, int chr, bool[] allowed)
            {
                _source = source;
                _sim = CopyBoard(source);
                _chr = chr;
                _plan = new AutoFillPlan { Chr = chr, SlvHave = Left };
                _route.Add(Home);
                int n = source.NodeCount;
                _keyLevel = new int[n]; _gain = new int[n]; _parent = new int[n]; _cost = new int[n];
                _seen = new int[n]; _used = new int[source.SphereCount]; _heap = new IntMinHeap(n);
                for (ushort k = 0; k < source.KindCount; k++)
                    if (source.Kinds[k].IsEmpty && source.Kinds[k].Glyph == 1) { _empty = k; break; }
                // Lane B515: the lock/key census lives in SphereGridPlanner.CountLocksAndKeys so the
                // statistics panel shows exactly the counts Auto-fill plans with.
                SphereGridPlanner.CountLocksAndKeys(source, out int[] lockCount, out int[] keyCount);
                for (int lvl = 0; lvl < lockCount.Length; lvl++)
                {
                    _plan.Locks[lvl] = lockCount[lvl];
                    _plan.Held[lvl] = keyCount[lvl];
                }
                for (int i = 0; i < n; i++)
                {
                    _gain[i] = -1;
                    if (!source.TryGetExactKind(source.Nodes[i].Kind, out var info)) { _keyLevel[i] = -1; continue; }
                    if (info.IsLock)
                    {
                        int level = info.LockLevel;
                        _keyLevel[i] = allowed[i] ? level : -1;
                    }
                    if (!HasBasicGain(source, chr, i, out _)) continue;
                    for (int s = 0; s < source.SphereCount; s++)
                    {
                        var sp = source.Spheres[s];
                        if (sp.IsOrdinaryActivator && (sp.Activates & info.Bits) != 0)
                        { _gain[i] = s; break; }
                    }
                }
            }

            internal AutoFillPlan Run()
            {
                _plan.Checkpoints.Add(AutoFillPlan.Stamp(_sim, _chr));
                while (true)
                {
                    Collect(Home);
                    if (Left == 0) break;
                    int stand = BestStand();
                    if (stand < 0) break;
                    // Only split the chosen leg for a mandatory unlock. Stopping at the first
                    // in-range gain can waste a level by rounding a travelled leg twice.
                    int next = stand, unlock = -1;
                    for (int v = stand; v != Home; v = _parent[v])
                    {
                        if (_keyLevel[v] > 0) { next = _parent[v]; unlock = v; }
                    }
                    // B529: play the leg with Move & Sweep's forward activation pass to the same
                    // target, so every gain on or beside the leg is taken, not only those next
                    // to the final stand. The greedy choice above still picks the leg target.
                    if (next != Home)
                    {
                        if (!ApplySweep(next)) break;
                    }
                    if (unlock >= 0)
                    {
                        var key = EvaluateLockActivation(_sim, _chr, unlock);
                        if (!key.CanActivate || !_sim.TryFindSphere(key.KeyItemId, out int s)) break;
                        _plan.Opened.Add(unlock);
                        _plan.KeysUsed[key.LockLevel]++;
                        _sim.Nodes[unlock].Kind = _empty;
                        _keyLevel[unlock] = 0;
                        Use(unlock, s, $"Lv.{key.LockLevel} Key");
                    }
                }
                _plan.Target = Home;
                _plan.Route = _route.ToArray(); _plan.RouteLinks = _links.ToArray();
                foreach (var light in _plan.AllLights) light.OnRoute = _route.Contains(light.Node);
                for (int s = 0; s < _sim.SphereCount; s++)
                {
                    var sp = _source.Spheres[s];
                    int need = sp.Count - _sim.Spheres[s].Count;
                    if (need > 0) _plan.SphereNeeds.Add(new SweepSphereNeed(sp.ItemId, need, sp.Count));
                }
                _plan.CanAfford = _plan.Reachable = _plan.AllLights.Count != 0;
                ExplainStop();
                return _plan;
            }

            // Applies one PlanSweep leg to the simulation in driver op order (each move segment,
            // then that stop's lights), stamping a checkpoint after every game operation.
            // PlanSweep prices a leg in segments (it stops mid-route to activate), so a leg whose
            // total segment price exceeds the levels left is played only as far as its affordable
            // prefix of segments; when not even the first segment fits, the unsplit walk is played
            // as one move (the old B508 leg) if that fits. Every played move is re-checked by the
            // driver against its checkpoint before the game's Yes/No, so a price the game charges
            // differently stops the fill cleanly instead of playing on.
            private bool ApplySweep(int target)
            {
                var leg = PlanSweep(_sim, _chr, target, standOnTarget: true, leaveDark: true);
                if (!leg.Reachable) return false;
                // PlanSweep reports "Needs N S.Lv" when the whole leg costs more than is held. That
                // is the case the affordable prefix below exists for, so its stops are kept. Any
                // other refusal (e.g. "Game would not walk route") makes its stops untrustworthy:
                // drop them and play the unsplit walk, the pre-B529 leg.
                if (!string.IsNullOrEmpty(leg.Refusal) && !leg.Refusal.StartsWith("Needs ", StringComparison.Ordinal))
                    leg = new SweepPlan { Reachable = true };
                byte chrBit = (byte)(1 << _chr);
                int spent = 0;
                // Left is the sim's live SlvAvail and drops with every played segment, so price
                // the leg against the levels held when it started, not against Left.
                int start = Left;
                int legCost = 0;
                foreach (var stop in leg.Stops)
                    if (stop.MovePath != null && stop.MovePath.Length > 1) legCost += stop.SlvCost;
                // The greedy search chose this target for its value. When the sweep's segment
                // price is more than is held but the game's unsplit walk fits, play the walk: a
                // prefix would spend levels on a stop and strand the target it was chosen for.
                if (legCost > start && PlayUnsplit(target)) return true;
                bool played = false;
                foreach (var stop in leg.Stops)
                {
                    bool moved = stop.MovePath != null && stop.MovePath.Length > 1;
                    if (moved && spent + stop.SlvCost > start) break;
                    if (moved)
                    {
                        _plan.Stops.Add(new SweepStop(stop.Node, stop.MovePath, stop.SlvCost));
                        _plan.TotalSlv += stop.SlvCost;
                        spent += stop.SlvCost;
                        _sim.Characters[_chr].Node = (ushort)stop.Node;
                        _sim.Characters[_chr].SlvAvail = (byte)Math.Max(0, start - spent);
                        foreach (int link in LegLinks(stop.MovePath))
                        {
                            _links.Add(link);
                            _sim.Links[link].Travelled |= chrBit;
                        }
                        for (int i = 1; i < stop.MovePath.Length; i++) _route.Add(stop.MovePath[i]);
                        _plan.Checkpoints.Add(AutoFillPlan.Stamp(_sim, _chr));
                        played = true;
                    }
                    foreach (var light in stop.Lights)
                    {
                        if (!_sim.TryFindSphere(light.SphereItemId, out int s) || _sim.Spheres[s].Count == 0)
                            continue;
                        _gain[light.Node] = -1;
                        _sim.Nodes[light.Node].ActMask |= chrBit;
                        _plan.AllLights.Add(Use(light.Node, s, light.EffectLabel));
                        played = true;
                    }
                }
                return played || PlayUnsplit(target);
            }

            // The pre-B529 leg: one move to the target at the game's own price, when it fits.
            private bool PlayUnsplit(int target)
            {
                byte chrBit = (byte)(1 << _chr);
                var move = PlanMove(_sim, _chr, target);
                if (!move.Reachable || move.SlvCost > Left) return false;
                _plan.Stops.Add(new SweepStop(target, move.Path, move.SlvCost));
                _plan.TotalSlv += move.SlvCost;
                _sim.Characters[_chr].Node = (ushort)target;
                _sim.Characters[_chr].SlvAvail = (byte)(Left - move.SlvCost);
                foreach (int link in move.PathLinks)
                {
                    _links.Add(link);
                    _sim.Links[link].Travelled |= chrBit;
                }
                for (int i = 1; i < move.Path.Length; i++) _route.Add(move.Path[i]);
                _plan.Checkpoints.Add(AutoFillPlan.Stamp(_sim, _chr));
                return true;
            }

            private int[] LegLinks(int[] path)
            {
                var links = new List<int>();
                for (int i = 1; i < path.Length; i++)
                {
                    int a = path[i - 1], b = path[i], found = -1;
                    for (int k = 0; k < _sim.NeighborLinkCount(a); k++)
                    {
                        int li = _sim.NeighborLinkAt(a, k);
                        if (_sim.OtherEnd(li, a) == b) { found = li; break; }
                    }
                    if (found >= 0) links.Add(found);
                }
                return links.ToArray();
            }

            private int Neighbor(int node, int k) => k < 0 ? node : _sim.OtherEnd(_sim.NeighborLinkAt(node, k), node);

            private void Collect(int stand)
            {
                for (int k = -1; k < _sim.NeighborLinkCount(stand); k++)
                {
                    int node = Neighbor(stand, k), s = _gain[node];
                    if (s < 0 || _sim.Spheres[s].Count == 0) continue;
                    _gain[node] = -1;
                    _sim.Nodes[node].ActMask |= (byte)(1 << _chr);
                    _plan.AllLights.Add(Use(node, s, _sim.Kinds[_sim.Nodes[node].Kind].EffectLabel()));
                }
            }

            private SweepLight Use(int node, int s, string label)
            {
                if (_plan.Stops.Count == 0) _plan.Stops.Add(new SweepStop(Home, new[] { Home }, 0));
                var light = new SweepLight(node, _sim.Spheres[s].ItemId, Home, false, label);
                _plan.Stops[_plan.Stops.Count - 1].Lights.Add(light);
                _sim.Spheres[s].Count--;
                _plan.Checkpoints.Add(AutoFillPlan.Stamp(_sim, _chr));
                return light;
            }

            // Count distinct affordable lights in the union of two activation neighbourhoods.
            private int Value(int stand, int second = -1)
            {
                _stamp++;
                Array.Clear(_used, 0, _used.Length);
                int found = 0;
                for (int u = stand; u >= 0; u = second, second = -1)
                {
                    for (int k = -1; k < _sim.NeighborLinkCount(u); k++)
                    {
                        int v = Neighbor(u, k), s = _gain[v];
                        if (s < 0 || _seen[v] == _stamp || _used[s] >= _sim.Spheres[s].Count) continue;
                        _seen[v] = _stamp; _used[s]++; found++;
                    }
                }
                return found;
            }

            // Dijkstra over potential stands, rounding up before every mandatory key stop.
            // Score a stand and its best one-hop continuation by gains per S.Lv. The search
            // itself is only a forecast; PlanMove above chooses the game's actual path.
            private int BestStand()
            {
                Distances();
                int best = -1, gains = 0, price = 1;
                for (int i = 0; i < _cost.Length; i++)
                {
                    if (i == Home || _cost[i] > Left * 4) continue;
                    int immediate = Value(i);
                    if (immediate == 0) continue;
                    int slv = (_cost[i] + 3) / 4;
                    for (int k = -1; k < _sim.NeighborLinkCount(i); k++)
                    {
                        int v = Neighbor(i, k);
                        int cost = k < 0 ? slv : slv + 1;
                        if (_keyLevel[v] < 0 || cost > Left) continue;
                        int value = k < 0 ? immediate : Value(i, v);
                        int cmp = value * price - gains * cost;
                        if (cmp > 0 || (cmp == 0 && (value > gains || (value == gains && _cost[i] < _cost[best]))))
                        { best = i; gains = value; price = cost; }
                    }
                }
                return best;
            }

            private void Distances()
            {
                Array.Fill(_cost, int.MaxValue);
                _cost[Home] = 0;
                _heap.Enqueue(Home, 0);
                while (_heap.TryDequeue(out int u, out int cu))
                {
                    if (_cost[u] != cu) continue;
                    for (int k = 0; k < _sim.NeighborLinkCount(u); k++)
                    {
                        int li = _sim.NeighborLinkAt(u, k), v = _sim.OtherEnd(li, u);
                        if (_keyLevel[v] < 0) continue;
                        int units = _keyLevel[v] > 0 ? (cu + 3) & ~3 : cu;
                        units += _sim.Links[li].IsTravelledBy(_chr) ? 1 : 4;
                        if (units >= _cost[v]) continue;
                        _parent[v] = u; _cost[v] = units;
                        _heap.Enqueue(v, units);
                    }
                }
            }

            private void ExplainStop()
            {
                // The comparison runs forbid some affordable keys. Don't mistake their
                // temporary search restrictions for a permanent barrier to future gains.
                for (int i = 0; i < _keyLevel.Length; i++)
                {
                    if (_keyLevel[i] >= 0 || !_sim.TryGetExactKind(_sim.Nodes[i].Kind, out var kind)) continue;
                    int level = kind.LockLevel;
                    if (level > 0 && _plan.Held[level] >= _plan.Locks[level]) _keyLevel[i] = level;
                }
                Distances();
                for (int i = 0; i < _gain.Length; i++)
                {
                    int s = _gain[i];
                    if (s < 0 || _cost[i] == int.MaxValue) continue;
                    if (_sim.Spheres[s].Count > 0) { _plan.Stop = AutoFillStop.Levels; return; }
                    _plan.Stop = AutoFillStop.Stock;
                    _plan.MissingItem = _sim.Spheres[s].ItemId;
                }
            }
        }
    }
}
