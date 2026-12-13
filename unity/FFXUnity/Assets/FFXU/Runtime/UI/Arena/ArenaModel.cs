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

    public enum ArenaScreenKind : byte
    {
        Loading = 0,
        AreaSelect = 1,
        FiendList = 2,
        Generic = 3,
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
                BuildGeneric(state, text);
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

        private void BuildGeneric(ArenaState state, IArenaTextResolver text)
        {
            Kind = ArenaScreenKind.Generic;
            CanGoBack = true;
            IsExitBack = true;
            var sorted = new List<ArenaItem>(state.Items.Count);
            var dialogItems = new List<ArenaItem>(4);
            ArenaItem? navSource = null;
            for (int i = 0; i < state.Items.Count; i++)
            {
                var it = state.Items[i];
                if (it.FromDialog) { dialogItems.Add(it); continue; }
                sorted.Add(it);
                if (it.Focusable && (it.IsTarget || navSource == null))
                    navSource = it;
            }
            if (navSource != null)
            {
                HasPrevPage = navSource.Nav[2] == ArenaItem.NavOtherPage;
                HasNextPage = navSource.Nav[3] == ArenaItem.NavOtherPage;
                IsExitBack = navSource.CanExit && navSource.Nav[7] == ArenaItem.NavNone;
            }
            sorted.Sort((a, b) =>
            {
                int cy = a.Y.CompareTo(b.Y);
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });
            for (int i = 0; i < sorted.Count; i++)
            {
                var it = sorted[i];
                string s = CleanText(text.Raw(it.Text));
                if (s.Length == 0 && it.HasDigit)
                    s = it.DigitValue.ToString(CultureInfo.InvariantCulture);
                if (s.Length == 0) continue;
                if (Title.Length == 0 && !it.Focusable && it.Y < 50)
                {
                    Title = s;
                    continue;
                }
                GenericRows.Add(new ArenaGenericRow(it.RecIndex, s, it.Focusable, it.IsTarget, it.Dimmed));
            }
            if (dialogItems.Count > 0)
                BuildDialog(dialogItems, text);
        }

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
