// FFXU (lane R10, falling-water): the checks' way to the falls (a walk, a battle) and their framing.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.Effects;
using FFXU.Runtime.SelfTests;
using UnityEngine;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>
    /// Lane R10, for the probe and the gallery: <c>--falling-water-walk=MAP,...</c> walks on to those maps (the room
    /// check's walker; <c>/</c> between alternatives), <c>--battle=F,G,N</c> then starts a battle and waits
    /// <c>--falling-water-battle-wait=S</c> (8) seconds; the room settles 3 s more.
    /// </summary>
    internal sealed class FallingWaterPlace
    {
        internal string? Error;
        internal bool Battle;

        internal bool Settled(GameHost host) => host.View.Current is { } s && (s.World.PlayerControl || Battle && s.World.Battle)
            && !s.World.MapChange && StateView3D.Instance?.MapLevel == s.World.Level;

        internal IEnumerator Reach(GameHost host, GameObject on, Func<bool> late)
        {
            while (!late() && !Settled(host)) yield return null;
            var walker = RoomAnimTest.Walker(on);
            foreach (var step in (GameSettings.Arg("falling-water-walk") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var targets = new List<int>();
                foreach (var w in step.Split('/'))
                    if (int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m)) targets.Add(m);
                if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                yield return walker.Walk(host, targets, late);
                if (walker.Error != null) { Error = "walk: " + walker.Error; yield break; }
                while (!late() && !Settled(host)) yield return null;
            }
            if (GameSettings.Arg("battle") is { } battle)
            {
                var p = battle.Split(',');
                if (p.Length != 3 || host.Game?.RequestBattle(int.Parse(p[0], CultureInfo.InvariantCulture),
                        int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture)) != true)
                { Error = "the battle was refused"; yield break; }
                Battle = true;
                while (!late() && host.View.Current is not { World: { Battle: true } }) yield return null;
                while (!late() && !Settled(host)) yield return null;
                double wait = Time.realtimeSinceStartupAsDouble + GameSettings.Int("falling-water-battle-wait", 8);
                while (Time.realtimeSinceStartupAsDouble < wait) yield return null;
            }
            // the room's people, props and effects settle a moment after the room
            double settle = Time.realtimeSinceStartupAsDouble + 3;
            while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
            if (late()) Error = "timed out before the room settled";
        }

        /// <summary>
        /// Puts the check camera where it sees <paramref name="box"/> whole, from the game camera's side, at
        /// <paramref name="zoom"/> times the distance that fills about 85% of the height (30° field of view).
        /// </summary>
        internal static void Frame(StateView3D world, Bounds box, float zoom = 1)
        {
            var camera = StateView3D.ClassicCamera;
            if (camera == null) return;
            Vector3 from = camera.transform.position, at = box.center;
            Vector3 dir = at - from; dir.y *= .3f;
            if (dir.sqrMagnitude < 1e-3f) dir = camera.transform.forward;
            dir.Normalize();
            float radius = Mathf.Max(box.extents.magnitude, 10);
            float distance = radius / Mathf.Tan(15 * Mathf.Deg2Rad) / .85f * zoom;
            world.CloseUp = (at - dir * distance + Vector3.up * radius * .15f * zoom, at);
        }

        /// <summary>The box around the listed falls of the capture shown (<paramref name="ids"/>: only those, when given).</summary>
        internal static Bounds? Falls(EffectDrawView draw, bool sheetsOnly, ICollection<string>? ids = null)
        {
            var c = draw.Capture;
            Bounds box = default; bool any = false;
            for (int i = 0; i < c.Draws.Count; i++)
            {
                string? id = draw.IdOf(i);
                if (!FallingWaterRules.Effect(id, out var part)) continue;
                if (ids != null && ids.Count > 0 ? !ids.Contains(id!) : sheetsOnly && part != FallingWaterRules.Part.Sheet) continue;
                var d = c.Draws[i];
                for (int k = d.First; k < d.First + d.VisibleVertices && k < c.VertexCount; k++)
                {
                    var p = c.Positions[k];
                    if (!EffectDrawView.Blendable(p, c.Colours[k])) continue;
                    if (!any) { box = new Bounds(p, Vector3.zero); any = true; } else box.Encapsulate(p);
                }
            }
            return any ? box : (Bounds?)null;
        }
    }
}
