// FFXU (lane B44, debug-launcher): the test helper's first tab, Cloisters.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.UI;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// The Cloisters tab: the six Cloisters of Trials with their state in the game's save (the trial done by the story
    /// value, the Destruction Sphere by its Anima bit, both read live from <c>g_SaveData</c> through the cloister record),
    /// and for the chosen one: Warp to it, Warp + skip (no Destruction Sphere), Warp + skip (with Destruction Sphere), and
    /// Keep this cloister (packs the game where it stands, for later warps). <see cref="CloisterWarp"/> says how a warp works.
    /// </summary>
    internal sealed class CloisterTab : TestHelperTab
    {
        public const string Name = "Cloisters";
        private int _chosen;

        public override string Title => Name;

        internal CloisterSite Chosen => CloisterSite.All[_chosen];
        internal void Choose(CloisterSite site) => _chosen = System.Array.IndexOf(CloisterSite.All, site);

        public override void Rows(List<TestRow> rows)
        {
            var state = Ui.Instance?.Cloister?.State;
            bool live = state is { } st && st.Update != 0;
            int story = live ? state!.Value.Story : -1;
            byte bits = live ? state!.Value.ChestBits : (byte)0;
            rows.Add(TestRow.Heading("Cloister of Trials"));
            for (int i = 0; i < CloisterSite.All.Length; i++)
            {
                var site = CloisterSite.All[i];
                int index = i;
                string mark = i == _chosen ? "● " : "○ ";
                rows.Add(TestRow.Button(mark + site.Name, () => _chosen = index, false,
                    live ? site.State(story, bits) : "no save state yet"));
            }
            var chosen = Chosen;
            bool busy = TestHelper.Instance?.Busy == true;
            rows.Add(TestRow.Heading($"{chosen.Name} (room {chosen.Room}) · {chosen.Source()}"));
            rows.Add(TestRow.Button("Warp to it", () => Start(chosen, CloisterWarp.Skip.None), busy));
            rows.Add(TestRow.Button("Warp + skip (no Destruction Sphere)", () => Start(chosen, CloisterWarp.Skip.NoSphere), busy));
            rows.Add(TestRow.Button("Warp + skip (with Destruction Sphere)", () => Start(chosen, CloisterWarp.Skip.WithSphere), busy));
            bool here = GameHost.Instance?.View.Current is { } s && s.World.Map == chosen.Room && s.World.PlayerControl;
            rows.Add(TestRow.Button("Keep this cloister", () =>
            {
                if (GameHost.Instance?.Game is { } game) TestHelper.Instance?.Run("Keep " + chosen.Name, CloisterWarp.KeepPack(chosen, game));
            }, busy || !here, here ? "" : "stand in it first"));
        }

        public override string Info
        {
            get
            {
                var c = Chosen;
                return c.Source() switch
                {
                    "no way yet" => $"No developer save reaches {c.Name}'s cloister: stand in its first room once (from your own save) and choose "
                        + "Keep this cloister; warps there then load it.",
                    "kept pack" => "A warp loads the pack kept in FFXU's data folder (debug/cloister-warps).",
                    "given pack" => "A warp loads the pack this run was given (--cloister-warp-pack).",
                    _ => $"A warp loads developer save {c.DevSave} and walks to the cloister, then keeps a pack there for next time.",
                };
            }
        }

        private static void Start(CloisterSite site, CloisterWarp.Skip skip)
        {
            string name = skip switch
            {
                CloisterWarp.Skip.NoSphere => $"Warp + skip {site.Name} (no sphere)",
                CloisterWarp.Skip.WithSphere => $"Warp + skip {site.Name} (with sphere)",
                _ => $"Warp to {site.Name}",
            };
            TestHelper.Instance?.Run(name, CloisterWarp.Run(site, skip));
        }
    }
}
