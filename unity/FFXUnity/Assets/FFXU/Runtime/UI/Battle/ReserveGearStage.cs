// FFXU (lane B284): the battle switch portraits' weapons and armour for reserve party members.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B284: the equipped weapon and armour of every reserve member shown in the battle's party switch list
    /// (Change, 0xa). The game loads gear actors only for the members who start the battle on the field, so a member
    /// who starts it in reserve has none, and one swapped out mid-battle keeps the game's. To draw every reserve member
    /// the same way, this stage loads the gear the member wears (<c>ffxu_battle_reserve_gear</c>, the party picker's
    /// reader) itself, once per battle and model, and binds it to the member's posed attach elements (points 0x0e and
    /// 0x0f) the way <see cref="PartyPickerStage"/> does (<see cref="PartyPickerStage.GearRoot"/>, rigid parts at their
    /// base elements, limb-following claws). The game's own gear actors of reserve members are never drawn
    /// (<see cref="BattlePortraits"/> takes only these). Everything is on <see cref="StateView3D.HiddenLayer"/>: only
    /// the portraits draw it. Destroyed when the battle ends.
    /// </summary>
    internal sealed class ReserveGearStage
    {
        /// <summary>One loaded gear model of one holder.</summary>
        internal sealed class Piece
        {
            public ushort Holder;
            public string Model = "";
            public bool Armour;
            public Task<ClassicLibrary.Asset?>? Load;
            public Task<ushort[]>? BasesLoad;
            public Task<ClassicLibrary.Instance?>? Make;
            public ClassicLibrary.Instance? Instance;
            public bool Failed, Wanted, Placed;
            public readonly Dictionary<int, Transform> Nodes = new();
            /// <summary>The holder instance and element <see cref="Follow"/> was matched for, and the pairs.</summary>
            public ClassicLibrary.Instance? FollowHolder;
            public int FollowElement = -1;
            public readonly List<(Transform Gear, Transform Holder)> Follow = new();
            public readonly SkinMirrorCull MirrorCull = new();
            public readonly List<(Transform Gear, int GameElement)> RetargetFollow = new();
        }

        /// <summary>The most pieces kept in one battle (eight members × weapon and armour, and room for gear changes).</summary>
        internal const int MaxPieces = 24;

        private readonly List<Piece> _pieces = new(16);
        private readonly Dictionary<ushort, (string Weapon, string Armour)> _wants = new(8);
        private readonly List<ushort> _holders = new(8);
        private readonly List<Piece> _drop = new(4);

        /// <summary>For the checks: pieces made and destroyed since start (a leak shows as made − destroyed growing).</summary>
        internal static long Made, Destroyed;

        /// <summary>For the cost check: the time (stopwatch ticks) and the allocations of the per-frame gear work.</summary>
        internal static bool Measure;
        internal static long Ticks, Bytes, Frames;

        internal int Count => _pieces.Count;
        internal IReadOnlyList<ushort> Holders => _holders;

        /// <summary>
        /// The reserve holders shown now and what each wears: <paramref name="slots"/> (actor slots) with
        /// <paramref name="gear"/> at the same index (weapon model id in the low 16 bits, armour in the high; 0 none).
        /// Null or empty clears (the switch list shut). Allocates nothing once the model names are cached.
        /// </summary>
        internal void SetWants(IReadOnlyList<int>? slots, IReadOnlyList<uint>? gear)
        {
            _wants.Clear();
            _holders.Clear();
            if (slots == null) return;
            for (int i = 0; i < slots.Count; i++)
            {
                int slot = slots[i];
                if (slot < 0 || slot > ushort.MaxValue) continue;
                uint g = gear != null && i < gear.Count ? gear[i] : 0;
                string weapon = PartyPickerState.ModelName((ushort)(g & 0xffff));
                string armour = PartyPickerState.ModelName((ushort)(g >> 16));
                if (!_wants.ContainsKey((ushort)slot)) _holders.Add((ushort)slot);
                _wants[(ushort)slot] = (weapon, armour);
            }
        }

        /// <summary>What <paramref name="holder"/> wears now ("" none); false when it is not a shown reserve holder.</summary>
        internal bool WantOf(ushort holder, out string weapon, out string armour)
        {
            if (_wants.TryGetValue(holder, out var w)) { weapon = w.Weapon; armour = w.Armour; return true; }
            weapon = armour = "";
            return false;
        }

        /// <summary>
        /// Marks the pieces wanted now, starts the loads of new ones and stages finished ones under
        /// <paramref name="parent"/> on <paramref name="layer"/>. Pieces no longer wanted are hidden (kept for the battle,
        /// so opening the list again or swapping back loads nothing), and past <see cref="MaxPieces"/> the unwanted are
        /// destroyed.
        /// </summary>
        internal void Tick(ClassicLibrary? library, Transform parent, int layer, CancellationToken cancel)
        {
            for (int i = 0; i < _pieces.Count; i++) _pieces[i].Wanted = false;
            foreach (var pair in _wants)
            {
                if (pair.Value.Weapon.Length > 0) Keep(pair.Key, pair.Value.Weapon, false).Wanted = true;
                if (pair.Value.Armour.Length > 0) Keep(pair.Key, pair.Value.Armour, true).Wanted = true;
            }
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                if (!p.Wanted) { p.Placed = false; Show(p, false); continue; }
                if (p.Failed || p.Instance != null || library == null || !library.Open) continue;
                Advance(p, library, parent, layer, cancel);
            }
            if (_pieces.Count > MaxPieces)
            {
                _drop.Clear();
                for (int i = 0; i < _pieces.Count && _pieces.Count - _drop.Count > MaxPieces; i++)
                    if (!_pieces[i].Wanted) _drop.Add(_pieces[i]);
                for (int i = 0; i < _drop.Count; i++) { DestroyPiece(_drop[i]); _pieces.Remove(_drop[i]); }
                _drop.Clear();
            }
        }

        private Piece Keep(ushort holder, string model, bool armour)
        {
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                if (p.Holder == holder && p.Armour == armour && string.Equals(p.Model, model, StringComparison.Ordinal)) return p;
            }
            var made = new Piece { Holder = holder, Model = model, Armour = armour };
            _pieces.Add(made);
            Made++;
            return made;
        }

        private static void Advance(Piece p, ClassicLibrary library, Transform parent, int layer, CancellationToken cancel)
        {
            p.BasesLoad ??= PartyPickerStage.LoadModelBasesAsync(p.Model);
            if (p.Make != null)
            {
                if (!p.Make.IsCompleted || !p.BasesLoad.IsCompleted) return;
                var done = p.Make;
                p.Make = null;
                if (done.IsCompletedSuccessfully && done.Result is { } inst)
                {
                    var bases = p.BasesLoad.IsCompletedSuccessfully ? p.BasesLoad.Result : Array.Empty<ushort>();
                    Stage(p, inst, bases, layer);
                }
                else p.Failed = true;
                return;
            }
            if (library.Failed("chr", p.Model)) { p.Failed = true; return; }
            p.Load ??= library.Load("chr", p.Model, quiet: true);
            if (p.Load == null || !p.Load.IsCompleted) return;
            if (p.Load.IsCompletedSuccessfully && p.Load.Result is { } asset) p.Make = asset.Instantiate(parent, cancel);
            else p.Failed = true;
        }

        /// <summary>Puts a made model on <paramref name="layer"/>, indexes its nodes and places its rigid parts (hidden).</summary>
        internal static void Stage(Piece p, ClassicLibrary.Instance model, ushort[] bases, int layer)
        {
            p.Instance = model;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;
            PartyPickerStage.IndexNodes(root, p.Nodes);
            PartyPickerStage.PlaceRigidParts(root, model.Parts, bases, p.Nodes);
            p.FollowHolder = null;
            p.FollowElement = -1;
            p.Follow.Clear();
            p.RetargetFollow.Clear();
            p.Placed = false;
            p.MirrorCull.Sync(model, maybeBoneMirrored: false);
            model.Root.SetActive(false);
        }

        /// <summary>Tests: stages a made instance for <paramref name="holder"/> as if loaded.</summary>
        internal Piece StageForTest(ushort holder, string model, bool armour, ClassicLibrary.Instance instance, int layer)
        {
            var p = Keep(holder, model, armour);
            p.Wanted = true;
            Stage(p, instance, Array.Empty<ushort>(), layer);
            return p;
        }

        /// <summary>
        /// Binds <paramref name="holder"/>'s wanted pieces to its posed elements: an element is the holder's
        /// <paramref name="bones"/> transform, else its <c>SkeletonNode_N</c> in <paramref name="allBones"/> (which also
        /// gives the limb-following claws their joints); <paramref name="points"/> are its attach points. A piece whose
        /// element is missing stays hidden. <paramref name="show"/> false hides them (the holder is not posed yet).
        /// Returns whether the weapon is placed (Rikku's forearm is hidden then, as the game's <c>MsHideArm</c>).
        /// </summary>
        internal bool Place(ushort holder, ClassicLibrary.Instance? holderInstance, StateView3D.BoneDriver? bones,
            IReadOnlyDictionary<int, Transform>? allBones, PartyPickerStage.MemberPoints points, bool show,
            Animation.RetargetClipPose? retargetClip = null)
        {
            bool weaponPlaced = false;
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                if (p.Holder != holder || !p.Wanted) continue;
                if (!show || p.Instance == null) { p.Placed = false; Show(p, false); continue; }
                var spec = p.Armour ? points.Armour : points.Weapon;
                Vector3 atPos;
                Quaternion atRot;
                if (retargetClip != null && bones != null)
                {
                    if (spec.Element < 0 || !retargetClip.TryElementFrame(spec.Element, bones, out atPos, out atRot))
                    {
                        p.Placed = false;
                        Show(p, false);
                        continue;
                    }
                }
                else
                {
                    Transform? at = spec.Element >= 0 ? bones?.ElementTransform(spec.Element) : null;
                    if (at == null && spec.Element >= 0 && allBones != null) allBones.TryGetValue(spec.Element, out at);
                    if (at == null || !float.IsFinite(at.position.x + at.position.y + at.position.z))
                    {
                        p.Placed = false;
                        Show(p, false);
                        continue;
                    }
                    atPos = at.position;
                    atRot = at.rotation;
                }
                PartyPickerStage.GearRoot(atPos, atRot, spec.LocalOffset, out var pos, out var turn);
                var t = p.Instance.Root.transform;
                t.SetPositionAndRotation(pos, turn);
                t.localScale = Vector3.one;
                if (!p.Armour)
                {
                    if (retargetClip != null && bones != null)
                    {
                        if (!ReferenceEquals(p.FollowHolder, holderInstance) || p.FollowElement != spec.Element)
                        {
                            p.FollowHolder = holderInstance;
                            p.FollowElement = spec.Element;
                            p.Follow.Clear();
                            retargetClip.MatchFollowElements(p.Nodes, spec.Element, p.RetargetFollow);
                        }
                        if (p.RetargetFollow.Count > 0)
                            retargetClip.PoseFollowJoints(p.RetargetFollow, bones);
                    }
                    else if (allBones != null)
                    {
                        if (!ReferenceEquals(p.FollowHolder, holderInstance) || p.FollowElement != spec.Element)
                        {
                            p.FollowHolder = holderInstance;
                            p.FollowElement = spec.Element;
                            p.Follow.Clear();
                            p.RetargetFollow.Clear();
                            foreach (var pair in PartyPickerStage.MatchFollow(p.Nodes, allBones, spec.Element)) p.Follow.Add(pair);
                        }
                        for (int f = 0; f < p.Follow.Count; f++)
                        {
                            var (gear, own) = p.Follow[f];
                            if (gear != null && own != null) gear.SetPositionAndRotation(own.position, own.rotation);
                        }
                    }
                }
                p.MirrorCull.Sync(p.Instance, maybeBoneMirrored: p.Follow.Count > 0);
                p.Placed = true;
                Show(p, true);
                if (!p.Armour) weaponPlaced = true;
            }
            return weaponPlaced;
        }

        /// <summary>The placed (drawable) pieces of <paramref name="holder"/> into <paramref name="into"/> (not cleared).</summary>
        internal int PiecesOf(ushort holder, List<ClassicLibrary.Instance> into)
        {
            int n = 0;
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                if (p.Holder != holder || !p.Wanted || !p.Placed || p.Instance == null) continue;
                into.Add(p.Instance);
                n++;
            }
            return n;
        }

        /// <summary>Keeps each staged piece's detail meshes in step with the look (F7) and the model detail settings.</summary>
        internal void SyncDetail()
        {
            for (int i = 0; i < _pieces.Count; i++)
                if (_pieces[i].Instance is { } inst && _pieces[i].Wanted)
                {
                    StageDetailSync.Sync(inst, out _);
                    _pieces[i].MirrorCull.Sync(inst, maybeBoneMirrored: _pieces[i].Follow.Count > 0);
                }
        }

        /// <summary>Hides every piece (the switch list shut); they stay loaded for the battle.</summary>
        internal void HideAll()
        {
            _wants.Clear();
            _holders.Clear();
            for (int i = 0; i < _pieces.Count; i++) { _pieces[i].Wanted = false; _pieces[i].Placed = false; Show(_pieces[i], false); }
        }

        /// <summary>Destroys every piece (the battle ended, the view went away).</summary>
        internal void Clear()
        {
            _wants.Clear();
            _holders.Clear();
            for (int i = 0; i < _pieces.Count; i++) DestroyPiece(_pieces[i]);
            _pieces.Clear();
        }

        internal string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("reserve gear ").Append(_pieces.Count).Append(" pieces");
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                sb.Append(" [").Append(p.Holder).Append(' ').Append(p.Model).Append(p.Armour ? " armour" : " weapon")
                    .Append(p.Instance != null ? " loaded" : p.Failed ? " failed" : " loading")
                    .Append(p.Wanted ? " wanted" : "").Append(p.Placed ? " placed" : "").Append(']');
            }
            return sb.ToString();
        }

        private static void Show(Piece p, bool on)
        {
            if (p.Instance != null && p.Instance.Root != null && p.Instance.Root.activeSelf != on) p.Instance.Root.SetActive(on);
        }

        private static void DestroyPiece(Piece p)
        {
            if (p.Make != null && SynchronizationContext.Current != null)
            {
                p.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } made) { made.DisposeCloth(); DestroyObject(made.Root); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            p.Make = null;
            p.MirrorCull.Dispose();
            if (p.Instance != null)
            {
                p.Instance.DisposeCloth();
                DestroyObject(p.Instance.Root);
                p.Instance = null;
            }
            p.Nodes.Clear();
            p.Follow.Clear();
            p.RetargetFollow.Clear();
            Destroyed++;
        }

        private static void DestroyObject(UnityEngine.Object? o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
