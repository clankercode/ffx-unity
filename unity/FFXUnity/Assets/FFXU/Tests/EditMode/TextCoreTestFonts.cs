// FFXU (lane textcore-queue): EditMode tests destroy their temporary FontAssets without poisoning TextCore's queues.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.TextCore.Text;

namespace FFXU.Tests
{
    /// <summary>
    /// TextCore keeps static queues of work for the next text layout: atlas textures that gained glyphs (to
    /// <c>Apply()</c>), and font assets whose kerning or font features need an update. A test that lays out text with a
    /// temporary <see cref="FontAsset"/> queues that font's atlas. If the font is then destroyed, its atlas stays in the
    /// queue, and the next test's first text layout throws <c>MissingReferenceException</c> ("Texture2D has been
    /// destroyed") from <c>FontAsset.UpdateFontAssetsInUpdateQueue</c> (release 202: 24 BugReportDragTests after the
    /// Blitz tests). Every EditMode test destroys a FontAsset through <see cref="Destroy(FontAsset?)"/>, and the
    /// assembly-wide <c>RealDataIsolation</c> hooks call <see cref="PurgeDestroyed"/> around every test, so a font that
    /// runtime code destroys (ModFontRegistry, Ui) can't break the next test either.
    /// <para>The queues are TextCore internals read by reflection (Unity 6000.3: <c>k_FontAssets_*UpdateQueue</c> lists,
    /// each with a <c>*UpdateQueueLookup</c> set of instance ids that gates adding to the list). The flush walks the
    /// atlas list as many times as its lookup has ids, so <see cref="PurgeDestroyed"/> only removes a list entry together
    /// with its lookup entry. If a Unity update renames any of them, everything here quietly does nothing
    /// (<see cref="Missing"/> names it and <c>TextCoreTestFontsTests</c> says so).</para>
    /// <para>A destroyed font's managed part also outlives it: TextCore's <c>TextResourceManager</c> has every font a text was
    /// laid out with in static tables, and UI Toolkit's <c>StyleCache</c> has the computed styles that name one, for the
    /// whole run. With each goes its table of kerning pairs: 0.8 MB for every panel a test lays a text out in (measured,
    /// lane opt-tests-cloth-and-other). <see cref="PurgeDestroyed"/> takes the destroyed fonts out of the first and
    /// empties their tables, whoever else still holds them (<see cref="ForgetDestroyed"/>).</para>
    /// </summary>
    internal static class TextCoreTestFonts
    {
        /// <summary><c>TextResourceManager</c>'s tables: every font by its id (in a struct), by its name, and by its
        /// family and style.</summary>
        private static readonly string[] FontTableNames =
        {
            "s_FontAssetReferences", "s_FontAssetNameReferenceLookup", "s_FontAssetFamilyNameAndStyleReferenceLookup",
        };
        private static readonly Type? FontTablesType = typeof(FontAsset).Assembly.GetType("UnityEngine.TextCore.Text.TextResourceManager");
        private static readonly FieldInfo? PairsField =
            typeof(FontAsset).GetField("m_FontFeatureTable", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly List<object> DestroyedKeys = new List<object>();

        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] QueueNames =
        {
            "k_FontAssets_AtlasTexturesUpdateQueue",
            "k_FontAssets_KerningUpdateQueue",
            "k_FontAssets_FontFeaturesUpdateQueue",
        };

        private static readonly MethodInfo? FlushMethod =
            typeof(FontAsset).GetMethod("UpdateFontAssetsInUpdateQueue", AnyStatic, null, Type.EmptyTypes, null);

        /// <summary>Whether the flush and every queue with its lookup were found by reflection.</summary>
        internal static bool QueuesFound => Missing() == null;

        /// <summary>
        /// The first TextCore internal this can't find: the flush, a queue list, or the <c>Remove(int)</c> of a queue's
        /// lookup set. Null when all are there, as in Unity 6000.3. A Unity update that renames one shows up here.
        /// </summary>
        internal static string? Missing()
        {
            if (FlushMethod == null) return "FontAsset.UpdateFontAssetsInUpdateQueue";
            foreach (string name in QueueNames)
            {
                if (QueueField(name) == null) return "FontAsset." + name;
                if (LookupField(name)?.FieldType.GetMethod("Remove", new[] { typeof(int) }) == null)
                    return "FontAsset." + name + "Lookup.Remove(int)";
            }
            if (PairsField?.FieldType != typeof(FontFeatureTable)) return "FontAsset.m_FontFeatureTable";
            foreach (string name in FontTableNames)
            {
                FieldInfo? table = FontTablesType?.GetField(name, AnyStatic);
                if (table == null || !typeof(IDictionary).IsAssignableFrom(table.FieldType)) return "TextResourceManager." + name;
                Type held = table.FieldType.GetGenericArguments()[1];
                if (held != typeof(FontAsset) && FontOf(held) == null) return "TextResourceManager." + name + "'s fontAsset";
            }
            return null;
        }

        /// <summary>The live entries of one queue, for tests (empty when the field is absent).</summary>
        internal static List<object?> Entries(string queueName)
        {
            var list = new List<object?>();
            if (QueueField(queueName)?.GetValue(null) is IList queue) foreach (object? o in queue) list.Add(o);
            return list;
        }

