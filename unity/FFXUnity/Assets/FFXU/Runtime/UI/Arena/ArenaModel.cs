#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace FFXU.Runtime.UI.Arena
{
    /// <summary>Decodes raw FFX text bytes into clean display text (decouples <see cref="ArenaModel"/> from Unity/UiText).</summary>
    public interface IArenaTextResolver
    {
        string Raw(byte[] bytes);
    }

    /// <summary>Optional rich-text extension preserving FFX colour tags (e.g. <c>{0a:b1}</c> highlights in help articles).</summary>
    public interface IArenaRichTextResolver : IArenaTextResolver
    {
        string Rich(byte[] bytes);
    }

    public enum ArenaScreenKind : byte
    {
        Loading = 0,
        AreaSelect = 1,
        FiendList = 2,
        Generic = 3,
        HelpArticle = 4,
    }

    public readonly struct ArenaAreaCell
    {
        public readonly int RecIndex;
        public readonly int Column;
        public readonly int Row;
        public readonly string Name;
        public readonly bool Selected;
        public readonly bool Dimmed;

        public ArenaAreaCell(int recIndex, int column, int row, string name, bool selected, bool dimmed)
        {
            RecIndex = recIndex;
            Column = column;
            Row = row;
            Name = name;
            Selected = selected;
            Dimmed = dimmed;
        }
    }

    public readonly struct ArenaFiendRow
    {
        public readonly int RecIndex;
        public readonly string Name;
        public readonly int CaptureIndex;
        public readonly int MonsterId;
        public readonly int Captured;
        public readonly bool IsCreation;
        public readonly string CountText;
        public readonly bool HasFee;
        public readonly int Fee;
        public readonly string FeeText;
        public readonly bool Selected;
        public readonly bool Dimmed;

        public ArenaFiendRow(
            int recIndex,
            string name,
            int captureIndex,
            int monsterId,
            int captured,
            bool isCreation,
            string countText,
            bool hasFee,
            int fee,
            string feeText,
            bool selected,
            bool dimmed)
        {
            RecIndex = recIndex;
            Name = name;
            CaptureIndex = captureIndex;
            MonsterId = monsterId;
            Captured = captured;
            IsCreation = isCreation;
            CountText = countText;
            HasFee = hasFee;
            Fee = fee;
            FeeText = feeText;
            Selected = selected;
            Dimmed = dimmed;
        }
    }

    public readonly struct ArenaGenericRow
    {
        public readonly int RecIndex;
        public readonly string Text;
        public readonly bool Focusable;
        public readonly bool Selected;
        public readonly bool Dimmed;

        public ArenaGenericRow(int recIndex, string text, bool focusable, bool selected, bool dimmed)
        {
            RecIndex = recIndex;
            Text = text;
            Focusable = focusable;
            Selected = selected;
            Dimmed = dimmed;
        }
    }

    public sealed class HelpArticleModel
    {
        public bool HasPicture;
        public int PictureId = -1;
        public int PictureWidth;
        public int PictureHeight;
        public int PictureX;
        public int PictureY;
        public bool SideBySide;
        public bool DiagramOnly;
        public readonly List<string> BodyBlocks = new List<string>(16);
        public readonly List<string> Callouts = new List<string>(8);

        public void Clear()
        {
            HasPicture = false;
            PictureId = -1;
            PictureWidth = 0;
            PictureHeight = 0;
            PictureX = 0;
            PictureY = 0;
            SideBySide = false;
            DiagramOnly = false;
            BodyBlocks.Clear();
            Callouts.Clear();
        }
    }

    public sealed class ArenaDialogModel
    {
        public bool Open;
        public bool IsYesNo;
        public string Prompt = "";
        public string YesLabel = "Yes";
        public string NoLabel = "No";
        public int YesRecIndex = -1;
        public int NoRecIndex = -1;
        public bool SelectedYes;
        public bool HasFee;
        public int Fee;
        public string FeeText = "";
        public bool HasGilAfter;
        public int GilAfter;
        public string GilAfterText = "";

        public void Clear()
        {
            Open = false;
            IsYesNo = false;
            Prompt = "";
            YesLabel = "Yes";
            NoLabel = "No";
            YesRecIndex = -1;
            NoRecIndex = -1;
            SelectedYes = false;
            HasFee = false;
            Fee = 0;
            FeeText = "";
            HasGilAfter = false;
            GilAfter = 0;
            GilAfterText = "";
        }
    }

    /// <summary>
    /// Pure presentation model for FFX's Monster Arena (<c>mon_boku</c>, <c>sbin == 8</c>) and other <c>sa_menu</c>
    /// screens (lane B289). Classifies records purely structurally by coordinate band, focusability, digit mode, and
    /// dialog shift—never by hardcoded English strings, so every game language works identically.
    /// </summary>
    public sealed class ArenaModel
    {
        public ArenaScreenKind Kind;
        public bool IsMonsterArena;
        public bool Ready;
        public bool ShowCounts;
        public bool ShowFees;
        public bool HasPrevPage;
        public bool HasNextPage;
        public bool CanGoBack;
        public bool IsExitBack;

        public string Title = "";
        public string Subtitle = "";
        public string GilText = "";
        public string FooterHint = "";

        public readonly List<ArenaAreaCell> Areas = new List<ArenaAreaCell>(16);
        public readonly List<ArenaFiendRow> Fiends = new List<ArenaFiendRow>(8);
        public readonly List<ArenaGenericRow> GenericRows = new List<ArenaGenericRow>(32);
        public readonly HelpArticleModel Article = new HelpArticleModel();
        public readonly ArenaDialogModel Dialog = new ArenaDialogModel();

        public void Clear()
        {
            Kind = ArenaScreenKind.Loading;
            IsMonsterArena = false;
            Ready = false;
            ShowCounts = false;
            ShowFees = false;
            HasPrevPage = false;
            HasNextPage = false;
            CanGoBack = false;
            IsExitBack = false;
            Title = "";
            Subtitle = "";
            GilText = "";
            FooterHint = "";
            Areas.Clear();
            Fiends.Clear();
            GenericRows.Clear();
            Article.Clear();
            Dialog.Clear();
        }

        public void Update(ArenaState state, IArenaTextResolver text)
        {
            Clear();
            IsMonsterArena = state.IsMonsterArena;
            Ready = state.Open && state.Ready;
            if (!Ready) return;

            GilText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", state.Gil);

            if (!state.IsMonsterArena)
            {
                BuildHelpOrMonitor(state, text);
                return;
            }

            BuildMonsterArena(state, text);
        }

        private void BuildMonsterArena(ArenaState state, IArenaTextResolver text)
        {
            var mainFocusable = new List<ArenaItem>(16);
            var mainDigits = new List<ArenaItem>(16);
            var dialogItems = new List<ArenaItem>(8);

            for (int i = 0; i < state.Items.Count; i++)
            {
                var it = state.Items[i];
                if (it.FromDialog)
                {
                    dialogItems.Add(it);
                    continue;
                }

                // Footer band (y >= 340 in 512x416 PS2 coords): only non-focusable, non-digit hint text
                if (it.Y >= 340 && !it.Focusable && !it.HasDigit)
                {
                    string s = CleanText(text.Raw(it.Text));
                    if (s.Length > 0) FooterHint = s;
                    continue;
                }

                // Header band (y < 65)
                if (it.Y < 65 && !it.Focusable)
                {
                    if (it.HasDigit && it.DigitMode == 2)
                    {
                        GilText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", it.DigitValue);
                    }
                    else if (!it.HasDigit)
                    {
                        string s = CleanText(text.Raw(it.Text));
                        if (s.Length > 0)
                        {
                            if (it.X >= 250)
                            {
                                if (Title.Length == 0) Title = s;
                            }
                            else if (Subtitle.Length == 0)
                            {
                                Subtitle = s;
                            }
                        }
                    }
                    continue;
                }

                // Body band (65 <= y < 340)
                if (it.Focusable) mainFocusable.Add(it);
                else if (it.HasDigit) mainDigits.Add(it);
            }

            // Determine paging / back capabilities from the focused main item (or first focusable item if dialog is up).
            ArenaItem? navSource = null;
            for (int i = 0; i < mainFocusable.Count; i++)
            {
                if (mainFocusable[i].IsTarget) { navSource = mainFocusable[i]; break; }
            }
            if (navSource == null && mainFocusable.Count > 0) navSource = mainFocusable[0];

            if (navSource != null)
            {
                HasPrevPage = navSource.Nav[2] == ArenaItem.NavOtherPage;
                HasNextPage = navSource.Nav[3] == ArenaItem.NavOtherPage;
                bool cancelOther = navSource.Nav[7] != ArenaItem.NavNone;
                CanGoBack = cancelOther || navSource.CanExit;
                IsExitBack = navSource.CanExit && !cancelOther;
            }

            // Classify Area Select (two distinct columns separated by > 100px) vs Fiend List (single column).
            int minX = int.MaxValue, maxX = int.MinValue;
            for (int i = 0; i < mainFocusable.Count; i++)
            {
                if (mainFocusable[i].X < minX) minX = mainFocusable[i].X;
                if (mainFocusable[i].X > maxX) maxX = mainFocusable[i].X;
            }

            if (mainFocusable.Count >= 4 && maxX - minX > 100)
            {
                Kind = ArenaScreenKind.AreaSelect;
                int splitX = (minX + maxX) / 2;
                mainFocusable.Sort((a, b) =>
                {
                    int cy = a.Y.CompareTo(b.Y);
                    return cy != 0 ? cy : a.X.CompareTo(b.X);
                });
                int row = 0;
                int prevY = int.MinValue;
                for (int i = 0; i < mainFocusable.Count; i++)
                {
                    var it = mainFocusable[i];
                    if (prevY != int.MinValue && Math.Abs(it.Y - prevY) > 10) row++;
                    prevY = it.Y;
                    int col = it.X > splitX ? 1 : 0;
                    string name = CleanText(text.Raw(it.Text));
                    Areas.Add(new ArenaAreaCell(it.RecIndex, col, row, name, it.IsTarget, it.Dimmed));
                }
            }
            else
            {
                Kind = ArenaScreenKind.FiendList;
                mainFocusable.Sort((a, b) => a.Y.CompareTo(b.Y));
                for (int i = 0; i < mainFocusable.Count; i++)
                {
                    var it = mainFocusable[i];
                    string name = CleanText(text.Raw(it.Text));
                    int capIdx = it.CaptureIndex;
                    int monId = it.MonsterId;
                    int captured = 0;
                    bool hasCount = false;
                    bool hasFee = false;
                    int fee = 0;

                    for (int j = 0; j < mainDigits.Count; j++)
                    {
                        var d = mainDigits[j];
                        if (Math.Abs(d.Y - it.Y) > 14) continue;
                        if (d.DigitMode == 1)
                        {
                            captured = d.DigitValue;
                            hasCount = true;
                            if (d.CaptureIndex >= 0) capIdx = d.CaptureIndex;
                        }
                        else if (d.DigitMode == 2)
                        {
                            fee = d.DigitValue;
                            hasFee = true;
                            if (d.MonsterId >= 0) monId = d.MonsterId;
                        }
                    }

                    if (hasCount) ShowCounts = true;
                    if (hasFee) ShowFees = true;
                    bool isCreation = capIdx >= ArenaCapturesState.CapturableLen;
                    string countText;
                    if (!hasCount)
                        countText = "";
                    else if (isCreation)
                        countText = captured > 0 ? "Unlocked" : "Locked";
                    else
                        countText = string.Format(CultureInfo.InvariantCulture, "{0}/{1}", captured, ArenaCapturesState.DefaultMaxCaptures);

                    string feeText = hasFee
                        ? string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", fee)
                        : "";

                    Fiends.Add(new ArenaFiendRow(
                        it.RecIndex, name, capIdx, monId, captured, isCreation,
                        countText, hasFee, fee, feeText, it.IsTarget, it.Dimmed));
                }
            }

            if (dialogItems.Count > 0)
                BuildDialog(dialogItems, text);
        }

        private void BuildDialog(List<ArenaItem> dialogItems, IArenaTextResolver text)
        {
            Dialog.Open = true;
            var focusables = new List<ArenaItem>(4);
            var prompts = new List<ArenaItem>(4);
            var digits = new List<ArenaItem>(4);

            for (int i = 0; i < dialogItems.Count; i++)
            {
                var it = dialogItems[i];
                if (it.Focusable) focusables.Add(it);
                else if (it.HasDigit) digits.Add(it);
                else prompts.Add(it);
            }

            focusables.Sort((a, b) =>
            {
                int cy = a.Y.CompareTo(b.Y);
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });
            prompts.Sort((a, b) =>
            {
                int cy = a.Y.CompareTo(b.Y);
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });
            digits.Sort((a, b) =>
            {
                int cy = a.Y.CompareTo(b.Y);
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });

            string joinedPrompts = JoinPromptTexts(prompts, text);

            if (focusables.Count >= 2)
            {
                Dialog.IsYesNo = true;
                Dialog.YesRecIndex = focusables[0].RecIndex;
                Dialog.NoRecIndex = focusables[1].RecIndex;
                string y = CleanText(text.Raw(focusables[0].Text));
                string n = CleanText(text.Raw(focusables[1].Text));
                if (y.Length > 0) Dialog.YesLabel = y;
                if (n.Length > 0) Dialog.NoLabel = n;
                Dialog.SelectedYes = focusables[0].IsTarget;
                Dialog.Prompt = joinedPrompts;
            }
            else
            {
                Dialog.IsYesNo = false;
                if (focusables.Count == 1)
                {
                    Dialog.YesRecIndex = focusables[0].RecIndex;
                    string ft = CleanText(text.Raw(focusables[0].Text));
                    if (joinedPrompts.Length > 0 && ft.Length > 0 && joinedPrompts != ft)
                        Dialog.Prompt = joinedPrompts + "\n" + ft;
                    else
                        Dialog.Prompt = joinedPrompts.Length > 0 ? joinedPrompts : ft;
                }
                else
                {
                    Dialog.Prompt = joinedPrompts;
                }
            }

            if (digits.Count >= 1)
            {
                Dialog.HasFee = true;
                Dialog.Fee = digits[0].DigitValue;
                Dialog.FeeText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", digits[0].DigitValue);
            }
            if (digits.Count >= 2)
            {
                Dialog.HasGilAfter = true;
                Dialog.GilAfter = digits[1].DigitValue;
                Dialog.GilAfterText = string.Format(CultureInfo.InvariantCulture, "{0:N0} Gil", digits[1].DigitValue);
            }
        }

        private void BuildHelpOrMonitor(ArenaState state, IArenaTextResolver text)
        {
            var focusables = new List<ArenaItem>(16);
            var bodyTexts = new List<ArenaItem>(32);
            var pictures = new List<ArenaItem>(4);
            var values = new List<ArenaItem>(8);
            var dialogItems = new List<ArenaItem>(4);
            ArenaItem? navSource = null;

            for (int i = 0; i < state.Items.Count; i++)
            {
                var it = state.Items[i];
                if (it.FromDialog) { dialogItems.Add(it); continue; }
                if (it.IsPicture) { pictures.Add(it); continue; }

                // Footer hint band (y >= 340, non-focusable, non-digit)
                if (it.Y >= 340 && !it.Focusable && !it.HasDigit && it.Kind == ArenaItem.KindText)
                {
                    string hint = CleanText(text.Raw(it.Text));
                    if (hint.Length > 0) FooterHint = hint;
                    continue;
                }

                // Header band (y < 65, non-focusable, non-digit)
                if (it.Y < 65 && !it.Focusable && !it.HasDigit && it.Kind == ArenaItem.KindText)
                {
                    string hdr = CleanText(text.Raw(it.Text));
                    if (hdr.Length > 0 && Title.Length == 0)
                    {
                        Title = hdr;
                        continue;
                    }
                }

                if (it.Focusable)
                {
                    focusables.Add(it);
                    if (it.IsTarget || navSource == null) navSource = it;
                }
                else if (it.Kind == ArenaItem.KindValue || it.HasDigit)
                {
                    values.Add(it);
                }
                else
                {
                    bodyTexts.Add(it);
                }
            }

            // Navigation capabilities: prefer authoritative header flags (which survive off-screen Dummy targets).
            bool hasHeaderNav = state.TargetCanBack || state.TargetCanExit || state.TargetHasPrev || state.TargetHasNext;
            if (hasHeaderNav)
            {
                CanGoBack = state.TargetCanBack || state.TargetCanExit;
                IsExitBack = state.TargetCanExit && !state.TargetCanBack;
                HasPrevPage = state.TargetHasPrev;
                HasNextPage = state.TargetHasNext;
            }
            else if (navSource != null)
            {
                CanGoBack = true;
                HasPrevPage = navSource.Nav[2] == ArenaItem.NavOtherPage;
                HasNextPage = navSource.Nav[3] == ArenaItem.NavOtherPage;
                bool cancelOther = navSource.Nav[7] != ArenaItem.NavNone;
                IsExitBack = !cancelOther;
            }
            else
            {
                CanGoBack = true;
                IsExitBack = false;
            }

            // 1. Two-column selectable grid (e.g. Basic Terms 12 topics, Overdrive Modes 9 modes)
            int minX = int.MaxValue, maxX = int.MinValue;
            for (int i = 0; i < focusables.Count; i++)
            {
                if (focusables[i].X < minX) minX = focusables[i].X;
                if (focusables[i].X > maxX) maxX = focusables[i].X;
            }
            if (focusables.Count >= 4 && maxX - minX > 100)
            {
                Kind = ArenaScreenKind.AreaSelect;
                if (Subtitle.Length == 0 && Title.Length > 0)
                {
                    Subtitle = Title;
                    Title = state.IsSphereMonitor ? "Sphere Monitor" : (state.IsHelp ? "Help" : Title);
                }
                int splitX = (minX + maxX) / 2;
                focusables.Sort((a, b) =>
                {
                    int cy = a.Y.CompareTo(b.Y);
                    return cy != 0 ? cy : a.X.CompareTo(b.X);
                });
                int row = 0;
                int prevY = int.MinValue;
                for (int i = 0; i < focusables.Count; i++)
                {
                    var it = focusables[i];
                    if (prevY != int.MinValue && Math.Abs(it.Y - prevY) > 10) row++;
                    prevY = it.Y;
                    int col = it.X > splitX ? 1 : 0;
                    string name = CleanText(text.Raw(it.Text));
                    Areas.Add(new ArenaAreaCell(it.RecIndex, col, row, name, it.IsTarget, it.Dimmed));
                }
                if (dialogItems.Count > 0) BuildDialog(dialogItems, text);
                return;
            }

            // 2. Illustrated or prose article page (0 focusables: Basic Controls diagrams, Basic Terms articles, Reference details)
            if (focusables.Count == 0 && (pictures.Count > 0 || bodyTexts.Count > 0 || values.Count > 0))
            {
                Kind = ArenaScreenKind.HelpArticle;
                string section = state.IsSphereMonitor ? "Sphere Monitor" : (state.IsHelp ? "Help" : "");
                if (Title.Length > 0 && section.Length > 0 && !string.Equals(Title, section, StringComparison.Ordinal))
                    Subtitle = section;

                if (pictures.Count > 0)
                {
                    var pic = pictures[0];
                    Article.HasPicture = true;
                    Article.PictureId = pic.PictureId;
                    Article.PictureWidth = pic.PictureWidth;
                    Article.PictureHeight = pic.PictureHeight;
                    Article.PictureX = pic.X;
                    Article.PictureY = pic.Y;
                }

                bodyTexts.Sort((a, b) =>
                {
                    int cy = a.Y.CompareTo(b.Y);
                    return cy != 0 ? cy : a.X.CompareTo(b.X);
                });

                // Detect 2-column callouts below a diagram (e.g. Battle Mode 1..4 callout cards).
                bool isCalloutGrid = false;
                if (Article.HasPicture && bodyTexts.Count >= 2 && bodyTexts.Count <= 6)
                {
                    int bMinX = int.MaxValue, bMaxX = int.MinValue, bMinY = int.MaxValue;
                    for (int i = 0; i < bodyTexts.Count; i++)
                    {
                        if (bodyTexts[i].X < bMinX) bMinX = bodyTexts[i].X;
                        if (bodyTexts[i].X > bMaxX) bMaxX = bodyTexts[i].X;
                        if (bodyTexts[i].Y < bMinY) bMinY = bodyTexts[i].Y;
                    }
                    if (bMaxX - bMinX > 100 && bMinY >= Article.PictureY + 120)
                        isCalloutGrid = true;
                }

                if (isCalloutGrid)
                {
                    for (int i = 0; i < bodyTexts.Count; i++)
                    {
                        string s = CleanText(RichText(text, bodyTexts[i].Text));
                        if (s.Length > 0) Article.Callouts.Add(s);
                    }
                }
                else
                {
                    int bMinX = int.MaxValue, bMinY = int.MaxValue;
                    for (int i = 0; i < bodyTexts.Count; i++)
                    {
                        var bt = bodyTexts[i];
                        string s = CleanText(RichText(text, bt.Text));
                        if (s.Length == 0) continue;
                        if (bt.X < bMinX) bMinX = bt.X;
                        if (bt.Y < bMinY) bMinY = bt.Y;
                        Article.BodyBlocks.Add(s);
                    }
                    for (int i = 0; i < values.Count; i++)
                    {
                        string val = values[i].DigitValue.ToString(CultureInfo.InvariantCulture);
                        Article.BodyBlocks.Add(val);
                    }
                    Article.DiagramOnly = Article.HasPicture && Article.BodyBlocks.Count == 0 && Article.Callouts.Count == 0;
                    Article.SideBySide = Article.HasPicture && Article.BodyBlocks.Count > 0
                        && bMinX >= Article.PictureX + 40 && bMinY < Article.PictureY + 80;
                }

                if (dialogItems.Count > 0) BuildDialog(dialogItems, text);
                return;
            }

            // 3. Single-column selectable list (Sphere Monitor main/fiends/tutorials/controls, Help submenus & Auto-Abilities)
            Kind = ArenaScreenKind.Generic;
            if (state.IsSphereMonitor && Title.Length > 0 && Subtitle.Length == 0)
                Subtitle = "Sphere Monitor";

            var allBody = new List<ArenaItem>(focusables.Count + bodyTexts.Count + values.Count);
            allBody.AddRange(focusables);
            allBody.AddRange(bodyTexts);
            allBody.AddRange(values);
            allBody.Sort((a, b) =>
            {
                int cy = a.Y.CompareTo(b.Y);
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });
            for (int i = 0; i < allBody.Count; i++)
            {
                var it = allBody[i];
                string s = CleanText(text.Raw(it.Text));
                if (s.Length == 0 && (it.HasDigit || it.Kind == ArenaItem.KindValue))
                    s = it.DigitValue.ToString(CultureInfo.InvariantCulture);
                if (s.Length == 0) continue;
                GenericRows.Add(new ArenaGenericRow(it.RecIndex, s, it.Focusable, it.IsTarget, it.Dimmed));
            }
            if (dialogItems.Count > 0)
                BuildDialog(dialogItems, text);
        }

        private static string RichText(IArenaTextResolver text, byte[] bytes) =>
            text is IArenaRichTextResolver rich ? rich.Rich(bytes) : text.Raw(bytes);

        private static string JoinPromptTexts(List<ArenaItem> prompts, IArenaTextResolver text)
        {
            if (prompts.Count == 0) return "";
            if (prompts.Count == 1) return CleanText(text.Raw(prompts[0].Text));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < prompts.Count; i++)
            {
                string s = CleanText(text.Raw(prompts[i].Text));
                if (s.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(s);
            }
            return sb.ToString();
        }

        private static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            return raw.Trim();
        }
    }
}
