// FFXU (lane B320, boss-bars / API 14): retained HUD element models, battler ownership claims, and mod setting definitions.
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public enum ModHudAnchor : byte
    {
        Top, TopLeft, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight,
    }

    public enum ModHudBarShape : byte { Tapered, Rounded, Slanted }
    public enum ModHudTrackStyle : byte { Glass, TintedGlass, Solid }
    public enum ModHudPlateStyle : byte { Ink, Tile, Numbers, Bare, CoBoss }
    public enum ModHudAvoidHud : byte { MoveUp, Fade, Hide, None }
    public enum ModHudOverlap : byte { Stack, Fade, None }
    public enum ModHudFloatKind : byte { Hit, Heal, Kill, Overkill }
    public enum ModHudWordStyle : byte { Ring, Net, Plain }
    public enum ModHudWordAnchor : byte { Center, Head }

    [Flags]
    public enum ModClaimKind : byte
    {
        None = 0,
        Hp = 1,
        Od = 2,
        All = Hp | Od,
    }

    /// <summary>A mod's priority claim on drawing a battler's HP and/or Overdrive UI (API 14).</summary>
    public sealed class ModBattlerClaim
    {
        public string ModId = "";
        public string OwnerKey = "";
        public int Battler = -1;
        public ModClaimKind Kind = ModClaimKind.All;
        public int Priority = 10;
        public bool Active = true;
    }

    /// <summary>
    /// Tracks per-battler HUD ownership across mods so a higher-priority mod (e.g. <c>boss-bars</c>) replaces a
    /// lower-priority mod's floating HP/OD labels (e.g. <c>encounters</c>) and FFXU's native enemy Overdrive fallback
    /// without coupling the mods together.
    /// </summary>
    public sealed class ModBattlerClaims
    {
        private readonly List<ModBattlerClaim> _claims = new List<ModBattlerClaim>();
        public int Version { get; private set; }
        public IReadOnlyList<ModBattlerClaim> All => _claims;

        public void Set(string modId, string ownerKey, int battler, ModClaimKind kind, int priority, bool active = true)
        {
            if (string.IsNullOrEmpty(modId) || string.IsNullOrEmpty(ownerKey)) return;
            if (battler < 0 || kind == ModClaimKind.None)
            {
                Remove(modId, ownerKey);
                return;
            }
            for (int i = 0; i < _claims.Count; i++)
            {
                var c = _claims[i];
                if (c.ModId == modId && c.OwnerKey == ownerKey)
                {
                    if (c.Battler == battler && c.Kind == kind && c.Priority == priority && c.Active == active) return;
                    c.Battler = battler;
                    c.Kind = kind;
                    c.Priority = priority;
                    c.Active = active;
                    Version++;
                    return;
                }
            }
            if (!active) return;
            _claims.Add(new ModBattlerClaim
            {
                ModId = modId,
                OwnerKey = ownerKey,
                Battler = battler,
                Kind = kind,
                Priority = priority,
                Active = active,
            });
            Version++;
        }

        public bool Remove(string modId, string ownerKey)
        {
            for (int i = _claims.Count - 1; i >= 0; i--)
            {
                if (_claims[i].ModId == modId && _claims[i].OwnerKey == ownerKey)
                {
                    _claims.RemoveAt(i);
                    Version++;
                    return true;
                }
            }
            return false;
        }

        public void ClearMod(string modId)
        {
            int removed = 0;
            for (int i = _claims.Count - 1; i >= 0; i--)
            {
                if (_claims[i].ModId == modId)
                {
                    _claims.RemoveAt(i);
                    removed++;
                }
            }
            if (removed > 0) Version++;
        }

        public void ClearAll()
        {
            if (_claims.Count == 0) return;
            _claims.Clear();
            Version++;
        }

        /// <summary>
        /// True when another mod holds a higher-priority active claim covering <paramref name="kind"/> on
        /// <paramref name="battler"/> than <paramref name="myPriority"/> (legacy <c>ffxu.ui.window</c> has priority 0).
        /// Zero allocations.
        /// </summary>
        public bool IsSuppressed(string modId, int battler, ModClaimKind kind, int myPriority = 0)
        {
            if (battler < 0 || kind == ModClaimKind.None) return false;
            for (int i = 0; i < _claims.Count; i++)
            {
                var c = _claims[i];
                if (!c.Active || c.Battler != battler || (c.Kind & kind) == 0) continue;
                if (string.Equals(c.ModId, modId, StringComparison.Ordinal)) continue;
                if (c.Priority > myPriority) return true;
            }
            return false;
        }

        /// <summary>True when any running mod actively claims <paramref name="kind"/> on <paramref name="battler"/>.</summary>
        public bool AnyClaim(int battler, ModClaimKind kind, out string winnerMod, out int winnerPriority)
        {
            winnerMod = null;
            winnerPriority = int.MinValue;
            if (battler < 0 || kind == ModClaimKind.None) return false;
            for (int i = 0; i < _claims.Count; i++)
            {
                var c = _claims[i];
                if (!c.Active || c.Battler != battler || (c.Kind & kind) == 0) continue;
                if (c.Priority > winnerPriority)
                {
                    winnerPriority = c.Priority;
                    winnerMod = c.ModId;
                }
            }
            return winnerMod != null;
        }
    }

    public enum ModSettingKind : byte { Bool, Choice, Int, List }

    /// <summary>One editable setting row declared by an API 14 mod for Settings › Mods.</summary>
    public sealed class ModSettingDef
    {
        public string Key = "";
        public string Label = "";
        public string Description = "";
        public ModSettingKind Kind;
        public readonly List<string> Choices = new List<string>();
        public readonly List<string> ChoiceLabels = new List<string>();
        public int Min, Max, Step = 1;
        public object DefaultValue;
        internal DynValue OnChange;

        /// <summary>Lane B485 (mod API 42), a List row: its <c>rows</c> and <c>summary</c> functions, and the line shown while
        /// it has no rows (<c>empty</c>). Nothing of it is a choice, so it holds no value and nothing is saved.</summary>
        internal DynValue Rows, Summary;
        public string EmptyText = "";
        /// <summary>
        /// Review B485: what the row last gave, and the host run of its mod it was asked at
        /// (<c>ModHost.ReadModSettingList</c>).
        /// </summary>
        internal ModListCache ListCache;
    }

    /// <summary>One RGB color triple (0xRRGGBB) for vertical 3-stop gradients.</summary>
    public struct HudPalette3
    {
        public uint Top, Mid, Bottom;
        public HudPalette3(uint top, uint mid, uint bottom) { Top = top; Mid = mid; Bottom = bottom; }
        public bool Equals(in HudPalette3 o) => Top == o.Top && Mid == o.Mid && Bottom == o.Bottom;
    }

    /// <summary>One form gem's 4 colors (0xRRGGBB).</summary>
    public struct HudGemColors
    {
        public uint Light, Mid, Dark, Rim;
        public HudGemColors(uint light, uint mid, uint dark, uint rim) { Light = light; Mid = mid; Dark = dark; Rim = rim; }
    }

    /// <summary>A retained HUD group (<c>ffxu.draw.group</c>): screen-anchored or battler-following container.</summary>
    public sealed class ModHudGroup
    {
        public string ModId = "";
        public string Id = "";
        public string ParentId = "";
        public long Order;
        public ModHudAnchor Anchor = ModHudAnchor.Top;
        public ModShow Show = ModShow.Battle;
        public bool Full = true;
        public int Follow = -1;
        public float X, Y, Width = 900f, Height = 102f, MinWidth = 480f, MaxWidth = 980f;
        public bool AutoWidth;
        public float Gap = 8f;
        public bool Visible = true;
        public bool Ending;
        public float FadeDuration = 0.3f;
        public float HoldDuration = 1.5f;
        public bool KeepForFloats = true;
        public float SlideDuration = 0.25f;
        public bool AvoidBossBand;
        public bool IsBossBand;
        public ModHudAvoidHud AvoidHud = ModHudAvoidHud.MoveUp;
        public float HudFadeAlpha = 0.4f;
        public ModHudOverlap Overlap = ModHudOverlap.Stack;
        // Scrim backdrop (feathered radial ellipse)
        public bool Scrim;
        public uint ScrimColor = 0x05060D;
        public float ScrimAlpha = 0.62f;
        public float ScrimPadX = 70f, ScrimRadiusY = 74f, ScrimCenterY = 56f;
        // Battler ownership claim
        public int OwnsBattler = -1;
        public ModClaimKind OwnsKind = ModClaimKind.None;
        public int OwnsPriority = 10;
        // Triggered animations
        public int ShakeSeq;
        public float ShakeAmp = 3.5f, ShakeDuration = 0.26f;
        public int SwapSeq;
        public bool SwapPromo;
        public float SwapDuration = 0.4f;
        public int ClearSeq;
        public int DirtyVersion;
    }

    /// <summary>A retained HUD bar (<c>ffxu.draw.bar</c>): tapered blade, rounded bar, or Overdrive gauge.</summary>
    public sealed class ModHudBar
    {
        public string ModId = "";
        public string Id = "";
        public string GroupId = "";
        public long Order;
        public ModHudBarShape Shape = ModHudBarShape.Tapered;
        public float X, Y, Width, Height = 16f, Tip = 16f, Rim = 3f;
        public float Value = 1f;
        public int Hp = 1, MaxHp = 1;
        public bool Visible = true;
        /// <summary>When true, draws the frame, track, ticks and phase gems with no fill, chip or lead edge (Sensor-hidden HP).</summary>
        public bool HideFill;
        public bool HorizontalFill;
        public HudPalette3 Fill = new HudPalette3(0x9AF5C8, 0x3CC489, 0x1F8A5B);
        public uint FillLeft = 0xFFD200, FillRight = 0xFF8A00;
        public uint FullColor = 0xFF5300;
        public bool FullGlow;
        public bool IsFull;
        public float HaloReach = 4.8f;
        public bool LeftShade = true;
        public bool LeadEdge = true;
        public bool TopSheen = true;
        public bool CriticalPulse;
        public float PulseHz = 1.4285f;
        public ModHudTrackStyle Track = ModHudTrackStyle.Glass;
        public uint TrackColor = 0x05070B;
        public uint TintColor = 0x3CC489;
        public uint RimColor = 0x8E93B4;
        public float RimWidth = 1f;
        public float RimAlpha = 0.75f;
        public uint RimGlowColor;
        public float RimGlowStrength;
        // Chip & heal
        public bool ChipEnabled = true;
        public float ChipHold = 0.6f, ChipDrain = 0.5f;
        public bool ChipSparks = true;
        public float HealDuration = 0.45f;
        public uint HealLeadColor = 0x7EF7D6;
        // Smooth OD rise/fall (used when ChipEnabled == false && SmoothFall > 0)
        public float SmoothRise, SmoothFall;
        // Ticks / notches
        public float[] Ticks = Array.Empty<float>();
        public bool Notches = true;
        public uint TickColor = 0x05070B, NotchColor = 0x8E93B4;
        // Phase gems
        public int Stage = 1, Stages = 1;
        public bool FinalForm;
        public HudGemColors[] GemColors = Array.Empty<HudGemColors>();
        // Triggered refill / shatter
        public int RefillSeq;
        public int ShatterSeq;
        public bool RefillToFinal;
        public int SnapSeq;
        public int DirtyVersion;
    }

    /// <summary>A retained HUD plate (<c>ffxu.draw.plate</c>): ink-blade helper/fiend plate, tile, numbers, bare, or slanted co-boss.</summary>
    public sealed class ModHudPlate
    {
        public string ModId = "";
        public string Id = "";
        public string GroupId = "";
        public long Order;
        public ModHudPlateStyle Style = ModHudPlateStyle.Ink;
        public float X, Y, Width = 200f, Height = 26f, CompactWidth = 112f;
        public bool Visible = true;
        public bool HideFill;
        public bool Compact;
        public bool Dead;
        public bool Absent;
        public string Name = "";
        public int Hp = 1, MaxHp = 1;
        public float Value = 1f;
        public bool ShowName = true;
        public bool ShowHp = true;
        public bool ShowMaxHp;
        public string FontName = "cinzel", FontNum = "barlow", FontMax = "barlow-semibold";
        public float NameSize = 14f, HpSize = 17f, MaxSize = 13f;
        public HudPalette3 Fill = new HudPalette3(0x9AF5C8, 0x3CC489, 0x1F8A5B);
        public HudGemColors GemColor = new HudGemColors(0xE2B4FF, 0xA85CEC, 0x4E1C86, 0x9AA0C4);
        public bool HasGem;
        public uint RimColor = 0x8E93B4;
        public bool ChipEnabled = true;
        // Optional mini OD sub-gauge (co-boss row plate)
        public bool HasOd;
        public float OdValue;
        public bool OdFull;
        // Optional track style for co-boss blade
        public ModHudTrackStyle Track = ModHudTrackStyle.Solid;
        public uint TintColor = 0x3CC489;
        public int SnapSeq;
        public int DirtyVersion;
    }

    /// <summary>A retained styled text element (<c>ffxu.draw.text</c>): title, epithet, HP readout, watermark, flourishes.</summary>
    public sealed class ModHudText
    {
        public string ModId = "";
        public string Id = "";
        public string GroupId = "";
        public long Order;
        public string Text = "";
        public string OldText = "";
        public string Suffix = "";
        public string Font = "cinzel";
        public string SuffixFont = "barlow-semibold";
        public float Size = 16f, SuffixSize = 15f;
        public float LetterSpacing;
        public int Align; // 0 left, 1 center, 2 right
        public float X, Y, MaxWidth, PlateMargin, MinScale = 0.8f;
        public bool Visible = true;
        public bool Uppercase;
        public uint Color = 0xF4F5F9, ColorMid = 0, ColorLow = 0, ColorBottom = 0, SuffixColor = 0xBCC0D8;
        public bool Outline = true;
        public bool Watermark;
        public float Opacity = 1f;
        // Flanking rules + diamonds + Bezier curls
        public bool Flourish;
        public bool FlourishCurls = true;
        public uint FlourishColor = 0xF3B53A;
        public float FlourishGap = 26f, FlourishInset = 60f, FlourishRuleY = 45f;
        // Animated integer count-up/ease (for bar HP readout; crossfades under active damage floats)
        public bool UseCount;
        public int CountTarget;
        public string CountLinkBarId = "";
        public string FloatChannel = "";
        // Phase burn/strike trigger
        public int PhaseSeq;
        public bool PhaseToFinal;
        public int DirtyVersion;
    }

    /// <summary>One queued floating damage/heal/kill/overkill trigger (<c>ffxu.draw.float</c>).</summary>
    public struct ModHudFloatTrigger
    {
        public string ModId;
        public string GroupId;
        public string Channel;
        public float X, Y;
        public int Value;
        public ModHudFloatKind Kind;
        public int OverkillStyle; // 0 D Crimson Radiance, 1 A Gilded Break, 2 B Crimson Shatter, 3 C Radiant
        public float Scale;
        public bool Promote;
        public long Seq;
    }

    /// <summary>
    /// One queued float word (mod API 32, lane B412: <c>ffxu.float_word</c>): a tracked Cinzel word that plays over
    /// <see cref="Battler"/>. Sizes and offsets are pixels at 1080p; the HUD view scales them with the canvas.
    /// </summary>
    public struct ModHudWordTrigger
    {
        public string ModId;
        public int Battler;
        public string Text;       // upper case, 1..16 printable ASCII characters
        public ModHudWordStyle Style;
        public ModHudWordAnchor Anchor;
        public uint Rgb;
        public float Size;        // letter height in px
        public float Spacing;     // tracking, in em
        public float Duration;    // seconds the settled word holds before it rises away
        public float Rise;        // px it rises while it fades
        public float X, Y;        // offset from the anchor
        public float Scale;       // multiplies size, spacing and the effect
        public float Glow;        // strength of the glow and the effect (1 = as drawn)
        public long Seq;
    }
}
