// FFXU (lane B600, mp-figures): the figures mods show beside the leader (other players of a session), as data: who owns
// each, which party member it is, its name tag, and the poses received for it. Drawing is RemoteFigureStage's; the
// rules both need (which clip a pose plays, when the field shows figures, where the feet go) are here, pure, for the
// tests. Nothing of this reaches the game: no actor, no collision, no game memory, nothing in a save.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Field
{
    /// <summary>One figure a mod shows (mod API 60's handle holds it).</summary>
    internal sealed class RemoteFigure
    {
        public readonly string Owner;
        public readonly RemoteFigurePlayout Playout = new RemoteFigurePlayout();
        /// <summary>Who it is, by <see cref="WalkModel.Member.Key"/> (<see cref="RemoteFigures.Supported"/>); 0 for a fiend.</summary>
        public int Model;
        /// <summary>Lane mp-fiends-host: the monster it is, 1 to <see cref="RemoteFigures.MaxFiend"/>; 0 for a party member. A
        /// figure stays what it was made as.</summary>
        public int Fiend;
        public string Name = "";
        public Color32 Color = new Color32(255, 255, 255, 255);
        public bool Visible = true;
        public bool Removed { get; internal set; }

        public RemoteFigure(string owner, int model, int fiend = 0) { Owner = owner; Model = model; Fiend = fiend; }
    }

    internal static class RemoteFigures
    {
        /// <summary>Figures one mod may have, and all mods together (each is a skinned character drawn every frame).</summary>
        public const int MaxPerOwner = 8, MaxTotal = 16;
        /// <summary>The same for fiends, counted apart: a mod that shows other players and fiends has room for both.</summary>
        public const int MaxFiendsPerOwner = 16, MaxFiends = 24;
        /// <summary>The highest number a monster's model can have (<c>mNNN</c>).</summary>
        public const int MaxFiend = 999;
        public const int MaxNameLetters = 24;
        /// <summary>Characters of a given name that are read at all (a text of nothing but unseen ones is not walked through).</summary>
        public const int MaxNameScan = 256;
        public const string TooMany = "too many figures", NoModel = "model not supported yet", Gone = "removed",
            NoFiend = "fiend must be 1 to 999";

        private static readonly List<RemoteFigure> Figures = new List<RemoteFigure>(MaxTotal + MaxFiends);

        /// <summary>The live figures, in the order they were made.</summary>
        public static IReadOnlyList<RemoteFigure> All => Figures;

        /// <summary>The clock poses arrive and are drawn on (real time: the other player's game does not pause with ours).</summary>
        public static double NowMs => ClockForTest?.Invoke() ?? Time.realtimeSinceStartupAsDouble * 1000.0;
        internal static Func<double>? ClockForTest;

        /// <summary>Whether there is a figure of <paramref name="model"/>: the party's 1 to 7, and (lane B618) the people of the
        /// story in <see cref="WalkModel.Members"/>, by the numbers the desktop multiplayer mod has for them.</summary>
        public static bool Supported(int model) => WalkModel.TryByKey(model, out _);

        /// <summary>The member's standard field model, on whose skeleton its own clips are.</summary>
        public static string StandardModel(int model) => WalkModel.TryByKey(model, out var m) ? m.Standard : "";

        private static readonly string?[] FiendModels = new string?[MaxFiend + 1];

        /// <summary>
        /// A fiend's model, "" for a number that is none. Made here from the number alone: nothing a mod writes becomes part of a
        /// name that reaches the archive. Both looks draw the same one, monsters have no other.
        /// </summary>
        public static string FiendModel(int fiend) => fiend < 1 || fiend > MaxFiend ? ""
            : FiendModels[fiend] ??= "m" + fiend.ToString("000", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The model drawn: the HD one while the high-detail field models are on (never in Classic).</summary>
        public static string DrawnModel(int model, bool highDetail) =>
            WalkModel.TryByKey(model, out var m) ? highDetail ? m.HighDetail : m.Standard : "";

        /// <summary>
        /// The model to load: <see cref="DrawnModel"/>, or the standard one when the HD one could not be read
        /// (<paramref name="unreadable"/>) or could not be made for this figure (<paramref name="broken"/> names it).
        /// </summary>
        public static string WantedModel(int model, bool highDetail, bool unreadable, string broken)
        {
            string want = DrawnModel(model, highDetail);
            return unreadable || want == broken ? StandardModel(model) : want;
        }

        /// <summary>A new figure for <paramref name="owner"/>, or null with the reason.</summary>
        public static RemoteFigure? Add(string owner, int model, out string why)
        {
            if (!Supported(model)) { why = NoModel; return null; }
            return Add(new RemoteFigure(owner, model), MaxPerOwner, MaxTotal, out why);
        }

        /// <summary>
        /// A new fiend for <paramref name="owner"/>, or null with the reason. Whether the game has a monster of that number shows
        /// when its model is read: one it has not is drawn as a mark on the ground (RemoteFigureStage).
        /// </summary>
        public static RemoteFigure? AddFiend(string owner, int fiend, out string why)
        {
            if (FiendModel(fiend).Length == 0) { why = NoFiend; return null; }
            return Add(new RemoteFigure(owner, 0, fiend), MaxFiendsPerOwner, MaxFiends, out why);
        }

        private static RemoteFigure? Add(RemoteFigure f, int most, int mostOfAll, out string why)
        {
            int own = 0, all = 0;
            for (int i = 0; i < Figures.Count; i++)
            {
                if ((Figures[i].Fiend != 0) != (f.Fiend != 0)) continue;
                all++;
                if (Figures[i].Owner == f.Owner) own++;
            }
            if (own >= most || all >= mostOfAll) { why = TooMany; return null; }
            why = "";
            Figures.Add(f);
            if (Application.isPlaying) RemoteFigureStage.Ensure();
            return f;
        }

        public static void Remove(RemoteFigure figure)
        {
            figure.Removed = true;
            Figures.Remove(figure);
        }

        /// <summary>A mod stopped (reloaded, disabled, failed): its figures go with it.</summary>
        public static void RemoveOwner(string owner)
        {
            for (int i = Figures.Count - 1; i >= 0; i--)
                if (Figures[i].Owner == owner) Remove(Figures[i]);
        }

        /// <summary>
        /// A name as its tag shows it: on one line, at most <see cref="MaxNameLetters"/> letters, without the characters
        /// that draw nothing or turn the text around (another player chose it).
        /// </summary>
        public static string CutName(string name)
        {
            var b = new System.Text.StringBuilder(MaxNameLetters);
            int letters = 0;
            for (int i = 0; i < name.Length && i < MaxNameScan && letters < MaxNameLetters; i++)
            {
                char c = name[i];
                if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
                {
                    b.Append(c).Append(name[++i]);
                    letters++;
                    continue;
                }
                if (char.IsSurrogate(c)) continue;
                if (char.IsWhiteSpace(c)) c = ' ';
                else if (char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) continue;
                b.Append(c);
                letters++;
            }
            return b.ToString().Trim();
        }

        internal static void ResetForTest()
        {
            for (int i = Figures.Count - 1; i >= 0; i--) Remove(Figures[i]);
            ClockForTest = null;
        }

        /// <summary>
        /// Which of its clips a figure plays, by the game's own rule for a walking character (the move motion step): over
        /// the run threshold it runs, at any other speed it walks, at 0 it stands. A sender that does not know its motion
        /// speed (gait -1) is judged by its ground speed.
        /// </summary>
        public static WalkModel.Move MoveFor(in RemoteFigureState s)
        {
            float gait = s.Gait >= 0f ? s.Gait : s.Speed / RemoteFigurePlayout.SpeedPerGait;
            if (gait > RemoteFigurePlayout.RunGait) return WalkModel.Move.Run;
            return gait > 0f ? WalkModel.Move.Walk : WalkModel.Move.Stand;
        }

        /// <summary>
        /// The root's turn for a facing of <paramref name="radians"/> (cos, sin in the game's X, Z): the models look along
        /// -z of their root.
        /// </summary>
        public static Quaternion Turn(float radians) => Quaternion.Euler(0f, -radians * Mathf.Rad2Deg - 90f, 0f);

        /// <summary>What decides whether the field shows figures this frame.</summary>
        internal struct Scene
        {
            /// <summary>A field room is loaded, drawn and not being left.</summary>
            public bool FieldRoom, Loading, Battle;
            /// <summary>The field is the player's (<see cref="WalkModel.Gate"/>: no story scene directs the shot).</summary>
            public bool Playing;
            /// <summary>A movie, a full screen of the game's own, or a save screen covers the field.</summary>
            public bool Covered;
            /// <summary>Something lies over the field that name tags must not show through or beside (Esc menu, map).</summary>
            public bool Overlaid;
            public int Room;
        }

        public static bool FieldShows(in Scene s) => s.FieldRoom && !s.Loading && !s.Battle && s.Playing && !s.Covered;

        /// <summary>Whether <paramref name="f"/> is drawn: its newest pose must be of the room the player is in.</summary>
        public static bool Shown(RemoteFigure f, in Scene s) =>
            FieldShows(s) && !f.Removed && f.Visible && f.Playout.Count > 0 && f.Playout.Newest.Room == s.Room;

        public static bool TagShown(RemoteFigure f, in Scene s) => !s.Overlaid && f.Name.Length > 0 && Shown(f, s);

        /// <summary>How far the walk mesh may be from the received height and still be the floor the player stands on
        /// (beyond it: a lift, a ladder, a jump, or a floor of another storey: the received height is right).</summary>
        public const float FloorReach = 4f;

        /// <summary>Eases <paramref name="from"/> toward <paramref name="to"/> at any frame rate (a stair edge is no jump).</summary>
        public static float Ease(float from, float to, float dt) => Mathf.Lerp(to, from, Mathf.Exp(-Mathf.Max(0f, dt) / 0.06f));

        /// <summary>
        /// The height the feet are drawn at this frame: the ground under them went from <paramref name="was"/> to
        /// <paramref name="to"/> while they moved <paramref name="moved"/>. A slope (or a lift that carries them) is followed
        /// as it is, or they would sink into it by the ease's delay; a height that no way of that length gives is eased.
        /// </summary>
        public static float FloorStep(float drawn, float was, float to, float moved, float dt) =>
            Ease(Mathf.Abs(to - was) <= Steepest * moved ? drawn + (to - was) : drawn, to, dt);

        /// <summary>Rise over way of the steepest ground that is followed at once (about 63 degrees).</summary>
        private const float Steepest = 2f;

        /// <summary>Where a clip of <paramref name="length"/> seconds is, <paramref name="elapsed"/> seconds after it began, looped.</summary>
        public static float ClipSeconds(double elapsed, double length)
        {
            if (!(length > 0) || !double.IsFinite(elapsed)) return 0f;
            double t = elapsed % length;
            return (float)(t < 0 ? t + length : t);
        }
    }
}
