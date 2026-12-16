// FFXU (lane B471, pause-map-white): the one door every UI picture fed by a RenderTexture goes through.
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    /// <item><see cref="Show"/>: puts a texture on an element (an <see cref="Image"/>, or any element's own way of
    /// showing one). One that is not <see cref="Live"/> is never put there: the element shows none, is hidden, and its
    /// picture is asked again. (A destroyed texture is null to the engine, so an owner handing one is taken as showing
    /// nothing on purpose: the element shows none, the same way.)</item>
    /// <item><see cref="Watch"/>: an element that draws its own mesh with the texture (a <c>generateVisualContent</c>
    /// element) says what it draws with now, and keeps <see cref="Live"/> at the mesh, so a dead texture never gets
    /// into it.</item>
    /// <item><see cref="Tick"/>, once a frame before the frame is drawn (<see cref="Application.onBeforeRender"/>, after
    /// every maker's own update): a picture whose texture went has nothing left on its element, is hidden, and is made
    /// again by its owner's <c>redraw</c>; without one, or when that has nothing either, it stays hidden until its owner brings a live
    /// texture (asked half a second apart, a dozen times at most). An owner with a tick of its own asks right when it
    /// shows the element again (<see cref="Check"/>).</item>
    /// </list>
    /// Nothing is allocated on the frame's path: a slot is made once per element and kept until <see cref="Unbind"/>;
    /// an owner's each-frame call with the same live picture touches nothing. Owners pass a method, never a lambda made
    /// per frame.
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
            /// <summary>The texture the owner last asked for: a plain reference, so one that is destroyed is still
            /// told from "none".</summary>
            internal Texture? Texture;
            /// <summary>It was found <see cref="Live"/> at the last look (the frame's, or when it was put).</summary>
            internal bool KnownLive;
            /// <summary>The owner wants this picture: its texture is kept live.</summary>
            internal bool Wanted;
            /// <summary>This class hid the element: <see cref="Own"/> is its own inline way with the visibility, to put
            /// back (kept as it was, keyword and value).</summary>
            internal bool Hidden;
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
        private static void Reset() => Slots.Clear();

        /// <summary>Called from the first picture's owner, so on the main thread (<c>onBeforeRender</c> is the main
        /// thread's).</summary>
        private static void Hook()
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
        /// <summary>Slots are let go by their owners (<see cref="Unbind"/>); owners that never say (a battle's portraits, a
        /// view's picture made each time it opens) are forgotten at this count: those whose element is in no panel (its
        /// menu is shut, its screen gone: its owner says again when it shows it).</summary>
        internal const int MaxSlots = 64;

        /// <summary>
        /// Shows <paramref name="texture"/> on the <see cref="Image"/>: true when it is on it. Null takes the picture off;
        /// a texture that is not <see cref="Live"/> is never put on (the picture is hidden and asked again).
        /// <paramref name="redraw"/> makes the picture again once its texture goes (kept from an earlier call when null).
        /// Called again each frame with the same live picture, it does nothing.
        /// </summary>
        internal static bool Show(Image image, Texture? texture, Func<Texture?>? redraw = null)
        {
            int i = IndexOf(image);
            if (i < 0) i = Add(image, ImagePut(image)); // its one closure, made with the slot (review: never per call)
            return Show(Slots[i], texture, redraw);
        }

        /// <summary>
        /// An <see cref="Image"/>'s own way: its <c>image</c> (and no background picture left on the element). In Unity
        /// 6000.3 <c>image = null</c> does nothing while the texture the element holds is destroyed: the setter returns
        /// at once when its new value reads equal to the element's picture, and a destroyed object reads equal to null.
        /// So <c>image</c> keeps handing back that object; the element is what is hidden meanwhile (<see cref="Hide"/>).
        /// A method of its own, never inlined: the closure captures the element, and written in <see cref="Show"/> its
        /// object was made where every call of that began (the compiler makes a closure's object where its enclosing
        /// method starts, whether or not the lambda is reached): once per frame of a movie's picture, 24 bytes each.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Action<Texture?> ImagePut(Image image) =>
            t => { image.image = t; if (t == null) image.style.backgroundImage = StyleKeyword.None; };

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
                // the owner shows nothing on purpose (the room has no map, the movie is off): not a picture to keep live
                slot.Wanted = false;
                if (slot.Hidden || !ReferenceEquals(slot.Texture, null)) Put(slot, null);
                return false;
            }
            slot.Wanted = true;
            if (ReferenceEquals(slot.Texture, texture))
            {
                if (slot.KnownLive) return true; // the owner's each-frame call: it was found live at the last look (this frame's tick, or when it was put)
            }
            else { slot.Tries = 0; slot.NextTry = 0; }
            if (!Live(texture))
            {
                // nothing white: the element shows none (the slot keeps this texture, to be told from a new one next time),
                // is hidden, and is asked again from now
                slot.Texture = texture;
                slot.KnownLive = false;
                Hide(slot);
                return false;
            }
            Put(slot, texture);
            return true;
        }

        /// <summary>A texture on the element again after the last look: what it shows from now on.</summary>
        private static void Put(Slot slot, Texture? texture)
        {
            slot.Texture = texture;
            slot.KnownLive = texture != null;
            // shown again after its texture went (made live once more by its maker): its dozen asks start anew, the
            // half-second pace kept (review: they stayed used up when the same texture went once more)
            slot.Tries = 0;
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
            if (slot.Hidden) return; // once: nothing is set on the element again while it stays hidden
            if (!ReferenceEquals(slot.Texture, null)) slot.Put(null); // nothing of a gone texture is left on the element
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
        /// then its owner's <c>redraw</c>; a live answer is shown at once. One that is live again by itself (a
        /// RenderTexture released and made anew, or one that had no resource yet) is shown again unasked.
        /// </summary>
        internal static void Tick(double now)
        {
            for (int i = 0; i < Slots.Count; i++) AskAgain(Slots[i], now);
        }

        private static void AskAgain(Slot slot, double now)
        {
            if (!slot.Wanted) return;
            if (Live(slot.Texture))
            {
                if (slot.Hidden) Put(slot, slot.Texture);
                return;
            }
            slot.KnownLive = false;
            Hide(slot); // in a panel or out of one: nothing of it is left on the element
            if (slot.Tries >= Retries || now < slot.NextTry) return;
            // out of a panel (its menu is shut, its screen gone): its maker may be keeping the still for the page that
            // opens next, so it is asked the moment the element is back in one
            if (slot.Element.panel == null) return;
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
            if (i >= 0) LetGo(i);
        }

        /// <summary>Every element is let go (the panel's own end; and for the checks): each is shown its owner's way
        /// again first, as <see cref="Unbind"/> does one (review: one left hidden stayed hidden, nobody left to show it).</summary>
        internal static void Clear()
        {
            for (int i = Slots.Count - 1; i >= 0; i--) LetGo(i);
        }

        private static int IndexOf(VisualElement element)
        {
            for (int i = 0; i < Slots.Count; i++)
                if (ReferenceEquals(Slots[i].Element, element)) return i;
            return -1;
        }

        private static int Add(VisualElement element, Action<Texture?> put)
        {
            Hook();
            if (Slots.Count >= MaxSlots)
                for (int i = Slots.Count - 1; i >= 0; i--)
                    if (Slots[i].Element.panel == null) LetGo(i);
            var slot = new Slot { Element = element, Put = put };
            // back in a panel after a while out of one: its texture may have gone meanwhile
            EventCallback<AttachToPanelEvent> attached = _ => AskAgain(slot, Now);
            slot.Attached = attached;
            element.RegisterCallback(attached);
            Slots.Add(slot);
            return Slots.Count - 1;
        }

        /// <summary>The slot is dropped: nothing is asked for its element again, and it is shown its owner's way again
        /// (its owner says anew when it shows it next: a picture that is not <see cref="Live"/> is never put on).</summary>
        private static void LetGo(int i)
        {
            Slot slot = Slots[i];
            if (slot.Attached != null) slot.Element.UnregisterCallback(slot.Attached);
            if (slot.Hidden)
            {
                slot.Hidden = false;
                slot.Element.style.visibility = slot.Own;
            }
            Slots.RemoveAt(i);
        }

        private static void None(Texture? texture) { }
    }
}
