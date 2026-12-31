// FFXU (lane B320, boss-bars): mod API version 14 — retained GPU-mesh HUD elements (ffxu.draw), battler ownership
// priority claims (ffxu.ui.claim / unclaim / claimed), declarative Settings › Mods rows (ffxu.ui.settings), and
// read-only battle metadata on ffxu.state / battlers (monster_id, raw_hp, raw_max_hp, overkill, targeted, depth,
// battle_scene, acting_actor, acting_command, battle_menu, battle_help).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public const int MaxHudGroups = 24, MaxHudBars = 32, MaxHudPlates = 32, MaxHudTexts = 64, MaxHudFloats = 64, MaxHudFloatsPerMod = 16, MaxModSettings = 32;
        /// <summary>The most choices a <c>ffxu.ui.settings</c> row keeps, and below API 72, where the rest go without a word.</summary>
        public const int MaxChoices = 32, MaxChoicesBefore72 = 16;

        public sealed partial class Mod
        {
            internal readonly List<ModHudGroup> HudGroups = new List<ModHudGroup>();
            internal readonly List<ModHudBar> HudBars = new List<ModHudBar>();
            internal readonly List<ModHudPlate> HudPlates = new List<ModHudPlate>();
            internal readonly List<ModHudText> HudTexts = new List<ModHudText>();
            internal readonly HashSet<string> SettingsChosen = new HashSet<string>(StringComparer.Ordinal);
            internal readonly List<ModSettingDef> SettingDefs = new List<ModSettingDef>();
            internal Table SettingsData;
            internal int HudClearSeq;
            public IReadOnlyList<ModSettingDef> DeclaredSettings => SettingDefs;
        }

        private readonly List<ModHudGroup> _hudGroups = new List<ModHudGroup>();
        private readonly List<ModHudBar> _hudBars = new List<ModHudBar>();
        private readonly List<ModHudPlate> _hudPlates = new List<ModHudPlate>();
        private readonly List<ModHudText> _hudTexts = new List<ModHudText>();
        private readonly List<ModHudFloatTrigger> _hudFloats = new List<ModHudFloatTrigger>();
        private readonly ModBattlerClaims _claims = new ModBattlerClaims();
        private long _hudOrder, _hudFloatSeq;
        private int _hudClearGen;

        public IReadOnlyList<ModHudGroup> HudGroups => _hudGroups;
        public IReadOnlyList<ModHudBar> HudBars => _hudBars;
        public IReadOnlyList<ModHudPlate> HudPlates => _hudPlates;
        public IReadOnlyList<ModHudText> HudTexts => _hudTexts;
        public IReadOnlyList<ModHudFloatTrigger> HudFloats => _hudFloats;
        public ModBattlerClaims Claims => _claims;
        public int HudVersion { get; private set; }
        public int SettingsVersion { get; private set; }
        /// <summary>Where user-changed mod settings overrides live (<c>&lt;data&gt;/mod-settings</c>); null disables disk writes.</summary>
        public string SettingsFolder;

        internal void ClearConsumedFloats(long upToSeq)
        {
            for (int i = _hudFloats.Count - 1; i >= 0; i--)
                if (_hudFloats[i].Seq <= upToSeq) _hudFloats.RemoveAt(i);
        }

        private void Api14(Mod m, Table ffxu, Table ui)
        {
            m.HudClearSeq = ++_hudClearGen;
            var script = m.Script;
            var draw = new Table(script);
            draw.Set("group", DynValue.NewCallback((c, a) => HudGroupCall(m, a), "group"));
            draw.Set("bar", DynValue.NewCallback((c, a) => HudBarCall(m, a), "bar"));
            draw.Set("plate", DynValue.NewCallback((c, a) => HudPlateCall(m, a), "plate"));
            draw.Set("text", DynValue.NewCallback((c, a) => HudTextCall(m, a), "text"));
            draw.Set("float", DynValue.NewCallback((c, a) => HudFloatCall(m, a), "float"));
            draw.Set("update", DynValue.NewCallback((c, a) => HudUpdateCall(m, a), "update"));
            draw.Set("remove", DynValue.NewCallback((c, a) => { UiCall(m, "draw.remove"); return DynValue.NewBoolean(HudRemove(m, a.AsType(0, "remove", DataType.String).String)); }, "remove"));
            draw.Set("clear", DynValue.NewCallback((c, a) => { UiCall(m, "draw.clear"); HudClearMod(m); return DynValue.True; }, "clear"));
            ffxu.Set("draw", ReadOnly(m, draw, "ffxu.draw"));

            ui.Set("claim", DynValue.NewCallback((c, a) => ClaimCall(m, a), "claim"));
            ui.Set("unclaim", DynValue.NewCallback((c, a) => UnclaimCall(m, a), "unclaim"));
            ui.Set("claimed", DynValue.NewCallback((c, a) => ClaimedCall(m, a), "claimed"));
            ui.Set("settings", DynValue.NewCallback((c, a) => SettingsDefCall(m, a), "settings"));
        }

        private void StopApi14(Mod m, bool keepSettings = false)
        {
            HudClearMod(m);
            _claims.ClearMod(m.Id);
            if (keepSettings)
            {
                // Lane B357: keep declared setting definitions and current values when the player turns a mod off
                // so an open settings panel remains inspectable and editable (with the off-mod warning) while dropping
                // every MoonSharp closure so no script state leaks.
                for (int i = 0; i < m.SettingDefs.Count; i++) m.SettingDefs[i].OnChange = null;
            }
            else if (m.SettingDefs.Count > 0)
            {
                m.SettingDefs.Clear();
                SettingsVersion++;
            }
            m.SettingsData = null;
        }

        private void HudClearMod(Mod m)
        {
            m.HudClearSeq = ++_hudClearGen;
            if (m.HudGroups.Count > 0)
            {
                foreach (var g in m.HudGroups)
                {
                    _hudGroups.Remove(g);
                    _claims.Remove(m.Id, "group:" + g.Id);
                }
                m.HudGroups.Clear();
            }
            if (m.HudBars.Count > 0) { foreach (var b in m.HudBars) _hudBars.Remove(b); m.HudBars.Clear(); }
            if (m.HudPlates.Count > 0) { foreach (var p in m.HudPlates) _hudPlates.Remove(p); m.HudPlates.Clear(); }
            if (m.HudTexts.Count > 0) { foreach (var t in m.HudTexts) _hudTexts.Remove(t); m.HudTexts.Clear(); }
            for (int i = _hudFloats.Count - 1; i >= 0; i--)
                if (_hudFloats[i].ModId == m.Id) _hudFloats.RemoveAt(i);
            for (int i = _hudWords.Count - 1; i >= 0; i--) // lane B412: ffxu.draw.clear() and a stop drop waiting float words
                if (_hudWords[i].ModId == m.Id) _hudWords.RemoveAt(i);
            HudVersion++;
        }

        private bool HudRemove(Mod m, string id)
        {
            bool removed = false;
            for (int i = m.HudGroups.Count - 1; i >= 0; i--)
            {
                if (m.HudGroups[i].Id != id) continue;
                var g = m.HudGroups[i];
                m.HudGroups.RemoveAt(i);
                _hudGroups.Remove(g);
                _claims.Remove(m.Id, "group:" + id);
                removed = true;
            }
            for (int i = m.HudBars.Count - 1; i >= 0; i--)
                if (m.HudBars[i].Id == id || m.HudBars[i].GroupId == id) { _hudBars.Remove(m.HudBars[i]); m.HudBars.RemoveAt(i); removed = true; }
            for (int i = m.HudPlates.Count - 1; i >= 0; i--)
                if (m.HudPlates[i].Id == id || m.HudPlates[i].GroupId == id) { _hudPlates.Remove(m.HudPlates[i]); m.HudPlates.RemoveAt(i); removed = true; }
            for (int i = m.HudTexts.Count - 1; i >= 0; i--)
                if (m.HudTexts[i].Id == id || m.HudTexts[i].GroupId == id) { _hudTexts.Remove(m.HudTexts[i]); m.HudTexts.RemoveAt(i); removed = true; }
            if (removed) HudVersion++;
            return removed;
        }

        // ---- ffxu.draw.* --------------------------------------------------------------------------------------------

        private static readonly string[] HudAnchorNames = { "top", "top_left", "top_right", "left", "center", "right", "bottom_left", "bottom", "bottom_right" };
        private static readonly string[] BarShapeNames = { "tapered", "rounded", "slanted" };
        private static readonly string[] TrackStyleNames = { "glass", "tinted_glass", "solid" };
        private static readonly string[] PlateStyleNames = { "ink", "tile", "numbers", "bare", "co_boss" };
        private static readonly string[] AvoidHudNames = { "move_up", "fade", "hide", "none" };
        private static readonly string[] OverlapNames = { "stack", "fade", "none" };
        private static readonly string[] FloatKindNames = { "hit", "heal", "kill", "overkill" };

        private DynValue HudGroupCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.group");
            string id = ValidateHudId(a.AsType(0, "group", DataType.String).String, "ffxu.draw.group");
            var spec = a.AsType(1, "group", DataType.Table).Table;
            ModHudGroup g = FindGroup(m, id);
            bool added = g == null;
            if (added)
            {
                if (m.HudGroups.Count >= MaxHudGroups) throw new ScriptRuntimeException($"ffxu.draw.group: at most {MaxHudGroups} groups per mod");
                g = new ModHudGroup { ModId = m.Id, Id = id, Order = ++_hudOrder, ClearSeq = m.HudClearSeq };
            }
            ApplyGroupSpec(m, g, spec, added);
            if (added) { m.HudGroups.Add(g); _hudGroups.Add(g); HudVersion++; }
            return DynValue.True;
        }

        private DynValue HudBarCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.bar");
            string id = ValidateHudId(a.AsType(0, "bar", DataType.String).String, "ffxu.draw.bar");
            var spec = a.AsType(1, "bar", DataType.Table).Table;
            ModHudBar b = FindBar(m, id);
            bool added = b == null;
            if (added)
            {
                if (m.HudBars.Count >= MaxHudBars) throw new ScriptRuntimeException($"ffxu.draw.bar: at most {MaxHudBars} bars per mod");
                b = new ModHudBar { ModId = m.Id, Id = id, Order = ++_hudOrder };
            }
            ApplyBarSpec(b, spec, added);
            if (added) { m.HudBars.Add(b); _hudBars.Add(b); HudVersion++; }
            return DynValue.True;
        }

        private DynValue HudPlateCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.plate");
            string id = ValidateHudId(a.AsType(0, "plate", DataType.String).String, "ffxu.draw.plate");
            var spec = a.AsType(1, "plate", DataType.Table).Table;
            ModHudPlate p = FindPlate(m, id);
            bool added = p == null;
            if (added)
            {
                if (m.HudPlates.Count >= MaxHudPlates) throw new ScriptRuntimeException($"ffxu.draw.plate: at most {MaxHudPlates} plates per mod");
                p = new ModHudPlate { ModId = m.Id, Id = id, Order = ++_hudOrder };
            }
            ApplyPlateSpec(p, spec, added);
            if (added) { m.HudPlates.Add(p); _hudPlates.Add(p); HudVersion++; }
            return DynValue.True;
        }

        private DynValue HudTextCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.text");
            string id = ValidateHudId(a.AsType(0, "text", DataType.String).String, "ffxu.draw.text");
            var spec = a.AsType(1, "text", DataType.Table).Table;
            ModHudText t = FindText(m, id);
            bool added = t == null;
            if (added)
            {
                if (m.HudTexts.Count >= MaxHudTexts) throw new ScriptRuntimeException($"ffxu.draw.text: at most {MaxHudTexts} texts per mod");
                t = new ModHudText { ModId = m.Id, Id = id, Order = ++_hudOrder };
            }
            ApplyTextSpec(t, spec, added);
            if (added) { m.HudTexts.Add(t); _hudTexts.Add(t); HudVersion++; }
            return DynValue.True;
        }

        private DynValue HudFloatCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.float");
            string groupId = ValidateHudId(a.AsType(0, "float", DataType.String).String, "ffxu.draw.float");
            if (FindGroup(m, groupId) == null) return DynValue.False;
            var spec = a.AsType(1, "float", DataType.Table).Table;
            int val = (int)Clamp(Number(spec, "value", 0), -99999999, 99999999);
            if (val == 0) return DynValue.False;
            var kind = (ModHudFloatKind)Choice(spec, "kind", FloatKindNames, 0, new Where("ffxu.draw.float"));
            int ovStyle = (int)Clamp(Number(spec, "overkill_style", 0), 0, 3);
            float scale = (float)Clamp(Number(spec, "scale", 1), 0.4, 2.5);
            float x = (float)Clamp(Number(spec, "x", 0), -4000, 4000);
            float y = (float)Clamp(Number(spec, "y", 0), -4000, 4000);
            string ch = Clip(Text(spec, "channel", "default"), 32);
            bool promote = !spec.Get("promote").IsNil() && spec.Get("promote").CastToBool();
            int modFloats = 0, firstModIdx = -1;
            for (int i = 0; i < _hudFloats.Count; i++)
            {
                if (_hudFloats[i].ModId != m.Id) continue;
                if (firstModIdx < 0) firstModIdx = i;
                modFloats++;
            }
            if (modFloats >= MaxHudFloatsPerMod && firstModIdx >= 0) _hudFloats.RemoveAt(firstModIdx);
            else if (_hudFloats.Count >= MaxHudFloats) return DynValue.False;
            if (DamageTrace.On)
                DamageTrace.Log($"float mod={m.Id} group={groupId} channel={ch} value={val} kind={kind} promote={(promote ? 1 : 0)} seq={_hudFloatSeq + 1}");
            _hudFloats.Add(new ModHudFloatTrigger
            {
                ModId = m.Id, GroupId = groupId, Channel = ch, X = x, Y = y, Value = val,
                Kind = kind, OverkillStyle = ovStyle, Scale = scale, Promote = promote, Seq = ++_hudFloatSeq,
            });
            return DynValue.True;
        }

        private DynValue HudUpdateCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "draw.update");
            string id = ValidateHudId(a.AsType(0, "update", DataType.String).String, "ffxu.draw.update");
            var patch = a.AsType(1, "update", DataType.Table).Table;
            if (FindGroup(m, id) is { } g) { ApplyGroupSpec(m, g, patch, false); return DynValue.True; }
            if (FindBar(m, id) is { } b) { ApplyBarSpec(b, patch, false); return DynValue.True; }
            if (FindPlate(m, id) is { } p) { ApplyPlateSpec(p, patch, false); return DynValue.True; }
            if (FindText(m, id) is { } t) { ApplyTextSpec(t, patch, false); return DynValue.True; }
            return DynValue.False;
        }

        private void ApplyGroupSpec(Mod m, ModHudGroup g, Table t, bool isNew)
        {
            var where = new Where("ffxu.draw.group");
            if (!t.Get("parent").IsNil())
            {
                string nextParent = Clip(Text(t, "parent", ""), 64);
                if (!string.Equals(g.ParentId, nextParent, StringComparison.Ordinal)) { g.ParentId = nextParent; if (!isNew) HudVersion++; }
            }
            if (!t.Get("anchor").IsNil()) g.Anchor = (ModHudAnchor)Choice(t, "anchor", HudAnchorNames, 0, where);
            if (!t.Get("show").IsNil()) g.Show = Show(t, m.Manifest.Api);
            if (!t.Get("x").IsNil()) g.X = (float)Clamp(Number(t, "x", g.X), -4000, 4000);
            if (!t.Get("y").IsNil()) g.Y = (float)Clamp(Number(t, "y", g.Y), -4000, 4000);
            if (!t.Get("width").IsNil()) g.Width = (float)Clamp(Number(t, "width", g.Width), 0, 2400);
            if (!t.Get("height").IsNil()) g.Height = (float)Clamp(Number(t, "height", g.Height), 0, 1400);
            if (!t.Get("min_width").IsNil()) g.MinWidth = (float)Clamp(Number(t, "min_width", g.MinWidth), 80, 2400);
            if (!t.Get("max_width").IsNil()) g.MaxWidth = (float)Clamp(Number(t, "max_width", g.MaxWidth), 80, 2400);
            if (!t.Get("auto_width").IsNil()) g.AutoWidth = t.Get("auto_width").CastToBool();
            if (!t.Get("follow").IsNil()) g.Follow = t.Get("follow").Type == DataType.Boolean && !t.Get("follow").Boolean ? -1 : (int)Clamp(Number(t, "follow", -1), -1, 31);
            if (!t.Get("gap").IsNil()) g.Gap = (float)Clamp(Number(t, "gap", g.Gap), 0, 128);
            if (!t.Get("visible").IsNil()) g.Visible = t.Get("visible").CastToBool();
            if (!t.Get("ending").IsNil()) g.Ending = t.Get("ending").CastToBool();
            if (!t.Get("fade").IsNil()) g.FadeDuration = (float)Clamp(Number(t, "fade", g.FadeDuration), 0, 5);
            if (!t.Get("hold").IsNil()) g.HoldDuration = (float)Clamp(Number(t, "hold", g.HoldDuration), 0, 10);
            if (!t.Get("keep_for_floats").IsNil()) g.KeepForFloats = t.Get("keep_for_floats").CastToBool();
            if (!t.Get("slide").IsNil()) g.SlideDuration = (float)Clamp(Number(t, "slide", g.SlideDuration), 0, 2);
            if (!t.Get("is_boss_band").IsNil()) g.IsBossBand = t.Get("is_boss_band").CastToBool();
            if (!t.Get("avoid_hud").IsNil()) g.AvoidHud = (ModHudAvoidHud)Choice(t, "avoid_hud", AvoidHudNames, 0, where);
            if (!t.Get("hud_fade").IsNil()) g.HudFadeAlpha = (float)Clamp(Number(t, "hud_fade", g.HudFadeAlpha), 0, 1);
            if (!t.Get("overlap").IsNil()) g.Overlap = (ModHudOverlap)Choice(t, "overlap", OverlapNames, 0, where);

            var scrim = t.Get("scrim");
            if (!scrim.IsNil())
            {
                if (scrim.Type == DataType.Boolean) g.Scrim = scrim.Boolean;
                else if (scrim.Type == DataType.Table)
                {
                    g.Scrim = true;
                    g.ScrimColor = ReadRgb(scrim.Table, "color", g.ScrimColor, where);
                    g.ScrimAlpha = (float)Clamp(Number(scrim.Table, "alpha", g.ScrimAlpha), 0, 1);
                    g.ScrimPadX = (float)Clamp(Number(scrim.Table, "pad_x", g.ScrimPadX), 0, 300);
                    g.ScrimRadiusY = (float)Clamp(Number(scrim.Table, "ry", g.ScrimRadiusY), 10, 300);
                    g.ScrimCenterY = (float)Clamp(Number(scrim.Table, "cy", g.ScrimCenterY), 0, 300);
                }
            }
            if (t.Get("shake").CastToBool()) g.ShakeSeq++;
            if (!t.Get("shake_amp").IsNil()) g.ShakeAmp = (float)Clamp(Number(t, "shake_amp", g.ShakeAmp), 0, 30);

            var owns = t.Get("owns");
            if (!owns.IsNil())
            {
                if (owns.Type == DataType.Boolean && !owns.Boolean)
                {
                    g.OwnsBattler = -1; g.OwnsKind = ModClaimKind.None;
                    _claims.Remove(m.Id, "group:" + g.Id);
                }
                else if (owns.Type == DataType.Table)
                {
                    g.OwnsBattler = (int)Clamp(Number(owns.Table, "battler", -1), -1, 31);
                    g.OwnsKind = ParseClaimKind(Text(owns.Table, "kind", "all"));
                    g.OwnsPriority = (int)Clamp(Number(owns.Table, "priority", 10), 1, 100);
                    _claims.Set(m.Id, "group:" + g.Id, g.OwnsBattler, g.OwnsKind, g.OwnsPriority, g.Visible && !g.Ending && (g.Show & ModShow.Battle) != 0);
                }
            }
            else if (g.OwnsBattler >= 0 && g.OwnsKind != ModClaimKind.None)
            {
                _claims.Set(m.Id, "group:" + g.Id, g.OwnsBattler, g.OwnsKind, g.OwnsPriority, g.Visible && !g.Ending && (g.Show & ModShow.Battle) != 0);
            }
            g.DirtyVersion++;
        }

        private void ApplyBarSpec(ModHudBar b, Table t, bool isNew)
        {
            var where = new Where("ffxu.draw.bar");
            if (!t.Get("group").IsNil())
            {
                string nextGroup = Clip(Text(t, "group", b.GroupId), 64);
                if (!string.Equals(b.GroupId, nextGroup, StringComparison.Ordinal)) { b.GroupId = nextGroup; if (!isNew) HudVersion++; }
            }
            if (!t.Get("shape").IsNil()) b.Shape = (ModHudBarShape)Choice(t, "shape", BarShapeNames, 0, where);
            if (!t.Get("x").IsNil()) b.X = (float)Clamp(Number(t, "x", b.X), -4000, 4000);
            if (!t.Get("y").IsNil()) b.Y = (float)Clamp(Number(t, "y", b.Y), -4000, 4000);
            if (!t.Get("width").IsNil()) b.Width = (float)Clamp(Number(t, "width", b.Width), 0, 2400);
            if (!t.Get("height").IsNil()) b.Height = (float)Clamp(Number(t, "height", b.Height), 2, 128);
            if (!t.Get("tip").IsNil()) b.Tip = (float)Clamp(Number(t, "tip", b.Tip), 0, 64);
            if (!t.Get("rim").IsNil()) b.Rim = (float)Clamp(Number(t, "rim", b.Rim), 0, 16);
            if (!t.Get("value").IsNil()) b.Value = (float)Clamp(Number(t, "value", b.Value), 0, 1);
            if (!t.Get("hp").IsNil()) b.Hp = (int)Clamp(Number(t, "hp", b.Hp), 0, 99999999);
            if (!t.Get("max_hp").IsNil()) b.MaxHp = (int)Clamp(Number(t, "max_hp", b.MaxHp), 0, 99999999);
            if (!t.Get("visible").IsNil()) b.Visible = t.Get("visible").CastToBool();
            if (!t.Get("hide_fill").IsNil()) b.HideFill = t.Get("hide_fill").CastToBool();
            if (!t.Get("horizontal").IsNil()) b.HorizontalFill = t.Get("horizontal").CastToBool();
            if (!t.Get("fill").IsNil()) b.Fill = ReadPalette(t.Get("fill"), b.Fill, where);
            if (!t.Get("fill_left").IsNil()) b.FillLeft = ReadRgb(t, "fill_left", b.FillLeft, where);
            if (!t.Get("fill_right").IsNil()) b.FillRight = ReadRgb(t, "fill_right", b.FillRight, where);
            if (!t.Get("full_color").IsNil()) b.FullColor = ReadRgb(t, "full_color", b.FullColor, where);
            if (!t.Get("full_glow").IsNil()) b.FullGlow = t.Get("full_glow").CastToBool();
            if (!t.Get("is_full").IsNil()) b.IsFull = t.Get("is_full").CastToBool();
            if (!t.Get("left_shade").IsNil()) b.LeftShade = t.Get("left_shade").CastToBool();
            if (!t.Get("lead_edge").IsNil()) b.LeadEdge = t.Get("lead_edge").CastToBool();
            if (!t.Get("top_sheen").IsNil()) b.TopSheen = t.Get("top_sheen").CastToBool();
            if (!t.Get("critical_pulse").IsNil()) b.CriticalPulse = t.Get("critical_pulse").CastToBool();
            if (!t.Get("track").IsNil()) b.Track = (ModHudTrackStyle)Choice(t, "track", TrackStyleNames, 0, where);
            if (!t.Get("track_color").IsNil()) b.TrackColor = ReadRgb(t, "track_color", b.TrackColor, where);
            if (!t.Get("tint_color").IsNil()) b.TintColor = ReadRgb(t, "tint_color", b.TintColor, where);
            if (!t.Get("rim_color").IsNil()) b.RimColor = ReadRgb(t, "rim_color", b.RimColor, where);
            if (!t.Get("rim_width").IsNil()) b.RimWidth = (float)Clamp(Number(t, "rim_width", b.RimWidth), 0, 8);
            if (!t.Get("rim_alpha").IsNil()) b.RimAlpha = (float)Clamp(Number(t, "rim_alpha", b.RimAlpha), 0, 1);
            if (!t.Get("rim_glow_color").IsNil()) b.RimGlowColor = ReadRgb(t, "rim_glow_color", b.RimGlowColor, where);
            if (!t.Get("rim_glow").IsNil()) b.RimGlowStrength = (float)Clamp(Number(t, "rim_glow", b.RimGlowStrength), 0, 1);
            if (!t.Get("chip").IsNil()) b.ChipEnabled = t.Get("chip").CastToBool();
            if (!t.Get("chip_sparks").IsNil()) b.ChipSparks = t.Get("chip_sparks").CastToBool();
            if (!t.Get("smooth_rise").IsNil()) b.SmoothRise = (float)Clamp(Number(t, "smooth_rise", b.SmoothRise), 0, 5);
            if (!t.Get("smooth_fall").IsNil()) b.SmoothFall = (float)Clamp(Number(t, "smooth_fall", b.SmoothFall), 0, 5);
            if (!t.Get("notches").IsNil()) b.Notches = t.Get("notches").CastToBool();
            if (!t.Get("stage").IsNil()) b.Stage = (int)Clamp(Number(t, "stage", b.Stage), 1, 10);
            if (!t.Get("stages").IsNil()) b.Stages = (int)Clamp(Number(t, "stages", b.Stages), 1, 10);
            if (!t.Get("final_form").IsNil()) b.FinalForm = t.Get("final_form").CastToBool();

            var ticks = t.Get("ticks");
            if (ticks.Type == DataType.Table)
            {
                int n = Math.Min(ticks.Table.Length, 12);
                if (b.Ticks.Length != n) b.Ticks = new float[n];
                for (int i = 0; i < n; i++)
                {
                    double raw = ticks.Table.Get(i + 1).CastToNumber() ?? 0;
                    b.Ticks[i] = (float)Clamp(double.IsNaN(raw) ? 0 : raw, 0, 1);
                }
            }
            var gems = t.Get("gems");
            if (gems.Type == DataType.Table)
            {
                int n = Math.Min(gems.Table.Length, 10);
                if (b.GemColors.Length != n) b.GemColors = new HudGemColors[n];
                for (int i = 0; i < n; i++)
                {
                    var gt = gems.Table.Get(i + 1);
                    if (gt.Type == DataType.Table)
                        b.GemColors[i] = new HudGemColors(
                            ReadRgb(gt.Table, "light", 0xFFF0C0, where),
                            ReadRgb(gt.Table, "mid", 0xF3B53A, where),
                            ReadRgb(gt.Table, "dark", 0x905808, where),
                            ReadRgb(gt.Table, "rim", 0x9AA0C4, where));
                }
            }
            if (t.Get("refill").CastToBool()) { b.RefillSeq++; b.RefillToFinal = t.Get("refill_to_final").CastToBool(); }
            if (t.Get("shatter").CastToBool()) b.ShatterSeq++;
            if (t.Get("snap").CastToBool()) b.SnapSeq++;
            b.DirtyVersion++;
        }

        private void ApplyPlateSpec(ModHudPlate p, Table t, bool isNew)
        {
            var where = new Where("ffxu.draw.plate");
            if (!t.Get("group").IsNil())
            {
                string nextGroup = Clip(Text(t, "group", p.GroupId), 64);
                if (!string.Equals(p.GroupId, nextGroup, StringComparison.Ordinal)) { p.GroupId = nextGroup; if (!isNew) HudVersion++; }
            }
            if (!t.Get("style").IsNil()) p.Style = (ModHudPlateStyle)Choice(t, "style", PlateStyleNames, 0, where);
            if (!t.Get("x").IsNil()) p.X = (float)Clamp(Number(t, "x", p.X), -4000, 4000);
            if (!t.Get("y").IsNil()) p.Y = (float)Clamp(Number(t, "y", p.Y), -4000, 4000);
            if (!t.Get("width").IsNil()) p.Width = (float)Clamp(Number(t, "width", p.Width), 24, 1600);
            if (!t.Get("height").IsNil()) p.Height = (float)Clamp(Number(t, "height", p.Height), 6, 200);
            if (!t.Get("compact_width").IsNil()) p.CompactWidth = (float)Clamp(Number(t, "compact_width", p.CompactWidth), 24, 600);
            if (!t.Get("visible").IsNil()) p.Visible = t.Get("visible").CastToBool();
            if (!t.Get("hide_fill").IsNil()) p.HideFill = t.Get("hide_fill").CastToBool();
            if (!t.Get("compact").IsNil()) p.Compact = t.Get("compact").CastToBool();
            if (!t.Get("dead").IsNil()) p.Dead = t.Get("dead").CastToBool();
            if (!t.Get("absent").IsNil()) p.Absent = t.Get("absent").CastToBool();
            if (!t.Get("name").IsNil()) p.Name = Clip(Text(t, "name", p.Name), 120);
            if (!t.Get("hp").IsNil()) p.Hp = (int)Clamp(Number(t, "hp", p.Hp), 0, 99999999);
            if (!t.Get("max_hp").IsNil()) p.MaxHp = (int)Clamp(Number(t, "max_hp", p.MaxHp), 0, 99999999);
            if (!t.Get("value").IsNil()) p.Value = (float)Clamp(Number(t, "value", p.Value), 0, 1);
            if (!t.Get("show_name").IsNil()) p.ShowName = t.Get("show_name").CastToBool();
            if (!t.Get("show_hp").IsNil()) p.ShowHp = t.Get("show_hp").CastToBool();
            if (!t.Get("show_max_hp").IsNil()) p.ShowMaxHp = t.Get("show_max_hp").CastToBool();
            if (!t.Get("font_name").IsNil()) p.FontName = Clip(Text(t, "font_name", p.FontName), 32);
            if (!t.Get("font_num").IsNil()) p.FontNum = Clip(Text(t, "font_num", p.FontNum), 32);
            if (!t.Get("name_size").IsNil()) p.NameSize = (float)Clamp(Number(t, "name_size", p.NameSize), 8, 48);
            if (!t.Get("hp_size").IsNil()) p.HpSize = (float)Clamp(Number(t, "hp_size", p.HpSize), 8, 48);
            if (!t.Get("fill").IsNil()) p.Fill = ReadPalette(t.Get("fill"), p.Fill, where);
            if (!t.Get("rim_color").IsNil()) p.RimColor = ReadRgb(t, "rim_color", p.RimColor, where);
            if (!t.Get("chip").IsNil()) p.ChipEnabled = t.Get("chip").CastToBool();
            if (!t.Get("has_gem").IsNil()) p.HasGem = t.Get("has_gem").CastToBool();
            if (t.Get("gem").Type == DataType.Table)
            {
                var gt = t.Get("gem").Table;
                p.HasGem = true;
                p.GemColor = new HudGemColors(ReadRgb(gt, "light", 0xFFF0C0, where), ReadRgb(gt, "mid", 0xF3B53A, where),
                    ReadRgb(gt, "dark", 0x905808, where), ReadRgb(gt, "rim", 0x9AA0C4, where));
            }
            if (!t.Get("has_od").IsNil()) p.HasOd = t.Get("has_od").CastToBool();
            if (!t.Get("od_value").IsNil()) p.OdValue = (float)Clamp(Number(t, "od_value", p.OdValue), 0, 1);
            if (!t.Get("od_full").IsNil()) p.OdFull = t.Get("od_full").CastToBool();
            if (!t.Get("track").IsNil()) p.Track = (ModHudTrackStyle)Choice(t, "track", TrackStyleNames, 2, where);
            if (!t.Get("tint_color").IsNil()) p.TintColor = ReadRgb(t, "tint_color", p.TintColor, where);
            if (t.Get("snap").CastToBool()) p.SnapSeq++;
            p.DirtyVersion++;
        }

        private void ApplyTextSpec(ModHudText x, Table t, bool isNew)
        {
            var where = new Where("ffxu.draw.text");
            if (!t.Get("group").IsNil())
            {
                string nextGroup = Clip(Text(t, "group", x.GroupId), 64);
                if (!string.Equals(x.GroupId, nextGroup, StringComparison.Ordinal)) { x.GroupId = nextGroup; if (!isNew) HudVersion++; }
            }
            if (!t.Get("text").IsNil()) x.Text = Clip(Text(t, "text", x.Text), 200);
            if (!t.Get("old_text").IsNil()) x.OldText = Clip(Text(t, "old_text", x.OldText), 200);
            if (!t.Get("suffix").IsNil()) x.Suffix = Clip(Text(t, "suffix", x.Suffix), 64);
            if (!t.Get("font").IsNil()) x.Font = Clip(Text(t, "font", x.Font), 32);
            if (!t.Get("suffix_font").IsNil()) x.SuffixFont = Clip(Text(t, "suffix_font", x.SuffixFont), 32);
            if (!t.Get("size").IsNil()) x.Size = (float)Clamp(Number(t, "size", x.Size), 8, 96);
            if (!t.Get("suffix_size").IsNil()) x.SuffixSize = (float)Clamp(Number(t, "suffix_size", x.SuffixSize), 8, 72);
            if (!t.Get("letter_spacing").IsNil()) x.LetterSpacing = (float)Clamp(Number(t, "letter_spacing", x.LetterSpacing), -4, 32);
            if (!t.Get("align").IsNil()) x.Align = Choice(t, "align", AlignNames, x.Align, where);
            if (!t.Get("x").IsNil()) x.X = (float)Clamp(Number(t, "x", x.X), -4000, 4000);
            if (!t.Get("y").IsNil()) x.Y = (float)Clamp(Number(t, "y", x.Y), -4000, 4000);
            if (!t.Get("max_width").IsNil()) x.MaxWidth = (float)Clamp(Number(t, "max_width", x.MaxWidth), 0, 2400);
            if (!t.Get("plate_margin").IsNil()) x.PlateMargin = (float)Clamp(Number(t, "plate_margin", x.PlateMargin), 0, 300);
            if (!t.Get("min_scale").IsNil()) x.MinScale = (float)Clamp(Number(t, "min_scale", x.MinScale), 0.3, 1);
            if (!t.Get("visible").IsNil()) x.Visible = t.Get("visible").CastToBool();
            if (!t.Get("uppercase").IsNil()) x.Uppercase = t.Get("uppercase").CastToBool();
            if (!t.Get("color").IsNil()) x.Color = ReadRgb(t, "color", x.Color, where);
            if (!t.Get("color_mid").IsNil()) x.ColorMid = ReadRgb(t, "color_mid", x.ColorMid, where);
            if (!t.Get("color_low").IsNil()) x.ColorLow = ReadRgb(t, "color_low", x.ColorLow, where);
            if (!t.Get("color_bottom").IsNil()) x.ColorBottom = ReadRgb(t, "color_bottom", x.ColorBottom, where);
            if (!t.Get("suffix_color").IsNil()) x.SuffixColor = ReadRgb(t, "suffix_color", x.SuffixColor, where);
            if (!t.Get("outline").IsNil()) x.Outline = t.Get("outline").CastToBool();
            if (!t.Get("watermark").IsNil()) x.Watermark = t.Get("watermark").CastToBool();
            if (!t.Get("opacity").IsNil()) x.Opacity = (float)Clamp(Number(t, "opacity", x.Opacity), 0, 1);
            if (!t.Get("flourish").IsNil()) x.Flourish = t.Get("flourish").CastToBool();
            if (!t.Get("flourish_curls").IsNil()) x.FlourishCurls = t.Get("flourish_curls").CastToBool();
            if (!t.Get("flourish_color").IsNil()) x.FlourishColor = ReadRgb(t, "flourish_color", x.FlourishColor, where);
            if (!t.Get("flourish_y").IsNil()) x.FlourishRuleY = (float)Clamp(Number(t, "flourish_y", x.FlourishRuleY), -200, 400);
            if (!t.Get("flourish_gap").IsNil()) x.FlourishGap = (float)Clamp(Number(t, "flourish_gap", x.FlourishGap), 0, 200);
            if (!t.Get("flourish_inset").IsNil()) x.FlourishInset = (float)Clamp(Number(t, "flourish_inset", x.FlourishInset), 0, 300);
            if (!t.Get("use_count").IsNil()) x.UseCount = t.Get("use_count").CastToBool();
            if (!t.Get("count").IsNil()) x.CountTarget = (int)Clamp(Number(t, "count", x.CountTarget), 0, 99999999);
            if (!t.Get("count_bar").IsNil()) x.CountLinkBarId = Clip(Text(t, "count_bar", x.CountLinkBarId), 64);
            if (!t.Get("float_channel").IsNil()) x.FloatChannel = Clip(Text(t, "float_channel", x.FloatChannel), 32);
            if (t.Get("phase").CastToBool()) { x.PhaseSeq++; x.PhaseToFinal = t.Get("phase_to_final").CastToBool(); }
            x.DirtyVersion++;
        }

        // ---- ffxu.ui.claim / unclaim / claimed ----------------------------------------------------------------------

        private DynValue ClaimCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "claim");
            double rawBattler = a.AsType(0, "claim", DataType.Number).Number;
            if (double.IsNaN(rawBattler) || double.IsInfinity(rawBattler))
                throw new ScriptRuntimeException("ffxu.ui.claim: battler must be a finite number");
            int battler = (int)Clamp(rawBattler, 0, 31);
            string kindStr = a.Count > 1 && !a[1].IsNil() ? a.AsType(1, "claim", DataType.String).String : "all";
            int priority = 10;
            if (a.Count > 2 && !a[2].IsNil())
            {
                double rawPrio = a.AsType(2, "claim", DataType.Number).Number;
                if (double.IsNaN(rawPrio) || double.IsInfinity(rawPrio))
                    throw new ScriptRuntimeException("ffxu.ui.claim: priority must be a finite number");
                priority = (int)Clamp(rawPrio, 1, 100);
            }
            var kind = ParseClaimKind(kindStr);
            if (kind == ModClaimKind.None) throw new ScriptRuntimeException("ffxu.ui.claim: kind must be \"hp\", \"od\", or \"all\"");
            _claims.Set(m.Id, "explicit:" + battler, battler, kind, priority, true);
            return DynValue.True;
        }

        private DynValue UnclaimCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "unclaim");
            double rawBattler = a.AsType(0, "unclaim", DataType.Number).Number;
            if (double.IsNaN(rawBattler) || double.IsInfinity(rawBattler))
                throw new ScriptRuntimeException("ffxu.ui.unclaim: battler must be a finite number");
            int battler = (int)Clamp(rawBattler, 0, 31);
            return DynValue.NewBoolean(_claims.Remove(m.Id, "explicit:" + battler));
        }

        private DynValue ClaimedCall(Mod m, CallbackArguments a)
        {
            double rawBattler = a.AsType(0, "claimed", DataType.Number).Number;
            if (double.IsNaN(rawBattler) || double.IsInfinity(rawBattler)) return DynValue.Nil;
            int battler = (int)Clamp(rawBattler, 0, 31);
            string kindStr = a.Count > 1 && !a[1].IsNil() ? a.AsType(1, "claimed", DataType.String).String : "hp";
            var kind = ParseClaimKind(kindStr);
            if (_claims.AnyClaim(battler, kind, out string owner, out int prio))
                return DynValue.NewTuple(DynValue.NewString(owner), DynValue.NewNumber(prio));
            return DynValue.Nil;
        }

        /// <summary>Lane B320: true when a battler-following window made solely of bar items (e.g. <c>encounters</c>
        /// HP/OD labels) is yielded to a higher-priority API 14 ownership claim on that battler.</summary>
        public bool IsBarWindowSuppressed(ModWindow w)
        {
            if (w == null || w.Follow < 0 || w.Count <= 0) return false;
            var need = ModClaimKind.None;
            for (int i = 0; i < w.Count; i++)
            {
                if (w.Items[i].Kind != ModItemKind.Bar) return false;
                need |= string.Equals(w.Items[i].Id, "od", StringComparison.Ordinal) ? ModClaimKind.Od : ModClaimKind.Hp;
            }
            if (need == ModClaimKind.None) return false;
            if ((need & ModClaimKind.Hp) != 0 && !_claims.IsSuppressed(w.ModId, w.Follow, ModClaimKind.Hp, 0)) return false;
            if ((need & ModClaimKind.Od) != 0 && !_claims.IsSuppressed(w.ModId, w.Follow, ModClaimKind.Od, 0)) return false;
            return true;
        }

        private static ModClaimKind ParseClaimKind(string s) => s switch
        {
            "hp" => ModClaimKind.Hp,
            "od" => ModClaimKind.Od,
            "all" or "hp_od" => ModClaimKind.All,
            _ => ModClaimKind.None,
        };

        // ---- ffxu.ui.settings (declarative Settings › Mods rows + persistence) --------------------------------------

        private DynValue SettingsDefCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "settings");
            var list = a.AsType(0, "settings", DataType.Table).Table;
            m.SettingDefs.Clear();
            int n = Math.Min(list.Length, MaxModSettings);
            if (list.Length > n) // lane B610: a cap says what it left out
                _services.Log(m.Id, "ffxu.ui.settings: " + CutNote(list.Length - n, "row", "a mod's card keeps its first " + MaxModSettings), true);
            for (int i = 1; i <= n; i++)
            {
                var row = list.Get(i);
                if (row.Type != DataType.Table) throw new ScriptRuntimeException($"ffxu.ui.settings: entry {i} must be a table");
                var rt = row.Table;
                string key = Text(rt, "key", "");
                string label = Clip(OneLine(Text(rt, "label", key)), 48);
                if (!IsSafeSettingKey(key))
                    throw new ScriptRuntimeException($"ffxu.ui.settings: entry {i} key must be 1 to 64 ASCII letters, digits, '_' or '-'");
                string kindStr = Text(rt, "kind", "bool");
                var def = new ModSettingDef
                {
                    Key = key,
                    Label = label,
                    Description = Clip(OneLine(Text(rt, "description", "")), 160),
                    OnChange = Function(rt, "on_change", new Where($"ffxu.ui.settings[{i}]")),
                };
                if (kindStr == "bool")
                {
                    def.Kind = ModSettingKind.Bool;
                    def.DefaultValue = rt.Get("default").IsNil() || rt.Get("default").CastToBool();
                    var lbls = rt.Get("labels");
                    if (lbls.Type == DataType.Table && !lbls.Table.Get(1).IsNil() && !lbls.Table.Get(2).IsNil())
                    {
                        def.ChoiceLabels.Add(Clip(OneLine(lbls.Table.Get(1).ToPrintString()), 48));
                        def.ChoiceLabels.Add(Clip(OneLine(lbls.Table.Get(2).ToPrintString()), 48));
                    }
                }
                else if (kindStr == "choice")
                {
                    def.Kind = ModSettingKind.Choice;
                    var ch = rt.Get("choices");
                    if (ch.Type != DataType.Table || ch.Table.Length == 0)
                        throw new ScriptRuntimeException($"ffxu.ui.settings: choice '{key}' needs a choices table");
                    var lbls = rt.Get("labels");
                    int most = m.Manifest.Api >= 72 ? MaxChoices : MaxChoicesBefore72, kept = Math.Min(ch.Table.Length, most);
                    if (kept < ch.Table.Length && m.Manifest.Api >= 72)
                        _services.Log(m.Id, $"ffxu.ui.settings: choice '{key}': " + CutNote(ch.Table.Length - kept, "choice", "a row keeps its first " + most), true);
                    for (int k = 1; k <= kept; k++)
                    {
                        string v = Clip(OneLine(ch.Table.Get(k).ToPrintString()), 48);
                        def.Choices.Add(v);
                        string lv = lbls.Type == DataType.Table && !lbls.Table.Get(k).IsNil() ? Clip(OneLine(lbls.Table.Get(k).ToPrintString()), 48) : v;
                        def.ChoiceLabels.Add(lv);
                    }
                    string defChoice = Clip(OneLine(Text(rt, "default", def.Choices[0])), 48);
                    def.DefaultValue = def.Choices.Contains(defChoice) ? defChoice : def.Choices[0];
                }
                else if (kindStr == "int")
                {
                    def.Kind = ModSettingKind.Int;
                    int lo = (int)Clamp(Number(rt, "min", 0), -1000000, 1000000);
                    int hi = (int)Clamp(Number(rt, "max", 100), -1000000, 1000000);
                    if (hi < lo) { int tmp = lo; lo = hi; hi = tmp; }
                    def.Min = lo;
                    def.Max = hi;
                    def.Step = Math.Max(1, (int)Clamp(Number(rt, "step", 1), 1, 1000000));
                    def.DefaultValue = (long)(int)Clamp(Number(rt, "default", def.Min), def.Min, def.Max);
                }
                else if (kindStr == "list")
                {
                    // Lane B485 (API 42): a read-only list under the row's label; nothing of it is a choice, so nothing is saved
                    if (m.Manifest.Api < 42)
                        throw new ScriptRuntimeException($"ffxu.ui.settings: kind 'list' is mod API 42 (this mod declares {m.Manifest.Api})");
                    def.Kind = ModSettingKind.List;
                    def.Rows = Function(rt, "rows", new Where($"ffxu.ui.settings[{i}]"));
                    if (def.Rows == null)
                        throw new ScriptRuntimeException($"ffxu.ui.settings: list '{key}' needs a rows function");
                    def.Summary = Function(rt, "summary", new Where($"ffxu.ui.settings[{i}]"));
                    def.EmptyText = Clip(OneLine(Text(rt, "empty", "")), 160);
                }
                else throw new ScriptRuntimeException($"ffxu.ui.settings: unknown kind '{kindStr}' (bool, choice, int, list)");

                if (def.Kind != ModSettingKind.List && m.Settings != null && !m.Settings.ContainsKey(key))
                {
                    m.Settings[key] = def.DefaultValue;
                    m.SettingsData?.Set(key, ToLuaReadOnly(m, def.DefaultValue, "ffxu.settings." + key));
                }
                m.SettingDefs.Add(def);
            }
            SettingsVersion++;
            return DynValue.True;
        }

        /// <summary>Formats a declared mod setting's current display value for Settings › Mods.</summary>
        public string FormatModSetting(string modId, string key)
        {
            var m = Find(modId);
            if (m == null) return "";
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null) return "";
            object val = m.Settings != null && m.Settings.TryGetValue(key, out var cur) ? cur : def.DefaultValue;
            switch (def.Kind)
            {
                case ModSettingKind.Bool:
                {
                    bool on = val is bool b ? b : true;
                    if (def.ChoiceLabels.Count >= 2) return on ? def.ChoiceLabels[1] : def.ChoiceLabels[0];
                    return on ? "On" : "Off";
                }
                case ModSettingKind.Choice:
                {
                    string s = val?.ToString() ?? "";
                    int idx = def.Choices.IndexOf(s);
                    return idx >= 0 && idx < def.ChoiceLabels.Count ? def.ChoiceLabels[idx] : s;
                }
                case ModSettingKind.Int:
                {
                    long n = val is long l ? l : val is double d ? (long)d : 0;
                    return n.ToString(CultureInfo.InvariantCulture);
                }
                default: return "";
            }
        }

        /// <summary>Returns the current option index for a Bool (0=Off, 1=On) or Choice setting, or 0 if not found.</summary>
        public int GetModSettingIndex(string modId, string key)
        {
            var m = Find(modId);
            if (m == null) return 0;
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null) return 0;
            object val = m.Settings != null && m.Settings.TryGetValue(key, out var cur) ? cur : def.DefaultValue;
            switch (def.Kind)
            {
                case ModSettingKind.Bool: return val is bool b && b ? 1 : 0;
                case ModSettingKind.Choice:
                {
                    int idx = def.Choices.IndexOf(val?.ToString() ?? "");
                    return idx >= 0 ? idx : 0;
                }
                default: return 0;
            }
        }

        /// <summary>Sets a Bool (0=Off, 1=On) or Choice setting by index, persists it, and invokes on_change when running.</summary>
        public bool SetModSettingIndex(string modId, string key, int index)
        {
            var m = Find(modId);
            if (m == null || (!m.Running && (m.Enabled || m.SettingDefs.Count == 0))) return false;
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null) return false;
            m.Settings ??= new Dictionary<string, object>(StringComparer.Ordinal);
            object next;
            switch (def.Kind)
            {
                case ModSettingKind.Bool:
                    next = index != 0;
                    break;
                case ModSettingKind.Choice:
                    if (def.Choices.Count == 0) return false;
                    next = def.Choices[Math.Max(0, Math.Min(def.Choices.Count - 1, index))];
                    break;
                default: return false;
            }
            SetModSetting(m, def, next);
            return true;
        }

        /// <summary>Steps one declared mod setting (-1 or +1), saves to <c>mod-settings/&lt;id&gt;.toml</c>, updates
        /// <c>ffxu.settings</c>, and calls the mod's <c>on_change</c> callback (when running).</summary>
        public bool StepModSetting(string modId, string key, int dir)
        {
            var m = Find(modId);
            if (m == null || (!m.Running && (m.Enabled || m.SettingDefs.Count == 0))) return false;
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null) return false;
            m.Settings ??= new Dictionary<string, object>(StringComparer.Ordinal);
            object cur = m.Settings.TryGetValue(key, out var existing) ? existing : def.DefaultValue;
            object next;
            switch (def.Kind)
            {
                case ModSettingKind.Bool:
                    next = !(cur is bool b && b);
                    break;
                case ModSettingKind.Choice:
                {
                    int idx = def.Choices.IndexOf(cur?.ToString() ?? "");
                    if (idx < 0) idx = 0;
                    int step = dir < 0 ? -1 : 1;
                    idx = (idx + step + def.Choices.Count) % def.Choices.Count;
                    next = def.Choices[idx];
                    break;
                }
                case ModSettingKind.Int:
                {
                    long n = cur is long l ? l : cur is double d ? (long)d : def.Min;
                    int step = dir < 0 ? -def.Step : def.Step;
                    long v = n + step;
                    if (v > def.Max) v = def.Min;
                    else if (v < def.Min) v = def.Max;
                    next = v;
                    break;
                }
                default: return false;
            }
            SetModSetting(m, def, next);
            return true;
        }

        /// <summary>Sets a declared mod setting directly (for tests and Settings › Mods).</summary>
        public bool SetModSettingValue(string modId, string key, object value)
        {
            var m = Find(modId);
            if (m == null || (!m.Running && (m.Enabled || m.SettingDefs.Count == 0))) return false;
            ModSettingDef def = null;
            for (int i = 0; i < m.SettingDefs.Count; i++) if (m.SettingDefs[i].Key == key) { def = m.SettingDefs[i]; break; }
            if (def == null || def.Kind == ModSettingKind.List) return false; // a list holds nothing to set
            m.Settings ??= new Dictionary<string, object>(StringComparer.Ordinal);
            SetModSetting(m, def, value);
            return true;
        }

        private void SetModSetting(Mod m, ModSettingDef def, object next)
        {
            m.SettingsChosen.Add(def.Key); // the player's own choice: from now on the file keeps it (lane B485)
            m.Settings[def.Key] = next;
            m.SettingsData?.Set(def.Key, ToLuaReadOnly(m, next, "ffxu.settings." + def.Key));
            SaveModSettingsFile(m);
            if (def.OnChange != null && m.Running)
            {
                PushState(m);
                m.Args2[0] = DynValue.NewString(def.Key);
                m.Args2[1] = ToLuaReadOnly(m, next, "ffxu.settings." + def.Key);
                InvokeByPlayer(m, def.OnChange, m.Args2, "setting_change");
            }
        }

        private void MergeSavedModSettings(Mod m, Dictionary<string, object> into)
        {
            if (string.IsNullOrEmpty(SettingsFolder)) return;
            string path = Path.Combine(SettingsFolder, m.Id + ".toml");
            if (!File.Exists(path)) return;
            try
            {
                var saved = MiniToml.Parse(File.ReadAllText(path));
                MergeTables(into, saved);
                foreach (var k in saved.Keys) m.SettingsChosen.Add(k); // written by a choice: kept as it is
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniToml.ParseError)
            {
                _services.Log(m.Id, "mod-settings: " + e.Message, true);
            }
        }

        private void SaveModSettingsFile(Mod m)
        {
            if (string.IsNullOrEmpty(SettingsFolder) || m.Settings == null) return;
            try
            {
                Directory.CreateDirectory(SettingsFolder);
                var sb = new StringBuilder();
                // Lane B485: only rows the player set are written. A row left alone takes the mod's default, so a default a
                // mod changes between versions reaches a player who never touched it.
                foreach (var def in m.SettingDefs)
                {
                    if (!m.SettingsChosen.Contains(def.Key) || !m.Settings.TryGetValue(def.Key, out var v)) continue;
                    if (v is bool b) sb.Append(def.Key).Append(" = ").Append(b ? "true" : "false").Append('\n');
                    else if (v is long l) sb.Append(def.Key).Append(" = ").Append(l.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (v is int iv) sb.Append(def.Key).Append(" = ").Append(iv.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (v is double d) sb.Append(def.Key).Append(" = ").Append(d.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (v is string s) sb.Append(def.Key).Append(" = \"").Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n")).Append("\"\n");
                }
                File.WriteAllText(Path.Combine(SettingsFolder, m.Id + ".toml"), sb.ToString());
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _services.Log(m.Id, "could not save mod settings: " + e.Message, true);
            }
        }

        // B506: capture-helper's field Region window moved into arena-helper (its Arena window covers it). A player who
        // had it on gets arena-helper's "Arena window" on once: the old key is taken out of capture-helper's saved file
        // at the same time, so this runs at most once, and a choice of arena-helper's own in the saved file wins.
        private void MigrateRegionWindow(List<string> ids)
        {
            if (ids == null || !ids.Contains("arena-helper") || string.IsNullOrEmpty(SettingsFolder)) return;
            string from = Path.Combine(SettingsFolder, "capture-helper.toml");
            if (!File.Exists(from)) return;
            Dictionary<string, object> old;
            try { old = MiniToml.Parse(File.ReadAllText(from)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniToml.ParseError) { return; }
            if (!old.TryGetValue("window", out var w) || w is not bool on || !on) return; // off, or already migrated
            string to = Path.Combine(SettingsFolder, "arena-helper.toml");
            if (File.Exists(to))
            {
                try { if (MiniToml.Parse(File.ReadAllText(to)).ContainsKey("window")) { DropWindowKey(from, old); return; } }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniToml.ParseError) { return; }
            }
            try
            {
                Directory.CreateDirectory(SettingsFolder);
                // the file is created when it does not exist yet; a trailing line without its newline gets one
                // first, so the migrated key never glues onto the player's last setting
                string tail = "";
                if (File.Exists(to))
                {
                    var info = new FileInfo(to);
                    if (info.Length > 0)
                    {
                        using var fs = File.OpenRead(to);
                        fs.Seek(-1, SeekOrigin.End);
                        if (fs.ReadByte() != '\n') tail = "\n";
                    }
                }
                File.AppendAllText(to, tail + "window = true\n");
                _services.Log("arena-helper", "capture-helper's Region window migrated to the Arena window", false);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
            DropWindowKey(from, old);
        }

        // capture-helper no longer declares "window": the dead key is dropped from its saved file (otherwise the
        // migration would fire again at the next start, and the unknown key would sit there forever).
        private static void DropWindowKey(string path, Dictionary<string, object> parsed)
        {
            if (!parsed.ContainsKey("window")) return;
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in parsed)
                {
                    if (kv.Key == "window") continue;
                    if (kv.Value is bool b) sb.Append(kv.Key).Append(" = ").Append(b ? "true" : "false").Append('\n');
                    else if (kv.Value is long l) sb.Append(kv.Key).Append(" = ").Append(l.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (kv.Value is int iv) sb.Append(kv.Key).Append(" = ").Append(iv.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (kv.Value is double d) sb.Append(kv.Key).Append(" = ").Append(d.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    else if (kv.Value is string s) sb.Append(kv.Key).Append(" = \"").Append(s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n")).Append("\"\n");
                }
                File.WriteAllText(path, sb.ToString());
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        // ---- API 14 State Push (gated to api >= 14; API 1..13 unchanged) --------------------------------------------

        private void PushState14(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.BattleScene != s.BattleScene) { p.BattleScene = s.BattleScene; m.State.Set("battle_scene", DynValue.NewNumber(s.BattleScene)); }
            if (all || p.ActingActor != s.ActingActor) { p.ActingActor = s.ActingActor; m.State.Set("acting_actor", s.ActingActor >= 0 ? DynValue.NewNumber(s.ActingActor) : DynValue.Nil); }
            if (all || p.ActingCommand != s.ActingCommand) { p.ActingCommand = s.ActingCommand; m.State.Set("acting_command", s.ActingCommand >= 0 ? DynValue.NewNumber(s.ActingCommand) : DynValue.Nil); }
            if (all || p.BattleMenu != s.BattleMenu) { p.BattleMenu = s.BattleMenu; m.State.Set("battle_menu", s.BattleMenu ? DynValue.True : DynValue.False); }
            if (all || p.BattleHelp != s.BattleHelp) { p.BattleHelp = s.BattleHelp; m.State.Set("battle_help", s.BattleHelp ? DynValue.True : DynValue.False); }
        }

        private static void Battler14(Table t, in ModBattler b, in ModBattler was, bool all)
        {
            if (all || b.MonsterId != was.MonsterId || b.Enemy != was.Enemy)
                t.Set("monster_id", b.Enemy && b.MonsterId > 0 ? DynValue.NewNumber(b.MonsterId) : DynValue.Nil);
            if (all || b.Hp != was.Hp) t.Set("raw_hp", DynValue.NewNumber(b.Hp));
            if (all || b.MaxHp != was.MaxHp) t.Set("raw_max_hp", DynValue.NewNumber(b.MaxHp));
            if (all || b.Overkill != was.Overkill) t.Set("overkill", b.Overkill ? DynValue.True : DynValue.False);
            if (all || b.Targeted != was.Targeted) t.Set("targeted", b.Targeted ? DynValue.True : DynValue.False);
            if (all || b.OnScreen != was.OnScreen || Math.Abs(b.Depth - was.Depth) > 0.05f)
                t.Set("depth", b.OnScreen ? DynValue.NewNumber(Math.Round(b.Depth, 2)) : DynValue.Nil);
        }

        // ---- Helpers ------------------------------------------------------------------------------------------------

        private static string ValidateHudId(string id, string who)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64)
                throw new ScriptRuntimeException($"{who}: id must be 1 to 64 characters");
            return id;
        }

        private static bool IsSafeSettingKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > 64) return false;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        private static ModHudGroup FindGroup(Mod m, string id) { for (int i = 0; i < m.HudGroups.Count; i++) if (m.HudGroups[i].Id == id) return m.HudGroups[i]; return null; }
        private static ModHudBar FindBar(Mod m, string id) { for (int i = 0; i < m.HudBars.Count; i++) if (m.HudBars[i].Id == id) return m.HudBars[i]; return null; }
        private static ModHudPlate FindPlate(Mod m, string id) { for (int i = 0; i < m.HudPlates.Count; i++) if (m.HudPlates[i].Id == id) return m.HudPlates[i]; return null; }
        private static ModHudText FindText(Mod m, string id) { for (int i = 0; i < m.HudTexts.Count; i++) if (m.HudTexts[i].Id == id) return m.HudTexts[i]; return null; }

        private static uint ReadRgb(Table t, string key, uint fallback, Where where)
        {
            var v = t.Get(key);
            if (v.IsNil()) return fallback;
            if (v.Type == DataType.Number) return ((uint)v.Number) & 0xFFFFFFu;
            if (v.Type == DataType.String && ModColors.TryParse(v.String, out uint rgba)) return rgba >> 8;
            throw new ScriptRuntimeException($"{where.Format()}: '{key}' must be a hex color, named color, or 0xRRGGBB number");
        }

        private static HudPalette3 ReadPalette(DynValue v, HudPalette3 fallback, Where where)
        {
            if (v.Type != DataType.Table) return fallback;
            var t = v.Table;
            uint top = ReadRgb(t, "top", fallback.Top, where);
            uint mid = ReadRgb(t, "mid", fallback.Mid, where);
            uint bot = ReadRgb(t, "bottom", fallback.Bottom, where);
            if (t.Get("top").IsNil() && t.Length >= 3)
            {
                top = ParseRgbDyn(t.Get(1), top, where);
                mid = ParseRgbDyn(t.Get(2), mid, where);
                bot = ParseRgbDyn(t.Get(3), bot, where);
            }
            return new HudPalette3(top, mid, bot);
        }

        private static uint ParseRgbDyn(DynValue v, uint fallback, Where where)
        {
            if (v.IsNil()) return fallback;
            if (v.Type == DataType.Number) return ((uint)v.Number) & 0xFFFFFFu;
            if (v.Type == DataType.String && ModColors.TryParse(v.String, out uint rgba)) return rgba >> 8;
            throw new ScriptRuntimeException($"{where.Format()}: palette entry must be a color");
        }
    }
}