        /// <summary>
        /// Does TextCore's pending work now (what the next text layout would do first), after dropping destroyed
        /// entries so the flush itself can't throw.
        /// </summary>
        internal static void Flush()
        {
            PurgeDestroyed();
            FlushMethod?.Invoke(null, null);
        }

        /// <summary>Flushes TextCore's queues, then destroys <paramref name="font"/> (and its atlas textures).</summary>
        internal static void Destroy(FontAsset? font)
        {
            Flush();
            if (font != null) UnityEngine.Object.DestroyImmediate(font);
            // Destroying can't queue anything, but a font destroyed elsewhere earlier may have been queued since.
            PurgeDestroyed();
        }

        /// <summary>Destroys every font of <paramref name="fonts"/> as <see cref="Destroy(FontAsset?)"/> does.</summary>
        internal static void Destroy(IList<FontAsset>? fonts)
        {
            if (fonts == null) return;
            Flush();
            for (int i = 0; i < fonts.Count; i++)
                if (fonts[i] != null) UnityEngine.Object.DestroyImmediate(fonts[i]);
            PurgeDestroyed();
        }

        /// <summary>
        /// Drops destroyed entries from TextCore's update queues and their lookups. Returns how many entries were
        /// dropped; never throws.
        /// </summary>
        internal static int PurgeDestroyed()
        {
            int dropped = 0;
            foreach (string name in QueueNames)
                dropped += Purge(QueueField(name), LookupField(name));
            ForgetDestroyed();
            return dropped;
        }

        /// <summary>
        /// Takes the destroyed fonts out of <c>TextResourceManager</c>'s tables and empties their kerning pairs. An entry goes
        /// by the font it holds, not by that font's name: a live font of the same name keeps its own. Returns how many
        /// entries went; never throws.
        /// </summary>
        internal static int ForgetDestroyed()
        {
            int forgotten = 0;
            try
            {
                foreach (string name in FontTableNames)
                {
                    if (!(FontTablesType?.GetField(name, AnyStatic)?.GetValue(null) is IDictionary table)) continue;
                    DestroyedKeys.Clear();
                    foreach (DictionaryEntry entry in table)
                    {
                        object? held = entry.Value is FontAsset || entry.Value == null ? entry.Value : FontOf(entry.Value.GetType())?.GetValue(entry.Value);
                        // destroyed, not a real null: as in Purge
                        if (!(held is UnityEngine.Object font) || font != null) continue;
                        DestroyedKeys.Add(entry.Key);
                        PairsField?.SetValue(held, Activator.CreateInstance(PairsField.FieldType, nonPublic: true));
                    }
                    foreach (object key in DestroyedKeys) table.Remove(key);
                    forgotten += DestroyedKeys.Count;
                }
            }
            catch (Exception)
            {
                // A guard, as Purge is: an unexpected internal shape must never fail a test that did nothing wrong.
            }
            DestroyedKeys.Clear();
            return forgotten;
        }

        private static FieldInfo? FontOf(Type reference) =>
            reference.GetField("fontAsset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        /// <summary>A font's kerning pairs, destroyed or not, for tests.</summary>
        internal static object? Pairs(FontAsset font) => PairsField?.GetValue(font);

        /// <summary>The fonts TextCore's tables hold, destroyed ones among them, for tests.</summary>
        internal static List<object?> Remembered()
        {
            var fonts = new List<object?>();
            if (FontTablesType?.GetField(FontTableNames[0], AnyStatic)?.GetValue(null) is IDictionary table)
                foreach (object reference in table.Values) fonts.Add(FontOf(reference.GetType())?.GetValue(reference));
            return fonts;
        }

        /// <summary>
        /// Drops the destroyed entries of one queue: a list field and the lookup field it is paired with
        /// (<c>Remove(int)</c> of its id set). The two are only ever changed together, so nothing is dropped when
        /// either is missing (<see cref="Missing"/> names it). Never throws.
        /// </summary>
        internal static int Purge(FieldInfo? queue, FieldInfo? lookup)
        {
            int dropped = 0;
            try
            {
                if (queue == null || lookup == null) return dropped;
                if (!(queue.GetValue(null) is IList list)) return dropped;
                object? ids = lookup.GetValue(null);
                MethodInfo? remove = ids?.GetType().GetMethod("Remove", new[] { typeof(int) });
                if (ids == null || remove == null) return dropped;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    // Only a destroyed UnityEngine.Object goes (it compares equal to null through its overloaded ==). A
                    // live one stays, and a real null has no id to leave the lookup with, so it stays too.
                    if (!(list[i] is UnityEngine.Object gone) || gone != null) continue;
                    // The lookup first: should this throw, the flush walks the list too few times, never past its end.
                    remove.Invoke(ids, new object[] { gone.GetInstanceID() });
                    list.RemoveAt(i);
                    dropped++;
                }
            }
            catch (Exception)
            {
                // A guard: an unexpected internal shape must never fail a test that did nothing wrong.
            }
            return dropped;
        }

        private static FieldInfo? QueueField(string name) => typeof(FontAsset).GetField(name, AnyStatic);

        private static FieldInfo? LookupField(string name) => typeof(FontAsset).GetField(name + "Lookup", AnyStatic);
    }
}
