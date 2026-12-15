// FFXU (lane B180, blitz-ui-3): mod API version 7: ffxu.blitz.state(), the blitzball match and the team menus as FFXU
// reads them (the "FXBZ" v3 record behind the radar and the cards), read-only.
using FFXU.Runtime.UI.Blitz;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private static readonly string[] SetupStatNames = { "hp", "sp", "en", "at", "pa", "bl", "sh", "ca" };
        // lane B368: cached Lua strings for blitz movement mode (0 Auto, 1 Manual A, 2 Manual B)
        private static readonly DynValue BlitzModeAuto = DynValue.NewString("auto");
        private static readonly DynValue BlitzModeManualA = DynValue.NewString("manual_a");
        private static readonly DynValue BlitzModeManualB = DynValue.NewString("manual_b");

        /// <summary>Adds API 7 (<c>ffxu.blitz</c>) to an API 7+ mod's sandbox before <c>ffxu</c> is locked.</summary>
        private void Api7(Mod m, Table ffxu)
        {
            var blitz = new Table(m.Script);
            blitz.Set("state", DynValue.NewCallback((c, a) => BlitzStateOf(m), "state"));
            if (m.Manifest.Api >= 21) Api21Blitz(m, blitz); // lane B384
            if (m.Manifest.Api >= 23) Api23Blitz(m, blitz);
            ffxu.Set("blitz", ReadOnly(m, blitz, "ffxu.blitz"));
        }

        /// <summary>nil outside a match and the team menus, else a read-only table built fresh for this call.</summary>
        private DynValue BlitzStateOf(Mod m)
        {
            m.Budget.Charge(128);
            var s = _services.ReadBlitzState();
            if (s == null || !(s.Active || s.SetUp)) return DynValue.Nil;
            var t = new Table(m.Script);
            t.Set("match", DynValue.NewBoolean(s.Active && !s.SetUp));
            t.Set("team_menus", DynValue.NewBoolean(s.SetUp));
            t.Set("tutorial", DynValue.NewBoolean(s.Tutorial));
            t.Set("update", DynValue.NewNumber(s.Update));
            if (s.Active)
            {
                t.Set("score_ours", DynValue.NewNumber(s.ScoreA));
                t.Set("score_theirs", DynValue.NewNumber(s.ScoreB));
                t.Set("clock", DynValue.NewNumber(s.Clock));
                if (s.SecondsLeft >= 0) t.Set("seconds_left", DynValue.NewNumber(s.SecondsLeft));
                if (s.HolderKnown) t.Set("holder", DynValue.NewNumber(s.Holder));
                if (!s.Tutorial)
                {
                    DynValue mode = s.Movement == BlitzState.MovementAuto ? BlitzModeAuto
                        : s.Movement == BlitzState.MovementManualA ? BlitzModeManualA
                        : s.Movement == BlitzState.MovementManualB ? BlitzModeManualB
                        : null;
                    if (mode != null) t.Set("movement", mode);
                }
                if (s.HasCameraYaw) t.Set("camera_yaw", DynValue.NewNumber(s.CameraYaw));
                t.Set("menu", s.PassMenu ? DynValue.NewString("pass") : s.ActionMenu ? DynValue.NewString("action")
                    : s.MenuUp ? DynValue.NewString("other") : DynValue.Nil);
                if (s.PassMenu && s.PassTarget < BlitzState.Slots) t.Set("pass_target", DynValue.NewNumber(s.PassTarget));
                if (s.HasBall) t.Set("ball", ReadOnly(m, Xyz(m, s.BallX, s.BallY, s.BallZ), "ffxu.blitz.state().ball"));
                t.Set("swimmers", ReadOnly(m, Swimmers(m, s), "ffxu.blitz.state().swimmers"));
                if (s.HolderIsOurs && !s.Tutorial)
                {
                    t.Set("holder_hp", DynValue.NewNumber(s.HolderHp));
                    t.Set("techs", ReadOnly(m, Techs(m, s), "ffxu.blitz.state().techs"));
                }
            }
            if (s.SetUp) t.Set("players", ReadOnly(m, SetupPlayers(m, s), "ffxu.blitz.state().players"));
            return ReadOnly(m, t, "ffxu.blitz.state()");
        }

        private static Table Xyz(Mod m, float x, float y, float z)
        {
            var p = new Table(m.Script);
            p.Set("x", DynValue.NewNumber(x));
            p.Set("y", DynValue.NewNumber(y));
            p.Set("z", DynValue.NewNumber(z));
            return p;
        }

        private Table Swimmers(Mod m, BlitzState s)
        {
            var list = new Table(m.Script);
            int n = 0;
            for (int i = 0; i < BlitzState.Slots; i++)
            {
                if (!s.HasSlot(i)) continue;
                var w = Xyz(m, s.X[i], s.Y[i], s.Z[i]);
                w.Set("slot", DynValue.NewNumber(i));
                w.Set("ours", DynValue.NewBoolean(i < BlitzState.TeamSize));
                // lane B362: a swimmer a sleep tech has out, and his ticks left
                w.Set("asleep", DynValue.NewBoolean(s.Asleep(i)));
                w.Set("sleep", DynValue.NewNumber(s.Sleep[i]));
                if (s.HasYaw(i)) w.Set("facing", DynValue.NewNumber(s.Yaw[i]));
                list.Set(++n, ReadOnly(m, w, "ffxu.blitz.state().swimmers[" + n + "]"));
            }
            return list;
        }

        private Table Techs(Mod m, BlitzState s)
        {
            var list = new Table(m.Script);
            int count = System.Math.Min((int)s.TechCount, BlitzState.MaxTechs);
            for (int i = 0; i < count; i++)
            {
                var e = new Table(m.Script);
                byte f = s.TechFlags[i];
                e.Set("id", DynValue.NewNumber(s.TechId[i]));
                e.Set("cost", DynValue.NewNumber(s.TechCost[i]));
                e.Set("offered", DynValue.NewBoolean((f & BlitzState.TechAffordable) != 0));
                e.Set("kind", (f & BlitzState.TechShoot) != 0 ? DynValue.NewString("shoot")
                    : (f & BlitzState.TechPass) != 0 ? DynValue.NewString("pass") : DynValue.NewString("other"));
                list.Set(i + 1, ReadOnly(m, e, "ffxu.blitz.state().techs[" + (i + 1) + "]"));
            }
            return list;
        }

        private Table SetupPlayers(Mod m, BlitzState s)
        {
            var list = new Table(m.Script);
            int n = 0;
            for (int slot = 0; slot < BlitzState.Slots; slot++)
            {
                if (s.Player[slot] == 0xff) continue;
                var p = new Table(m.Script);
                p.Set("slot", DynValue.NewNumber(slot));
                p.Set("player", DynValue.NewNumber(s.Player[slot]));
                if (s.Mark[slot] != 0xff) p.Set("mark", DynValue.NewNumber(s.Mark[slot]));
                for (int k = 0; k < SetupStatNames.Length; k++)
                    p.Set(SetupStatNames[k], DynValue.NewNumber(s.SetupOf((BlitzState.SetupStat)k, slot)));
                list.Set(++n, ReadOnly(m, p, "ffxu.blitz.state().players[" + n + "]"));
            }
            return list;
        }
    }
}
