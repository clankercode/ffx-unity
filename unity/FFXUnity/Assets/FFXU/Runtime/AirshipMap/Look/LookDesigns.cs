// FFXU (lane B463b, airship-map-design): the stage-1 looks, each one art direction: a named idea, a small palette
// (sRGB hex, chosen together; checked in the player's linear lighting), one or two typefaces and one label kind.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal enum LookTerrain
    {
        /// <summary>Stacked cut cards (one per height band) on a sea card.</summary>
        Cards,
        /// <summary>A sheet lifted by the relief and drawn by its shader (style picks the drawing).</summary>
        Sheet,
    }

    internal enum LookLabelKind
    {
        /// <summary>A paper tag on a pin: the pin stands in the diorama, the tag rides its head.</summary>
        Flag,
        /// <summary>Lettering inked on the map itself, knocked out of the lines under it.</summary>
        Ink,
        /// <summary>An instrument readout: corner brackets and a plate that slides in.</summary>
        Bracket,
    }

    /// <summary>One label state's look. Size is the type size in panel units at scale 1 (the label is scaled, not
    /// re-laid out, between states, so text never reflows mid-ease).</summary>
    internal struct LookLabelState
    {
        public Color Text;
        public Color Plate;
        public float PlateAlpha;
        public float Scale;
        public float Alpha;

        public LookLabelState(string text, string plate, float plateAlpha, float scale, float alpha)
        {
            Text = LookColour.Hex(text);
            Plate = LookColour.Hex(plate);
            PlateAlpha = plateAlpha;
            Scale = scale;
            Alpha = alpha;
        }
    }

    internal sealed class LookDesign
    {
        public string Id = "";
        public string Name = "";
        public string Idea = "";
        public LookTerrain Terrain;
        public int SheetStyle;
        public LookLabelKind Labels;

        /// <summary>Colours the stage's shaders read, by name (sRGB; the stage converts to linear).</summary>
        public Color Clear, Sea, Shoal, Coast, Land, Peak, Ink, Accent, Accent2, Paper, Line;
        /// <summary>Card colours from the coast card up (cards look only).</summary>
        public Color[] CardRamp = new Color[0];
        public float Relief = 1f;

        public string Font = "";
        public string TitleFont = "";
        public float TypeSize = 15f;
        public float TitleSize = 30f;
        public float LetterSpacing;
        public bool Upper;
        public Color Halo;
        public float HaloAlpha;
        public Color TitleColour;

        public LookLabelState Idle, Hover, Active, Selected;

        /// <summary>The ground the label sits on when it has no plate (ink lettering): the paper.</summary>
        public Color Ground;

        public LookLabelState For(int state) => state switch
        {
            1 => Hover,
            2 => Active,
            3 => Selected,
            _ => Idle,
        };

        // Motion (seconds), the same feel in every look: hover quick, select deliberate.
        public const float HoverIn = 0.15f, HoverOut = 0.12f, ActiveIn = 0.18f, SelectIn = 0.55f, CameraMove = 0.6f;

        /// <summary>Paper Spira: Spira cut from stacked cardstock, a pin and paper tag per place.</summary>
        public static LookDesign PaperLook()
        {
            var d = new LookDesign
            {
                Id = "paper",
                Name = "Paper Spira",
                Idea = "A papercraft contour diorama: every height band a sheet of cut cardstock, pins and paper tags",
                Terrain = LookTerrain.Cards,
                Labels = LookLabelKind.Flag,
                Clear = LookColour.Hex("#D6CDBB"),
                Sea = LookColour.Hex("#3D7F8B"),
                Shoal = LookColour.Hex("#86BBB2"),
                Coast = LookColour.Hex("#EEE4CC"),
                Ink = LookColour.Hex("#22313A"),
                Accent = LookColour.Hex("#B23C28"),
                Accent2 = LookColour.Hex("#16384A"),
                Paper = LookColour.Hex("#F6F0E2"),
                CardRamp = new[]
                {
                    LookColour.Hex("#EEE4CC"), LookColour.Hex("#DCDDB0"), LookColour.Hex("#C0CD97"), LookColour.Hex("#A2B884"),
                    LookColour.Hex("#88A372"), LookColour.Hex("#A3A189"), LookColour.Hex("#BEB7A3"), LookColour.Hex("#DDD6C4"),
                },
                Font = "AlegreyaSansSC-Medium",
                TitleFont = "AlegreyaSansSC-Bold",
                TypeSize = 15f,
                TitleSize = 30f,
                LetterSpacing = 0.4f,
                Halo = LookColour.Hex("#22313A"),
                HaloAlpha = 0f,
                TitleColour = LookColour.Hex("#22313A"),
                Ground = LookColour.Hex("#F6F0E2"),
                // tag text on its own paper: idle quiet (smaller, softer plate), active marine, selected brick
                Idle = new LookLabelState("#22313A", "#F6F0E2", 0.92f, 0.86f, 0.9f),
                Hover = new LookLabelState("#22313A", "#FFFBF4", 1f, 1f, 1f),
                Active = new LookLabelState("#F6F0E2", "#16384A", 1f, 1.04f, 1f),
                Selected = new LookLabelState("#FFFBF4", "#B23C28", 1f, 1.12f, 1f),
            };
            return d;
        }

        /// <summary>Cartographer's Vellum: a hand-drawn chart on parchment, ink coast, water-lines, hachures, ink names.</summary>
        public static LookDesign VellumLook()
        {
            return new LookDesign
            {
                Id = "vellum",
                Name = "Cartographer's Vellum",
                Idea = "A hand-drawn chart: ink coast and water-lines on parchment, hachured hills, names lettered in ink",
                Terrain = LookTerrain.Sheet,
                SheetStyle = 0,
                Labels = LookLabelKind.Ink,
                Relief = 2.2f,
                Clear = LookColour.Hex("#2B2119"),
                Paper = LookColour.Hex("#EADCBD"),
                Sea = LookColour.Hex("#8FB3AE"),
                Land = LookColour.Hex("#EFE2C2"),
                Ink = LookColour.Hex("#3A2617"),
                Line = LookColour.Hex("#6B5440"),
                Accent = LookColour.Hex("#A3301E"),
                Font = "IMFeENit28P",
                TitleFont = "IMFeENsc28P",
                TypeSize = 17f,
                TitleSize = 34f,
                Halo = LookColour.Hex("#EADCBD"),
                HaloAlpha = 0.95f,
                // the title sits on the dark desk, off the sheet: parchment, not ink
                TitleColour = LookColour.Hex("#E3D3B0"),
                Ground = LookColour.Hex("#EADCBD"),
                Idle = new LookLabelState("#5A4332", "#EADCBD", 0f, 0.88f, 0.92f),
                Hover = new LookLabelState("#3A2617", "#EADCBD", 0f, 1f, 1f),
                Active = new LookLabelState("#3A2617", "#EADCBD", 0f, 1.04f, 1f),
                Selected = new LookLabelState("#A3301E", "#EADCBD", 0f, 1.14f, 1f),
            };
        }

        /// <summary>Fahrenheit Chart Table: the airship's navigation table, a slate relief under glass with brass marks.</summary>
        public static LookDesign ChartLook()
        {
            return new LookDesign
            {
                Id = "chart",
                Name = "Fahrenheit Chart Table",
                Idea = "The airship's own chart table: a slate relief under dark glass, fine contours, brass marks and readouts",
                Terrain = LookTerrain.Sheet,
                SheetStyle = 1,
                Labels = LookLabelKind.Bracket,
                Relief = 3.4f,
                Clear = LookColour.Hex("#070D14"),
                Sea = LookColour.Hex("#0B1621"),
                Shoal = LookColour.Hex("#16283A"),
                Land = LookColour.Hex("#30434F"),
                Peak = LookColour.Hex("#5A7280"),
                Line = LookColour.Hex("#8FB0B8"),
                Accent = LookColour.Hex("#D4A55A"),
                Accent2 = LookColour.Hex("#1F3D4D"),
                Ink = LookColour.Hex("#E6EEF0"),
                Font = "BarlowSemiCondensed-SemiBold",
                TitleFont = "BarlowSemiCondensed-Bold",
                TypeSize = 14f,
                TitleSize = 26f,
                LetterSpacing = 1.6f,
                Upper = true,
                Halo = LookColour.Hex("#070D14"),
                HaloAlpha = 0.9f,
                TitleColour = LookColour.Hex("#D4A55A"),
                Ground = LookColour.Hex("#0B1621"),
                Idle = new LookLabelState("#9DB8BE", "#0B1621", 0f, 0.9f, 0.9f),
                Hover = new LookLabelState("#E6EEF0", "#0B1621", 0.82f, 1f, 1f),
                Active = new LookLabelState("#E6EEF0", "#16384A", 0.9f, 1.03f, 1f),
                Selected = new LookLabelState("#0B1621", "#D4A55A", 1f, 1.1f, 1f),
            };
        }

        public static LookDesign[] All() => new[] { PaperLook(), VellumLook(), ChartLook() };

        public static LookDesign? ById(string id)
        {
            foreach (var d in All())
                if (d.Id == id) return d;
            return null;
        }

        /// <summary>WCAG contrast of a state's text on what is behind it: its plate where it has one, else the ground.</summary>
        public float Contrast(int state)
        {
            var s = For(state);
            var behind = s.PlateAlpha > 0.01f ? LookColour.Over(s.Plate, s.PlateAlpha, Ground) : Ground;
            return LookColour.Contrast(s.Text, behind);
        }
    }
}
