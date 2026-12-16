// FFXU (lane B471, pause-map-white): the one door every UI picture fed by a RenderTexture goes through.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B471: every UI picture fed by a RenderTexture goes through here, and none of them can stay white. A
    /// RenderTexture goes quietly: its maker frees it when it is asked for the same picture at another pixel size (the
    /// old one reads as null from then on) or only releases it (<see cref="RenderTexture.IsCreated"/> is false then),
    /// and an element still holding it draws what the driver gives an empty sampler, white on the owner's. The Esc
    /// menu's room map did: a bug report asked the room map for the Settings page's wider rail, which freed the still
    /// the Home page's picture shows, and Back to Home found its box as it left it (same size, same scale), so it never
    /// asked again.
    /// <list type="bullet">
    /// <item><see cref="Show"/>: puts a texture on an element (<see cref="Image"/>, or any element's way of showing one).
    /// One that is not live is never put there: the element is hidden, and its picture is asked again.</item>
    /// <item><see cref="Watch"/>: an element that draws its own mesh with the texture (a <c>generateVisualContent</c>
    /// element) says what it draws with now, and keeps <see cref="Live"/> at the mesh, so a dead texture never gets
    /// into it.</item>
    /// <item><see cref="Tick"/>, once a frame before the frame is drawn (<see cref="Application.onBeforeRender"/>, after
    /// every maker's own update): a picture whose texture went is hidden at once and made again by its owner's
    /// <c>redraw</c>; without one, or when that has nothing either, it stays hidden until its owner brings a live
    /// texture (asked half a second apart, a dozen times at most).</item>
    /// </list>
    /// Nothing is allocated on the frame's path: a slot is made once per element and kept until <see cref="Unbind"/>.
    /// </summary>
    internal static class LivePicture
    {
        /// <summary>How long to wait before asking a lost picture's maker again, and how many times.</summary>
        internal const double RetrySeconds = .5;
        internal const int Retries = 12;

        private sealed class Slot
        {
            internal VisualElement Element = null!;
            /// <summary>Puts a texture on the element (null: nothing); a watcher's draws its own mesh and has none.</summary>
            internal Action<Texture?> Put = null!;
            /// <summary>The owner's way to make the picture again; null when only its maker's next frame can.</summary>
            internal Func<Texture?>? Redraw;
            /// <summary>The texture the element was last given: a plain reference, so one that is destroyed is still
            /// told from "none".</summary>
            internal Texture? Texture;
            /// <summary>The owner wants a picture: its texture is kept live.</summary>
            internal bool Wanted, Hidden;
            /// <summary>The owner's own inline way with the element's visibility when this class hid it (kept as it was,
            /// keyword and value, and put back as it was).</summary>
            /// <para>A texture that is not live is never left on an element either: it is taken off, so an element that
            /// draws nothing without one already shows none, and this is for the rest (an owner's own way, a style sheet).</para>
            internal StyleEnum<Visibility> Own;
            internal int Tries;
            internal double NextTry;
            /// <summary>Asked again the moment the element is back in a panel: nothing white on that frame either.</summary>
            internal EventCallback<AttachToPanelEvent>? Attached;
        }

        private static readonly List<Slot> Slots = new();
        private static bool _hooked;
        /// <summary>Without a graphics device (the editor's <c>-nographics</c> batch, where the EditMode tests run) no
        /// RenderTexture is ever created: they all count as live there, and a destroyed one is still caught.</summary>
        private static readonly bool NoGraphics = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;
        /// <summary>For the checks: whether a RenderTexture has its graphics resource, in place of
        /// <see cref="RenderTexture.IsCreated"/> (which no RenderTexture has without a graphics device).</summary>
        internal static Func<RenderTexture, bool>? ResourceLive;
        private static double Now => Time.realtimeSinceStartupAsDouble;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Install()
        {
            if (_hooked) return;
            _hooked = true;
            Application.onBeforeRender += Tick;
        }

        /// <summary>
        /// A texture a picture can be drawn from: one that exists (a destroyed object is null to this, as it is to the
        /// engine), and a RenderTexture that has its graphics resource (a released one has none).
        /// </summary>
        internal static bool Live(Texture? texture) =>
            texture != null && (texture is not RenderTexture rt || (ResourceLive?.Invoke(rt) ?? (NoGraphics || rt.IsCreated())));

        /// <summary>For the checks: the elements that have a slot.</summary>
        internal static int Count => Slots.Count;

        /// <summary>
        /// Shows <paramref name="texture"/> on the <see cref="Image"/>: true when it is on it. Null takes the picture off;
        /// a texture that is not <see cref="Live"/> is never put on (the picture is hidden and asked again).
        /// <paramref name="redraw"/> makes the picture again once its texture goes (kept from an earlier call when null).
        /// </summary>
        internal static bool Show(Image image, Texture? texture, Func<Texture?>? redraw = null)
        {
            int i = IndexOf(image);
            if (i < 0) i = Add(image, t => image.image = t);
            return Show(Slots[i], texture, redraw);
        }

        /// <summary>
        /// The same for any element, with the owner's own way of showing a texture (<paramref name="put"/>: null on its
        /// own takes the picture off). An owner that gives null for <paramref name="put"/> keeps the one it gave before.
        /// </summary>
        internal static bool Show(VisualElement element, Texture? texture, Action<Texture?>? put, Func<Texture?>? redraw = null)
        {
            int i = IndexOf(element);
            if (i < 0) i = Add(element, put ?? None);
            else if (put != null) Slots[i].Put = put;
            return Show(Slots[i], texture, redraw);
        }

        /// <summary>
        /// An element that draws its own mesh with the texture (a <c>generateVisualContent</c> element) says what it
        /// draws with now, each time that changes. A texture that is not <see cref="Live"/> hides the element (and its
        /// mesh is to keep <see cref="Live"/> too: one drawn meanwhile shows nothing); a live one shows it again.
        /// </summary>
        internal static void Watch(VisualElement element, Texture? texture, Func<Texture?>? redraw = null)
        {
            int i = IndexOf(element);
            if (i < 0) i = Add(element, None);
            Show(Slots[i], texture, redraw);
        }

        /// <summary>
        /// The owner's own tick asks for its element right now (an element that is drawn again in the same frame it is
        /// shown, as the Esc menu's rail when its page comes back): nothing is left for the frame's call.
        /// </summary>
        internal static void Check(VisualElement element)
        {
            int i = IndexOf(element);
            if (i >= 0) AskAgain(Slots[i], Now);
        }

        private static bool Show(Slot slot, Texture? texture, Func<Texture?>? redraw)
        {
            if (redraw != null) slot.Redraw = redraw;
            if (texture == null)
            {
                // the owner shows nothing (the room has no map, the movie is off): not a picture to keep live
                slot.Wanted = false;
                Put(slot, null);
                return false;
            }
            slot.Wanted = true;
            if (!ReferenceEquals(slot.Texture, texture)) { slot.Tries = 0; slot.NextTry = 0; }
            if (!Live(texture))
            {
                // nothing white: the element shows none (the slot keeps the dead one, to be told from a new one next time),
                // is hidden, and is asked again from now
                slot.Put(null);
                Hide(slot);
                return false;
            }
            Put(slot, texture);
            return true;
        }

        private static void Put(Slot slot, Texture? texture)
        {
            slot.Texture = texture;
            slot.Put(texture);
            if (slot.Hidden)
            {
                slot.Hidden = false;
                // the owner's own way back, as it was (nothing inline is nothing inline again)
                slot.Element.style.visibility = slot.Own;
            }
        }

        private static void Hide(Slot slot)
        {
            if (slot.Hidden) return;
            slot.Hidden = true;
            var style = slot.Element.style;
            slot.Own = style.visibility;
            style.visibility = Visibility.Hidden;
            slot.Element.MarkDirtyRepaint();
        }

        /// <summary>The frame's own call, before the frame is drawn.</summary>
        private static void Tick() => Tick(Now);

        /// <summary>
        /// Asks every picture whose texture went for it again: hidden first (nothing white while it is waited for),
        /// then its owner's <c>redraw</c>; a live answer is shown at once.
        /// </summary>
        internal static void Tick(double now)
        {
            for (int i = 0; i < Slots.Count; i++) AskAgain(Slots[i], now);
        }

        private static void AskAgain(Slot slot, double now)
        {
            if (!slot.Wanted || Live(slot.Texture) || slot.Tries >= Retries || now < slot.NextTry) return;
            slot.Tries++;
            slot.NextTry = now + RetrySeconds;
            Hide(slot);
            Texture? again = slot.Redraw?.Invoke();
            if (Live(again)) Put(slot, again);
        }

        /// <summary>The element is let go: nothing is asked for it again (an owner's Dispose calls this).</summary>
        internal static void Unbind(VisualElement element)
        {
            int i = IndexOf(element);
            if (i < 0) return;
            Slot slot = Slots[i];
            if (slot.Attached != null) element.UnregisterCallback(slot.Attached);
            Slots.RemoveAt(i);
        }

        /// <summary>For the checks: every element is let go.</summary>
        internal static void Clear()
        {
            for (int i = 0; i < Slots.Count; i++)
                if (Slots[i].Attached != null) Slots[i].Element.UnregisterCallback(Slots[i].Attached);
            Slots.Clear();
        }

        private static int IndexOf(VisualElement element)
        {
            for (int i = 0; i < Slots.Count; i++)
                if (ReferenceEquals(Slots[i].Element, element)) return i;
            return -1;
        }

        private static int Add(VisualElement element, Action<Texture?> put)
        {
            var slot = new Slot { Element = element, Put = put };
            // back in a panel after a while out of one: its texture may have gone meanwhile
            EventCallback<AttachToPanelEvent> attached = _ => AskAgain(slot, Now);
            slot.Attached = attached;
            element.RegisterCallback(attached);
            Slots.Add(slot);
            return Slots.Count - 1;
        }

        private static void None(Texture? texture) { }
    }
}
