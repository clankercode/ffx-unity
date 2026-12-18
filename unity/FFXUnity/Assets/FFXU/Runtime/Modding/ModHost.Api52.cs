// FFXU (lane B537, arena-region-counts): mod API 52 — `ffxu.area_completion(area)`, an Area Conquest
// area by the completion rule: (done, total, unknown) = the area's arena fiends at the arena's max (10 of
// each), the fiends the area has, and how many of them were never captured. A region is done only when every
// fiend is at its max; the unknown ones are counted apart and never change `done`. The arena's own
// creations count by their beaten flag and are never unknown. `ffxu.area_progress` (API 13) stays the
// game's own Area Conquest test (caught at least once) — the rule the keeper unlocks creations by.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private void Api52(Mod m, Table ffxu)
        {
            ffxu.Set("area_completion", DynValue.NewCallback((c, a) =>
            {
                int area = (int)a.AsType(0, "area_completion", DataType.Number).Number;
                var (done, total, unknown) = _state.AreaCompletion(area);
                return DynValue.NewTuple(DynValue.NewNumber(done), DynValue.NewNumber(total), DynValue.NewNumber(unknown));
            }, "area_completion"));
        }
    }
}
