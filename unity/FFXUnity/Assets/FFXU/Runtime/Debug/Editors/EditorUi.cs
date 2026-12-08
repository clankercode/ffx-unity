// FFXU (lane B138, kernel-text-editor): the record view and UI pieces every in-game editor window
// shares (Enemies, Kernel tables, Text), pulled out of B134's EnemyEditorView: the palette, small
// element builders, and one field row per EditorField kind with the original value beside an
// edited one and a per-field revert.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>Shared UI Toolkit pieces of the editor windows. All builders are allocation-on-open only: nothing
    /// here runs per frame.</summary>
    public static class EditorUi
    {
        // Palette harmonized with AtelView / RoomGraphView.
        public static readonly Color BgColor = new Color32(0x0b, 0x1b, 0x24, 248);
        public static readonly Color PanelBg = new Color32(0x0e, 0x23, 0x2e, 255);
        public static readonly Color BarBg = new Color32(0x10, 0x2c, 0x38, 255);
        public static readonly Color CardBg = new Color32(0x12, 0x2d, 0x3a, 255);
        public static readonly Color InputBg = new Color32(0x09, 0x18, 0x20, 255);
        public static readonly Color BorderColor = new Color32(0x3e, 0x6c, 0x73, 255);
        public static readonly Color SubtleBorder = new Color32(0x21, 0x43, 0x4d, 255);
        public static readonly Color ButtonBg = new Color32(0x1c, 0x41, 0x4b, 255);
        public static readonly Color ButtonActiveBg = new Color32(0x2d, 0x5c, 0x4a, 255);
        public static readonly Color ButtonDangerBg = new Color32(0x5b, 0x24, 0x24, 255);
        public static readonly Color ButtonFightBg = new Color32(0x61, 0x4a, 0x1c, 255);
        public static readonly Color RowSelectedBg = new Color32(0x19, 0x42, 0x50, 255);
        public static readonly Color RowModBg = new Color(0.85f, 0.65f, 0.20f, 0.14f);
        public static readonly Color TextCream = new Color32(0xf1, 0xe9, 0xcd, 255);
        public static readonly Color TextSub = new Color32(0x9c, 0xcb, 0xc0, 255);
        public static readonly Color TextDim = new Color32(0x63, 0x82, 0x8b, 255);
        public static readonly Color TextGold = new Color32(0xff, 0xd8, 0x6b, 255);
        public static readonly Color TextLit = new Color32(0x88, 0xf5, 0xc8, 255);

        public static VisualElement MakeRow(Color bg, float height)
        {
            var r = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, minHeight = height, flexShrink = 0 } };
            if (bg.a > 0f) r.style.backgroundColor = bg;
            return r;
        }

        public static Label MakeLabel(string text, int size, Color color, bool bold = false)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.color = color;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.paddingLeft = 0; l.style.paddingRight = 0;
            l.style.paddingTop = 0; l.style.paddingBottom = 0;
            return l;
        }

        public static Button MakeButton(string text, Action onClick, Color? bg = null)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.backgroundColor = bg ?? ButtonBg;
            b.style.color = TextCream;
            b.style.fontSize = 12;
            b.style.height = 26;
            b.style.paddingLeft = 10; b.style.paddingRight = 10;
            b.style.marginLeft = 0; b.style.marginRight = 4;
            SetBorder(b, BorderColor);
            return b;
        }

        public static void StyleToggleButton(Button b, bool active)
        {
            b.style.backgroundColor = active ? ButtonActiveBg : ButtonBg;
            b.style.color = active ? TextLit : TextCream;
        }

        public static TextField MakeTextField(string placeholder, Action<string> onChange)
        {
            var tf = new TextField();
            StyleTextField(tf);
            tf.textEdition.placeholder = placeholder;
            tf.RegisterValueChangedCallback(ev => onChange(ev.newValue ?? ""));
            return tf;
        }

        public static void StyleTextField(TextField tf)
        {
            if (tf.multiline) UiTextFields.ConfigureMultiline(tf);
            tf.style.color = TextCream;
            tf.style.fontSize = 13;
            tf.style.marginLeft = 0;
            tf.style.marginRight = 0;
            var input = tf.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = InputBg;
                input.style.color = TextCream;
                input.style.fontSize = 13;
                input.style.paddingLeft = 6;
                input.style.paddingRight = 6;
                input.style.paddingTop = 2;
                input.style.paddingBottom = 2;
                SetBorder(input, BorderColor);
            }
            var te = tf.Q<TextElement>();
            if (te != null)
            {
                te.style.color = TextCream;
                te.style.fontSize = 13;
            }
        }

        public static void StyleDropdown(DropdownField dd)
        {
            dd.style.color = TextCream;
            dd.style.fontSize = 12;
            dd.style.marginLeft = 0;
            dd.style.marginRight = 0;
            var input = dd.Q(className: DropdownField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = InputBg;
                input.style.color = TextCream;
                input.style.fontSize = 12;
                input.style.paddingLeft = 6;
                input.style.paddingRight = 6;
                SetBorder(input, BorderColor);
            }
            var te = dd.Q<TextElement>();
            if (te != null)
            {
                te.style.color = TextCream;
                te.style.fontSize = 12;
            }
        }

        public static void SetBorder(VisualElement ve, Color c)
        {
            ve.style.borderLeftWidth = 1; ve.style.borderRightWidth = 1;
            ve.style.borderTopWidth = 1; ve.style.borderBottomWidth = 1;
            ve.style.borderLeftColor = c; ve.style.borderRightColor = c;
            ve.style.borderTopColor = c; ve.style.borderBottomColor = c;
        }

        /// <summary>A full-screen editor layer on the UI root (hidden until shown).</summary>
        public static VisualElement MakeLayer(VisualElement root, string name)
        {
            var layer = new VisualElement { name = name, pickingMode = PickingMode.Position };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.right = 0; layer.style.top = 0; layer.style.bottom = 0;
            layer.style.backgroundColor = BgColor;
            layer.style.flexDirection = FlexDirection.Column;
            layer.style.paddingLeft = 14; layer.style.paddingRight = 14;
            layer.style.paddingTop = 10; layer.style.paddingBottom = 10;
            UiOrder.AddFront(root, layer);
            return layer;
        }

        /// <summary>A bordered panel column (list or detail side of a window).</summary>
        public static VisualElement MakePanel(string name, float width = 0)
        {
            var p = new VisualElement { name = name, style = { flexDirection = FlexDirection.Column, backgroundColor = PanelBg, minHeight = 0, paddingLeft = 8, paddingRight = 8, paddingTop = 8, paddingBottom = 8 } };
            if (width > 0) { p.style.width = width; p.style.flexShrink = 0; p.style.marginRight = 10; }
            else { p.style.flexGrow = 1; p.style.minWidth = 0; }
            SetBorder(p, SubtleBorder);
            return p;
        }

        // ---- The record view -----------------------------------------------------------------------------------

        /// <summary>Adds <paramref name="rec"/>'s fields to <paramref name="host"/> with a header per group: those of
        /// <paramref name="group"/> ("All" for every group), advanced ones only when <paramref name="advanced"/>.
        /// <paramref name="changed"/> runs after each edit (status pills); <paramref name="rebuild"/> redraws the
        /// record (after a per-field revert).</summary>
        public static int AddFields(VisualElement host, EditorRecord rec, string group, bool advanced, Action changed, Action rebuild)
        {
            string lastGroup = "";
            int shown = 0;
            for (int i = 0; i < rec.Fields.Count; i++)
            {
                var f = rec.Fields[i];
                if (group != "All" && f.Group != group) continue;
                if (f.Advanced && !advanced && !rec.IsChangedFromOriginal(f.Key)) continue;
                if (f.Group != lastGroup)
                {
                    lastGroup = f.Group;
                    var gh = MakeLabel(f.Group.ToUpperInvariant(), 12, TextGold, bold: true);
                    gh.style.marginTop = 8; gh.style.marginBottom = 4;
                    host.Add(gh);
                }
                host.Add(FieldRow(rec, f, changed, rebuild));
                shown++;
            }
            return shown;
        }

        /// <summary>One editable field: label and game meaning, the editor for its kind, the original value when it
        /// differs, and a revert button.</summary>
        public static VisualElement FieldRow(EditorRecord rec, EditorField f, Action changed, Action rebuild)
        {
            bool isChanged = rec.IsChangedFromOriginal(f.Key);
            var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, paddingLeft = 8, paddingRight = 8, paddingTop = 5, paddingBottom = 5, borderBottomWidth = 1, borderBottomColor = SubtleBorder, backgroundColor = isChanged ? RowModBg : Color.clear } };

            var left = new VisualElement { style = { width = 270, flexShrink = 0, marginRight = 8, flexDirection = FlexDirection.Column } };
            string labelText = f.RequiresRestart ? f.Label + " (restart)" : f.Label;
            var nameLabel = MakeLabel(labelText, 13, isChanged ? TextGold : TextCream, bold: isChanged);
            left.Add(nameLabel);
            if (!string.IsNullOrEmpty(f.Doc))
            {
                var doc = MakeLabel(f.Doc, 11, TextDim);
                doc.style.whiteSpace = WhiteSpace.Normal;
                left.Add(doc);
            }
            row.Add(left);

            var origLabel = MakeLabel(isChanged ? "orig: " + rec.FormatValue(f, rec.GetOriginal(f.Key)) : "", 12, TextGold);
            origLabel.name = "orig";
            origLabel.style.minWidth = 120;
            origLabel.style.maxWidth = 360;
            origLabel.style.whiteSpace = WhiteSpace.Normal;
            origLabel.style.marginLeft = 8;
            origLabel.style.unityTextAlign = TextAnchor.MiddleRight;

            var rf = MakeButton("↺", () => { rec.RevertFieldToOriginal(f.Key); rebuild(); });
            rf.tooltip = "Revert this field to the original";
            rf.style.marginLeft = 6;
            rf.style.marginRight = 0;
            rf.style.width = 28;
            rf.style.visibility = isChanged ? Visibility.Visible : Visibility.Hidden;

            void Refresh()
            {
                bool ch = rec.IsChangedFromOriginal(f.Key);
                row.style.backgroundColor = ch ? RowModBg : Color.clear;
                nameLabel.style.color = ch ? TextGold : TextCream;
                nameLabel.style.unityFontStyleAndWeight = ch ? FontStyle.Bold : FontStyle.Normal;
                origLabel.text = ch ? "orig: " + rec.FormatValue(f, rec.GetOriginal(f.Key)) : "";
                rf.style.visibility = ch ? Visibility.Visible : Visibility.Hidden;
                changed();
            }

            var editorHost = new VisualElement { style = { flexGrow = 1, minWidth = 0, flexDirection = FlexDirection.Row, alignItems = Align.Center, flexWrap = Wrap.Wrap } };
            if (f.ReadOnly)
                editorHost.Add(MakeLabel(rec.FormatValue(f, rec.GetCurrent(f.Key)), 13, TextSub));
            else if (f.Kind == "elem_mask")
                AddElementToggles(editorHost, rec, f, Refresh);
            else if (f.Kind == "ref" || f.Kind == "choice")
                editorHost.Add(OptionPicker(rec, f, Refresh));
            else if (f.Kind == "text" || f.Kind == "textarea" || f.Kind == "hex")
            {
                var tf = new TextField { value = rec.GetString(f.Key), multiline = f.Kind == "textarea" };
                StyleTextField(tf);
                tf.style.flexGrow = 1;
                tf.style.minWidth = 220;
                if (f.Kind == "textarea") tf.style.maxHeight = 160;
                tf.RegisterValueChangedCallback(ev => { rec.SetDraft(f.Key, ev.newValue ?? ""); Refresh(); });
                editorHost.Add(tf);
            }
            else
                editorHost.Add(NumberField(rec, f, Refresh));
            row.Add(editorHost);
            row.Add(origLabel);
            row.Add(rf);
            return row;
        }

        private static void AddElementToggles(VisualElement host, EditorRecord rec, EditorField f, Action refresh)
        {
            int mask = (int)rec.GetLong(f.Key);
            for (int b = 0; b < EditorRecord.ElementNames.Length; b++)
            {
                int bit = EditorRecord.ElementBits[b];
                Button? eb = null;
                eb = MakeButton(EditorRecord.ElementNames[b], () =>
                {
                    int next = (int)rec.GetLong(f.Key) ^ bit;
                    rec.SetDraft(f.Key, (long)next);
                    StyleToggleButton(eb!, (next & bit) != 0);
                    refresh();
                });
                StyleToggleButton(eb, (mask & bit) != 0);
                host.Add(eb);
            }
        }

        /// <summary>A dropdown of named options; a value with no name of its own keeps an entry of its own so the
        /// picker never changes a value nobody touched.</summary>
        private static VisualElement OptionPicker(EditorRecord rec, EditorField f, Action refresh)
        {
            var options = rec.OptionsFor(f);
            long cur = rec.GetLong(f.Key);
            var labels = new List<string>(options.Count + 1);
            var values = new List<long>(options.Count + 1);
            int sel = -1;
            for (int k = 0; k < options.Count; k++)
            {
                labels.Add(options[k].Label);
                values.Add(options[k].Value);
                if (options[k].Value == cur && sel < 0) sel = k;
            }
            if (sel < 0)
            {
                labels.Insert(0, $"0x{cur:x4} (unnamed)");
                values.Insert(0, cur);
                sel = 0;
            }
            var dd = new DropdownField(labels, sel) { style = { width = 260 } };
            StyleDropdown(dd);
            dd.RegisterValueChangedCallback(_ =>
            {
                int idx = dd.index;
                if ((uint)idx < (uint)values.Count) { rec.SetDraft(f.Key, values[idx]); refresh(); }
            });
            return dd;
        }

        private static TextField NumberField(EditorRecord rec, EditorField f, Action refresh)
        {
            var tf = new TextField { value = rec.GetLong(f.Key).ToString(CultureInfo.InvariantCulture) };
            StyleTextField(tf);
            tf.style.width = 130;
            tf.RegisterValueChangedCallback(ev =>
            {
                if (long.TryParse(ev.newValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n))
                {
                    rec.SetDraft(f.Key, Math.Min(Math.Max(n, f.Min), f.Max));
                    refresh();
                }
            });
            tf.RegisterCallback<FocusOutEvent>(_ =>
            {
                long n = rec.GetLong(f.Key);
                if (long.TryParse(tf.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long typed))
                {
                    n = Math.Min(Math.Max(typed, f.Min), f.Max);
                    rec.SetDraft(f.Key, n);
                    refresh();
                }
                tf.SetValueWithoutNotify(n.ToString(CultureInfo.InvariantCulture));
            });
            return tf;
        }

        /// <summary>The record's status pill text and colour: unsaved edits, saved in the mod, or the original.</summary>
        public static (string text, Color color) StatusPill(EditorRecord rec) =>
            rec.IsDirty ? ("UNSAVED", TextGold) : rec.Modified ? ("MODIFIED", TextLit) : ("ORIGINAL", TextDim);
    }
}
