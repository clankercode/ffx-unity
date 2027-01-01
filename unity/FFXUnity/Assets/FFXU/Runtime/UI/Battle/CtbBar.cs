#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The turn order bar: one row per coming turn, soonest on top, as the game's CTB window lists them
    /// (<c>MsGetCTBlist</c>; the list with the command being chosen applied while one is).
    ///
    /// A row shows what the game's row shows and says what it means: the time to the turn as the game's purple bar
    /// (three bands of 20 ticks, each a darker purple over the last) with the avatar at the end of the first band
    /// (the game's sideways shift), and the same time as a number. While a command is being chosen the rows it
    /// moves say by how much ("+12", places up or down), and the chooser's next turn is marked.
    ///
    /// Rows are keyed by (actor, which of its turns), so a row slides to its new place when the order changes
    /// (<see cref="Slide"/> seconds; input is never held). The row of who acts, and of who is aimed at, is larger.
    /// Every row's avatar is live; rows of one battler show the same picture.
    /// </summary>
    internal sealed class CtbBar
    {
        internal const float Big = 58, Small = 34, Gap = 4, Travel = 54, Info = 62, RowWidth = Big + Travel + Info;
        /// <summary>A row's slide to its new place, seconds (the brief: at most 0.2).</summary>
        internal const float Slide = 0.18f;
        private const float SmallScale = Small / Big, Half = Big / 2;
        /// <summary>The picture inside a large avatar's ring (the style sheet's `.ctb-portrait` leaves 3 units all round).</summary>
        private const float Picture = Big - 6;

        private readonly VisualElement _root, _rows;
        private readonly BattlePortraits _portraits;
        private readonly CtbModel _model = new();
        private readonly Dictionary<int, Entry> _byKey = new();
        private readonly List<Entry> _entries = new();
        private readonly Stack<Entry> _free = new();
        private readonly Action<int, bool> _pick;
        private readonly Action<int>? _hover;
        private int _hoveredActor = -1;
        private int _portraitsVersion = -1, _namesVersion = -1, _sidesVersion = -1, _animating;
        private float _height = -1;
        private bool _shown;

        internal CtbModel Model => _model;
        /// <summary>Lane B320: the CTB bar's root element (for HUD avoidance).</summary>
        internal VisualElement RootElement => _root;
        /// <summary>Rows on screen (for the checks).</summary>
        internal int Rows => _shown ? _model.Count : 0;
        /// <summary>Rows still sliding (for the checks).</summary>
        internal int Animating => _animating;

        internal CtbBar(VisualElement parent, BattlePortraits portraits, Action<int, bool> pick, Action<int>? hover = null)
        {
            _portraits = portraits; _pick = pick; _hover = hover;
            _root = new VisualElement { name = "ctb-bar", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("ctb-bar");
            parent.Add(_root);
            _rows = new VisualElement { name = "ctb-rows", pickingMode = PickingMode.Ignore };
            _rows.style.width = RowWidth;
            _root.Add(_rows);
            Ui.Show(_root, false);
        }

        /// <summary>Anchors the bar to its container's top right corner.</summary>
        internal void Place(float top, float right)
        {
            if (_top == top && _right == right) return;
            _top = top; _right = right;
            _root.style.top = top; _root.style.right = right;
        }
        private float _top = float.NaN, _right = float.NaN;

        /// <summary>How many rows fit a column <paramref name="height"/> tall (two of them large).</summary>
        internal static int Fit(float height) =>
            float.IsNaN(height) ? 10 : Mathf.Clamp((int)((height - 2 * (Big - Small)) / (Small + Gap)), 4, CtbModel.MaxRows);

        /// <summary>The newest update: which rows there are and where they go.</summary>
        internal void Render(Snapshot s, UiText text, BattleData data, bool show, float room)
        {
            var v = data.View;
            show &= data.Available && v.InBattle && !v.CtbHidden;
            var target = s.Menus.BattleTarget;
            bool choosing = show && v.BattleActive && target.Open && !s.Boosters.AutoBattle && BattleSides.PlayerChooses(s.Menus);
            if (!choosing && _hoveredActor >= 0) { _hoveredActor = -1; _hover?.Invoke(-1); }
            uint aimed = !show ? 0 : choosing ? target.Mask : v.ActingActor != BattleView.NoActor ? v.ActingTargets : 0;
            _model.Build(v, aimed, show ? Fit(room) : 0);
            show &= _model.Count > 0;
            if (show != _shown) { _shown = show; Ui.Show(_root, show); }
            for (int i = 0; i < _entries.Count; i++) _entries[i].Seen = false;
            if (show)
            {
                // who the two live avatars follow: the one acting (or choosing), and the one aimed at
                int focus = v.ActingActor != BattleView.NoActor ? v.ActingActor : _model.Rows[0].Actor;
                int focusTarget = choosing ? target.Character : Single(aimed);
                if (focusTarget == focus) focusTarget = -1;
                // an avatar is drawn at the size it has on screen
                float pixels = _root.panel is { } panel && panel.visualTree.layout.width > 0 ? Screen.width / panel.visualTree.layout.width : 1;
                _portraits.Pass(focus, focusTarget, Mathf.CeilToInt(Picture * pixels), Mathf.CeilToInt(Picture * SmallScale * pixels));
                bool names = _namesVersion != data.NamesVersion || _sidesVersion != BattleSides.Version;
                _namesVersion = data.NamesVersion; _sidesVersion = BattleSides.Version;
                float y = 0;
                bool focusDone = false, targetDone = false;
                for (int k = 0; k < _model.Count; k++)
                {
                    ref var row = ref _model.Rows[k];
                    if (v.Find(row.Actor) is not { } b) continue;
                    var e = Get(row.Key);
                    e.Seen = true;
                    bool isFocus = !focusDone && row.Actor == focus, isTarget = !targetDone && row.Actor == focusTarget;
                    focusDone |= isFocus; targetDone |= isTarget;
                    bool big = isFocus || isTarget;
                    if (e.Actor != row.Actor || names)
                    {
                        e.Actor = row.Actor;
                        string name = data.Name(s, text, row.Actor), letter = data.Letter(row.Actor);
                        Ui.Text(e.Name, name);
                        Ui.Text(e.Letter, letter);
                        Ui.Show(e.Letter, letter.Length > 0);
                        Ui.Text(e.Initial, name.Length > 0 ? Initial(name) : "");
                        e.Root.EnableInClassList("ctb-foe", b.IsFoe);
                    }
                    e.Cell = _portraits.Assign(row.Actor);
                    e.Portrait.Show(e.Cell);
                    e.Show(row, b, big, isFocus, v.ActingActor == row.Actor && isFocus, _model.Previewing, choosing && TargetList.IsTargetable(v, target, s.Battlers, row.Actor));
                    e.MoveTo(y, Half + CtbModel.Shift(row.Ticks) * Travel, big ? 1 : SmallScale);
                    y += (big ? Big : Small) + Gap;
                }
                y = Mathf.Max(0, y - Gap);
                if (y != _height) { _height = y; _rows.style.height = y; }
                _portraitsVersion = _portraits.Version;
            }
            int animating = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Key < 0) continue;
                if (!e.Seen && !e.Leaving) e.Leave();
                if (e.T < 1) animating++;
            }
            _animating = animating;
        }

        /// <summary>Every frame: moves the rows that are sliding. Nothing is touched while all are at rest.</summary>
        internal void Tick(float dt)
        {
            if (_shown && _portraitsVersion != _portraits.Version)
            {
                _portraitsVersion = _portraits.Version;
                for (int i = 0; i < _entries.Count; i++)
                {
                    var e = _entries[i];
                    if (e.Key >= 0 && !e.Leaving) e.Portrait.Show(e.Cell);
                }
            }
            if (_animating == 0) return;
            int animating = 0;
            float step = dt / Slide;
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.Key < 0 || e.T >= 1) continue;
                e.T = Mathf.Min(1, e.T + step);
                e.Apply();
                if (e.T < 1) { animating++; continue; }
                if (!e.Leaving) continue;
                _byKey.Remove(e.Key);
                e.Key = e.Actor = -1; e.Leaving = false;
                Ui.Show(e.Root, false);
                _free.Push(e);
            }
            _animating = animating;
        }

        private static int Single(uint mask)
        {
            if (mask == 0 || (mask & mask - 1) != 0) return -1;
            int bit = 0;
            while ((mask >> bit & 1) == 0) bit++;
            return bit;
        }

        private static readonly string[] Initials = MakeInitials();
        private static string[] MakeInitials()
        {
            var all = new string[128];
            for (int i = 0; i < all.Length; i++) all[i] = ((char)i).ToString();
            return all;
        }
        private static string Initial(string name) => name[0] < 128 ? Initials[name[0]] : name.Substring(0, char.IsSurrogate(name[0]) && name.Length > 1 ? 2 : 1);

        private Entry Get(int key)
        {
            if (_byKey.TryGetValue(key, out var e))
            {
                if (e.Leaving) { e.Leaving = false; e.Fade(1); }
                return e;
            }
            if (_free.Count > 0) e = _free.Pop();
            else e = Make();
            e.Key = key; e.Actor = -1; e.Fresh = true; e.Leaving = false;
            e.Reset();
            _byKey[key] = e;
            Ui.Show(e.Root, true);
            return e;
        }

        /// <summary>
        /// A row that is not taken from the free ones: made with its pointer and click callbacks. They close over the
        /// row, and C# makes what a method's lambdas close over on entering the method: so this is its own method, and
        /// <see cref="Get"/>, which runs for every row on every frame of a battle, makes nothing for a row the bar
        /// already holds (lane B378).
        /// </summary>
        private Entry Make()
        {
            var made = new Entry(_rows, _portraits);
            made.Root.RegisterCallback<PointerEnterEvent>(evt =>
            {
                if (!made.Pick || evt.pointerType != UnityEngine.UIElements.PointerType.mouse) return;
                _hoveredActor = made.Actor;
                _hover?.Invoke(made.Actor);
            });
            made.Root.RegisterCallback<PointerLeaveEvent>(evt =>
            {
                if (evt.pointerType != UnityEngine.UIElements.PointerType.mouse || _hoveredActor != made.Actor) return;
                _hoveredActor = -1;
                _hover?.Invoke(-1);
            });
            made.Root.RegisterCallback<ClickEvent>(evt =>
            {
                if (!made.Pick) return;
                _pick(made.Actor, true);
                evt.StopPropagation();
            });
            _entries.Add(made);
            return made;
        }

        private static readonly Dictionary<int, string> Numbers = new(), Changes = new();
        private static string Number(int ticks)
        {
            if (!Numbers.TryGetValue(ticks, out var text)) Numbers[ticks] = text = ticks.ToString();
            return text;
        }
        /// <summary>"+12 ↓2": the ticks a turn gains or loses and the places it moves.</summary>
        private static string Change(int ticks, int moved)
        {
            ticks = Math.Clamp(ticks, -999, 999); moved = Math.Clamp(moved, -31, 31);
            int key = (ticks + 1000) << 8 | (moved + 64);
            if (Changes.TryGetValue(key, out var text)) return text;
            string a = ticks == 0 ? "" : ticks > 0 ? "+" + ticks : "−" + -ticks;
            string b = moved == 0 ? "" : moved > 0 ? "↑" + moved : "↓" + -moved;
            return Changes[key] = a.Length > 0 && b.Length > 0 ? a + " " + b : a + b;
        }

        private sealed class Entry
        {
            internal readonly VisualElement Root, Avatar;
            internal readonly PortraitElement Portrait;
            internal readonly Label Initial, Letter, Name;
            private readonly VisualElement _track, _info, _status;
            private readonly VisualElement[] _bands = new VisualElement[3];
            private readonly Label _ticks, _change, _statusText;
            internal int Key = -1, Actor = -1, Cell = -1;
            internal bool Seen, Leaving, Fresh, Pick;
            /// <summary>The slide's progress, 0..1 (1 at rest).</summary>
            internal float T = 1;
            private float _y, _x, _scale, _alpha, _fromY, _fromX, _fromScale, _fromAlpha, _toY, _toX, _toScale, _toAlpha;
            private int _shownTicks = -1, _shownChange, _shownStatus = -1;
            private bool _big, _now;
            private readonly float[] _fill = { -1, -1, -1 };

            internal Entry(VisualElement parent, BattlePortraits portraits)
            {
                Root = Box(parent, "ctb-row", true);
                Root.style.width = RowWidth; Root.style.height = Small;
                _track = Box(Root, "ctb-track", true);
                _track.style.left = Half; _track.style.width = Travel;
                for (int i = 0; i < 3; i++)
                {
                    _bands[i] = Box(_track, "ctb-band");
                    _bands[i].AddToClassList("ctb-band-" + i);
                }
                Avatar = Box(Root, "ctb-avatar", true);
                Avatar.style.width = Big; Avatar.style.height = Big;
                Box(Avatar, "ctb-disc");
                Initial = Ui.Label(Avatar, "ctb-initial");
                Portrait = new PortraitElement(portraits);
                Avatar.Add(Portrait);
                Box(Avatar, "ctb-ring");
                Letter = Moving(Root, "ctb-badge");
                _status = Box(Root, "ctb-status", true);
                _statusText = Ui.Label(_status, "ctb-status-text");
                _info = Box(Root, "ctb-info", true);
                _info.style.width = Info;
                _ticks = Ui.Label(_info, "ctb-ticks");
                _change = Ui.Label(_info, "ctb-change");
                Name = Moving(Root, "ctb-name");
                Name.style.right = RowWidth + 8;
                Ui.Show(Name, false); Ui.Show(Letter, false); Ui.Show(_status, false); Ui.Show(_change, false);
            }

            private static VisualElement Box(VisualElement parent, string style, bool moves = false)
            {
                var e = new VisualElement { pickingMode = PickingMode.Ignore };
                // set before it joins the panel: a moving element keeps its own transform, so a slide repaints nothing
                if (moves) e.usageHints = UsageHints.DynamicTransform;
                e.AddToClassList(style);
                parent.Add(e);
                return e;
            }

            private static Label Moving(VisualElement parent, string style)
            {
                var e = new Label { enableRichText = false, pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
                e.AddToClassList(style);
                parent.Add(e);
                return e;
            }

            internal void Reset()
            {
                _shownTicks = -1; _shownChange = 0; _shownStatus = -1;
                Ui.Show(_change, false);
            }

            internal void Show(in CtbModel.Row row, BattlerInfo b, bool big, bool focus, bool acting, bool previewing, bool pick)
            {
                if (big != _big)
                {
                    _big = big;
                    Root.style.height = big ? Big : Small;
                    Ui.Show(Name, big);
                }
                bool now = focus && (acting || row.Ticks == 0);
                if (_shownTicks != row.Ticks || now != _now)
                {
                    _shownTicks = row.Ticks; _now = now;
                    Ui.Text(_ticks, now ? "NOW" : Number(row.Ticks));
                    for (int i = 0; i < 3; i++)
                    {
                        float fill = CtbModel.BandFill(row.Ticks, i);
                        if (fill == _fill[i]) continue;
                        _fill[i] = fill;
                        _bands[i].style.width = Length.Percent(fill * 100);
                    }
                }
                int change = previewing ? (row.TicksChanged + 1000) << 8 | (Math.Clamp(row.Moved, -31, 31) + 64) : 0;
                if (previewing && row.TicksChanged == 0 && row.Moved == 0) change = 0;
                if (change != _shownChange)
                {
                    _shownChange = change;
                    Ui.Show(_change, change != 0);
                    if (change != 0)
                    {
                        Ui.Text(_change, Change(row.TicksChanged, row.Moved));
                        bool later = row.TicksChanged > 0 || row.TicksChanged == 0 && row.Moved < 0;
                        _change.EnableInClassList("ctb-change-late", later);
                        _change.EnableInClassList("ctb-change-soon", !later);
                    }
                }
                int status = (b.Haste ? 1 : 0) | (b.Slow ? 2 : 0);
                if (status != _shownStatus)
                {
                    _shownStatus = status;
                    Ui.Show(_status, status != 0);
                    Ui.Text(_statusText, (status & 1) != 0 ? "H" : "S");
                    _status.EnableInClassList("ctb-status-haste", (status & 1) != 0);
                    _status.EnableInClassList("ctb-status-slow", status == 2);
                }
                Root.EnableInClassList("ctb-now", focus);
                Root.EnableInClassList("ctb-target", row.Target);
                Root.EnableInClassList("ctb-landing", row.Landing);
                if (pick != Pick)
                {
                    Pick = pick;
                    Root.pickingMode = pick ? PickingMode.Position : PickingMode.Ignore;
                    Root.EnableInClassList("ctb-pick", pick);
                }
            }

            /// <summary>Where the row belongs now; it slides there from where it is.</summary>
            internal void MoveTo(float y, float x, float scale)
            {
                if (Fresh)
                {
                    // a new row fades in at its place, from a little to the right
                    Fresh = false;
                    _y = y; _x = x + 18; _scale = scale; _alpha = 0;
                    _toY = y; _toX = x; _toScale = scale; _toAlpha = 1;
                    Start();
                    return;
                }
                if (y == _toY && x == _toX && scale == _toScale && _toAlpha == 1) return;
                _toY = y; _toX = x; _toScale = scale; _toAlpha = 1;
                Start();
            }

            internal void Leave() { Leaving = true; Fade(0); }

            internal void Fade(float alpha) { _toAlpha = alpha; Start(); }

            private void Start()
            {
                _fromY = _y; _fromX = _x; _fromScale = _scale; _fromAlpha = _alpha;
                T = 0;
                Apply();
            }

            internal void Apply()
            {
                float u = 1 - T, ease = 1 - u * u * u;
                _y = Mathf.LerpUnclamped(_fromY, _toY, ease); _x = Mathf.LerpUnclamped(_fromX, _toX, ease);
                _scale = Mathf.LerpUnclamped(_fromScale, _toScale, ease); _alpha = Mathf.LerpUnclamped(_fromAlpha, _toAlpha, ease);
                float height = _scale * Big, middle = height / 2, radius = middle;
                Root.style.translate = new Translate(0, _y);
                Root.style.opacity = _alpha;
                Avatar.style.translate = new Translate(_x - Half, middle - Half);
                Avatar.style.scale = new Scale(new Vector3(_scale, _scale, 1));
                _track.style.translate = new Translate(0, middle - 4);
                _info.style.translate = new Translate(0, middle - Small / 2);
                Letter.style.translate = new Translate(_x + radius * .70f - 9, middle + radius * .70f - 9);
                _status.style.translate = new Translate(_x + radius * .70f - 8, middle - radius * .70f - 8);
                Name.style.translate = new Translate(0, middle - 15);
            }
        }
    }
}
