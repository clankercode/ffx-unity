#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace FFXU.Interop
{
    /// <summary>What of the player's own a borrowed block leaves in place.</summary>
    [Flags]
    public enum SaveBorrowKeep : uint
    {
        None = 0,
        /// <summary>The config word, except the sphere grid's kind, which belongs to the grid in the block.</summary>
        Config = 1,
        Names = 2,
        All = Config | Names,
    }

    /// <summary>What a player takes home from a shared battle.</summary>
    public sealed class SaveSpoils
    {
        public uint Gil;
        /// <summary>Item id (0x2000..0x206f) and amount (1..99).</summary>
        public readonly List<KeyValuePair<int, int>> Items = new List<KeyValuePair<int, int>>();
        /// <summary>AP for Tidus .. Rikku. Only characters who have joined in the player's own save get theirs.</summary>
        public readonly uint[] Ap = new uint[SaveBorrow.Members];
    }

    /// <summary>The native side's rules for a borrow's arguments (<c>save_borrow.rs</c>), so that a bad one is refused
    /// with a reason before the call.</summary>
    public static class SaveBorrow
    {
        public const int BlockSize = 0x68C0;
        public const int Members = 7;
        public const uint MaxGil = 999_999_999;
        public const uint MaxAp = 99_999_999;
        public const int MaxItems = 0x70;
        public const int FirstItem = 0x2000;
        public const int LastItem = 0x206f;
        public const int MaxCount = 99;

        /// <summary>Null when <paramref name="block"/> can be borrowed, else the reason.</summary>
        public static string? CheckBlock(byte[]? block)
        {
            if (block == null) return "save borrow: no block";
            return block.Length == BlockSize ? null : $"save borrow: the block has {block.Length} bytes, not {BlockSize}";
        }

        /// <summary>Null when <paramref name="spoils"/> can be paid, else the reason.</summary>
        public static string? CheckSpoils(SaveSpoils spoils)
        {
            if (spoils.Gil > MaxGil) return $"spoils: at most {MaxGil} gil";
            if (spoils.Items.Count > MaxItems) return $"spoils: at most {MaxItems} items";
            foreach (var item in spoils.Items)
            {
                if (item.Key < FirstItem || item.Key > LastItem) return $"spoils: no such item (id 0x{item.Key:x})";
                if (item.Value < 1 || item.Value > MaxCount) return $"spoils: 1 to {MaxCount} of an item";
            }
            foreach (uint ap in spoils.Ap)
                if (ap > MaxAp) return $"spoils: at most {MaxAp} AP each";
            return null;
        }

        /// <summary>The items as the native call takes them: id, amount, id, amount.</summary>
        internal static uint[] ItemWords(SaveSpoils spoils)
        {
            var words = new uint[2 * spoils.Items.Count];
            for (int i = 0; i < spoils.Items.Count; i++)
            {
                words[2 * i] = (uint)spoils.Items[i].Key;
                words[2 * i + 1] = (uint)spoils.Items[i].Value;
            }
            return words;
        }
    }

    /// <summary>Where a borrow stands, from the native events: for the battle API (a later lane) and its UI.</summary>
    public sealed class SaveBorrowState
    {
        /// <summary>The live block is another player's.</summary>
        public bool Borrowed { get; private set; }
        /// <summary>What ended the last borrow ("win", "flee", "game over", "abort", "failed", ...); null while one is held and
        /// before the first.</summary>
        public string? LastExit { get; private set; }
        /// <summary>What the last borrow paid; empty for every end but a win or a restore with spoils.</summary>
        public SaveSpoils LastSpoils { get; private set; } = new SaveSpoils();
        /// <summary>What went wrong while the player's own block was put back; empty when nothing did.</summary>
        public IReadOnlyList<string> LastErrors { get; private set; } = Array.Empty<string>();
        /// <summary>Why the last borrow asked for did not happen; null once one is held.</summary>
        public string? NotBorrowed { get; private set; }
        /// <summary>A save or an edit of the block was refused: the text for the player. Null when none was since the borrow.</summary>
        public string? Refusal { get; private set; }

        /// <summary>Takes a JSON array from <see cref="FfxGame.TakeSaveBorrowEvents"/>. False when it is not one; the
        /// state keeps what was read before the fault.</summary>
        public bool Take(string json)
        {
            try
            {
                foreach (var e in JArray.Parse(json)) Take((JObject)e);
                return true;
            }
            catch (Exception e) when (e is Newtonsoft.Json.JsonException || e is InvalidCastException
                                      || e is FormatException || e is OverflowException || e is ArgumentException)
            {
                return false;
            }
        }

        private void Take(JObject e)
        {
            switch ((string?)e["kind"])
            {
                case "borrowed":
                    Borrowed = true;
                    LastExit = Refusal = NotBorrowed = null;
                    LastSpoils = new SaveSpoils();
                    LastErrors = Array.Empty<string>();
                    break;
                case "not_borrowed":
                    NotBorrowed = (string?)e["text"] ?? "";
                    break;
                case "refused":
                    Refusal = (string?)e["text"];
                    break;
                case "restored":
                    var spoils = new SaveSpoils();
                    var paid = e["spoils"] as JObject;
                    spoils.Gil = (uint?)paid?["gil"] ?? 0;
                    foreach (var item in paid?["items"] as JArray ?? new JArray())
                        spoils.Items.Add(new KeyValuePair<int, int>((int)item[0]!, (int)item[1]!));
                    foreach (var ap in paid?["ap"] as JArray ?? new JArray())
                    {
                        int chr = (int)ap[0]!;
                        if (chr >= 0 && chr < spoils.Ap.Length) spoils.Ap[chr] = (uint)ap[1]!;
                    }
                    var errors = new List<string>();
                    foreach (var error in e["errors"] as JArray ?? new JArray()) errors.Add((string?)error ?? "");
                    Borrowed = false;
                    LastExit = (string?)e["exit"];
                    LastSpoils = spoils;
                    LastErrors = errors;
                    break;
            }
        }
    }
}
