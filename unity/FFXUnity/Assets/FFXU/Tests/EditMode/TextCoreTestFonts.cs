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
    /// <para>The queues are TextCore internals read by reflection (Unity 6000.3: <c>k_FontAssets_*UpdateQueue</c> lists
    /// with <c>*Lookup</c> instance-id sets). If a Unity update renames them, everything here quietly does nothing
    /// (<see cref="QueuesFound"/> turns false and <c>TextCoreTestFontsTests</c> says so).</para>
    /// </summary>
    internal static class TextCoreTestFonts
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] QueueNames =
        {
            "k_FontAssets_AtlasTexturesUpdateQueue",
            "k_FontAssets_KerningUpdateQueue",
            "k_FontAssets_FontFeaturesUpdateQueue",
        };

        private static readonly MethodInfo? FlushMethod =
            typeof(FontAsset).GetMethod("UpdateFontAssetsInUpdateQueue", AnyStatic, null, Type.EmptyTypes, null);

        /// <summary>Whether all three queues and the flush were found by reflection.</summary>
        internal static bool QueuesFound
        {
            get
            {
                if (FlushMethod == null) return false;
                foreach (string name in QueueNames)
                    if (Queue(name) == null) return false;
                return true;
            }
        }

        /// <summary>The live entries of one queue, for tests (empty when the field is absent).</summary>
        internal static List<object?> Entries(string queueName)
        {
            var list = new List<object?>();
            var queue = Queue(queueName);
            if (queue != null) foreach (object? o in queue) list.Add(o);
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
        /// Drops destroyed (or null) atlas textures and font assets from TextCore's update queues and their lookups.
        /// Returns how many entries were dropped; never throws.
        /// </summary>
        internal static int PurgeDestroyed()
        {
            int dropped = 0;
            foreach (string name in QueueNames)
            {
                try
                {
                    var queue = Queue(name);
                    if (queue == null) continue;
                    object? lookup = typeof(FontAsset).GetField(name + "Lookup", AnyStatic)?.GetValue(null);
                    MethodInfo? remove = lookup?.GetType().GetMethod("Remove", new[] { typeof(int) });
                    for (int i = queue.Count - 1; i >= 0; i--)
                    {
                        object? entry = queue[i];
                        // A destroyed UnityEngine.Object compares equal to null through its overloaded ==.
                        if (entry is UnityEngine.Object o && o != null) continue;
                        queue.RemoveAt(i);
                        dropped++;
                        if (entry is UnityEngine.Object gone && remove != null)
                            remove.Invoke(lookup, new object[] { gone.GetInstanceID() });
                    }
                }
                catch (Exception)
                {
                    // A guard: an unexpected internal shape must never fail a test that did nothing wrong.
                }
            }
            return dropped;
        }

        private static IList? Queue(string name) =>
            typeof(FontAsset).GetField(name, AnyStatic)?.GetValue(null) as IList;
    }
}
